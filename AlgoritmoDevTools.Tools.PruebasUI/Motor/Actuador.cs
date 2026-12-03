using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlgoritmoDevTools.Tools.PruebasUI.Motor;

/// <summary>Un paso que no se pudo hacer. El mensaje es el que ve el desarrollador: qué esperaba y qué encontró.</summary>
public sealed class FallaDePaso(string mensaje, Exception? causa = null) : Exception(mensaje, causa);

/// <summary>Tiempos de las acciones (de <c>pruebas.json</c>) y si se corre en modo lento.</summary>
public sealed record OpcionesDeAccion(int TimeoutMs = 30000, int VerificarTimeoutMs = 5000, int LentitudMs = 250, bool Lento = false);

/// <summary>
/// Las acciones sobre la pantalla con la semántica de Playwright: antes de actuar espera a que el elemento sea uno solo
/// y pase los chequeos de su acción (visible, quieto, recibe el evento, habilitado, editable, no inerte), reintentando
/// a los 100, 250 y 500 ms y después cada segundo hasta el timeout.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class Actuador(Pestania pestania, OpcionesDeAccion opciones, RegistroDePasos? registro = null)
{
    private static readonly int[] Intervalos = [100, 250, 500, 1000];

    public static readonly string[] ParaClic = ["visible", "quieto", "recibe", "habilitado", "noInerte"];
    public static readonly string[] ParaTipear = ["visible", "habilitado", "editable", "noInerte"];
    public static readonly string[] ParaPasar = ["visible", "quieto", "recibe"];

    public Pestania Pestania => pestania;

    public OpcionesDeAccion Opciones => opciones;

    public RegistroDePasos? Registro => registro;

    /// <summary>
    /// Cierra un aviso de la app que puede tapar lo que se va a tocar (el de la sesión por vencer) y devuelve true si
    /// cerró uno. Se prueba antes de cada acción y cuando el elemento está tapado; null (login, grabador, tests) no cierra nada.
    /// </summary>
    public Func<CancellationToken, Task<bool>>? CerrarAvisos { get; set; }

    // Cuántas veces por acción se cierra un aviso: si vuelve enseguida (la sesión vence por su duración máxima y
    // «Continuar» no la extiende), la acción espera su timeout y falla tapada, como antes.
    private const int AvisosPorAccion = 3;

    public async Task ClicAsync(JsonNode selector, bool forzar = false, CancellationToken cancelacion = default)
    {
        var punto = await PrepararAsync(selector, ParaClic, forzar, cancelacion);
        await MarcarAsync(punto, cancelacion);
        await pestania.ClicAsync(punto.X, punto.Y, cancelacion);
    }

    /// <summary>Doble clic, con los mismos chequeos que el clic.</summary>
    public async Task DobleClicAsync(JsonNode selector, bool forzar = false, CancellationToken cancelacion = default)
    {
        var punto = await PrepararAsync(selector, ParaClic, forzar, cancelacion);
        await MarcarAsync(punto, cancelacion);
        await pestania.DobleClicAsync(punto.X, punto.Y, cancelacion);
    }

    public async Task PasarAsync(JsonNode selector, CancellationToken cancelacion = default)
    {
        var punto = await PrepararAsync(selector, ParaPasar, false, cancelacion);
        await MarcarAsync(punto, cancelacion);
        await pestania.PasarAsync(punto.X, punto.Y, cancelacion);
    }

    /// <summary>
    /// Como el <c>fill</c> de Playwright: deja en el campo exactamente el texto. Hace clic (el foco por mouse es el que
    /// esperan los controles de Syncfusion), selecciona lo que había y tipea encima, tecla por tecla.
    /// </summary>
    public async Task TipearAsync(JsonNode selector, string texto, int pausaMs = 0, CancellationToken cancelacion = default)
    {
        var punto = await PrepararAsync(selector, ParaTipear, false, cancelacion);
        await MarcarAsync(punto, cancelacion);
        await pestania.ClicAsync(punto.X, punto.Y, cancelacion);
        await pestania.SeleccionarTodoAsync(cancelacion);
        if (texto.Length == 0)
        {
            await pestania.TeclaAsync("Delete", cancelacion);
            return;
        }
        await pestania.TipearAsync(texto, pausaMs, cancelacion);
    }

    /// <summary>Espera hasta que el elemento sea uno solo y pase los chequeos. Devuelve su centro.</summary>
    public async Task<PuntoDeAccion> PrepararAsync(JsonNode selector, string[] chequeos, bool forzar, CancellationToken cancelacion)
    {
        var limite = DateTime.UtcNow.AddMilliseconds(opciones.TimeoutMs);
        JsonElement ultimo = default;
        var avisosCerrados = 0;
        for (var intento = 0; ; intento++)
        {
            await pestania.AsegurarMotorAsync(cancelacion);
            // Antes del primer intento, porque tipear no exige "recibe" y el clic en el campo le llegaría al aviso; y
            // cada vez que el elemento sale tapado, porque el aviso puede aparecer mientras se espera.
            var tapado = intento > 0 && ultimo.ValueKind == JsonValueKind.Object && ultimo.GetProperty("estado").GetString() == "tapado";
            if ((intento == 0 || tapado) && avisosCerrados < AvisosPorAccion && CerrarAvisos is { } cerrar && await cerrar(cancelacion))
            {
                avisosCerrados++;
                registro?.Intento("avisoCerrado");
            }
            ultimo = await pestania.MotorAsync("preparar", cancelacion, selector, chequeos, forzar);
            registro?.Intento(ultimo.GetProperty("estado").GetString() ?? "");
            switch (ultimo.GetProperty("estado").GetString())
            {
                case "ok":
                    return new PuntoDeAccion(
                        ultimo.GetProperty("x").GetDouble(),
                        ultimo.GetProperty("y").GetDouble(),
                        ultimo.GetProperty("ancho").GetDouble(),
                        ultimo.GetProperty("alto").GetDouble(),
                        ultimo.GetProperty("detalle").GetString() ?? "");
                case "varios":
                    // Como el modo estricto de Playwright: actuar sobre "uno de varios" haría pasar un caso por el botón equivocado.
                    var textos = string.Join(" | ", ultimo.GetProperty("textos").EnumerateArray().Select(t => t.GetString()));
                    throw new FallaDePaso($"El selector {Describir(selector)} encontró {ultimo.GetProperty("cantidad").GetInt32()} elementos: {textos}. Afinarlo con dentroDe, conTexto o n.");
            }
            if (DateTime.UtcNow >= limite)
            {
                throw new FallaDePaso(MensajeDeEspera(selector, ultimo));
            }
            await Task.Delay(Intervalos[Math.Min(intento, Intervalos.Length - 1)], cancelacion);
        }
    }

    /// <summary>
    /// Espera hasta que la condición se cumpla o venza el timeout. Devuelve false si venció. Una consulta a la página que
    /// no responde (el WASM tiene el único hilo ocupado) cuenta como «todavía no», no como falla.
    /// </summary>
    /// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
    public async Task<bool> EsperarAsync(Func<CancellationToken, Task<bool>> condicion, int timeoutMs, CancellationToken cancelacion = default)
    {
        var limite = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        for (var intento = 0; ; intento++)
        {
            TimeoutException? ocupada = null;
            try
            {
                if (await condicion(cancelacion))
                {
                    return true;
                }
            }
            catch (TimeoutException ex)
            {
                // AutoMapper valida la configuración al arrancar y bloquea el hilo del WASM más de un minuto: el
                // Runtime.evaluate queda en cola hasta que lo suelta. Se sigue esperando dentro del timeout de la espera.
                ocupada = ex;
            }
            if (DateTime.UtcNow >= limite)
            {
                if (ocupada is not null)
                {
                    throw new TimeoutException($"La página siguió ocupada sin responder hasta vencer la espera de {timeoutMs / 1000} s ({ocupada.Message})", ocupada);
                }
                return false;
            }
            await Task.Delay(Intervalos[Math.Min(intento, Intervalos.Length - 1)], cancelacion);
        }
    }

    /// <summary>Lee el estado de un selector sin exigir nada: cuántos hay, el texto y el valor del primero.</summary>
    public async Task<LecturaDeSelector> LeerAsync(JsonNode selector, CancellationToken cancelacion = default)
    {
        await pestania.AsegurarMotorAsync(cancelacion);
        var leido = await pestania.MotorAsync("leer", cancelacion, selector);
        return new LecturaDeSelector(
            leido.GetProperty("cantidad").GetInt32(),
            leido.GetProperty("texto").ValueKind == JsonValueKind.String ? leido.GetProperty("texto").GetString() : null,
            leido.GetProperty("valor").ValueKind == JsonValueKind.String ? leido.GetProperty("valor").GetString() : null,
            leido.GetProperty("habilitado").ValueKind == JsonValueKind.True,
            leido.GetProperty("url").GetString() ?? "",
            leido.GetProperty("textos").EnumerateArray().Select(t => t.GetString() ?? "").ToList());
    }

    /// <summary>
    /// Verificación que reintenta hasta su timeout (5 s por defecto, como las de Playwright). Nunca lee una sola vez y
    /// compara: la pantalla puede estar a medio dibujar.
    /// </summary>
    public async Task VerificarAsync(JsonNode selector, string que, string? valor, bool negar, int? timeoutMs, CancellationToken cancelacion = default)
    {
        LecturaDeSelector? ultima = null;
        var cumple = await EsperarAsync(async ct =>
        {
            ultima = await LeerAsync(selector, ct);
            var resultado = que switch
            {
                "visible" => ultima.Cantidad > 0,
                "oculto" => ultima.Cantidad == 0,
                "habilitado" => ultima.Cantidad > 0 && ultima.Habilitado,
                "deshabilitado" => ultima.Cantidad > 0 && !ultima.Habilitado,
                "texto" => ultima.Texto is not null && Normalizar(ultima.Texto).Equals(Normalizar(valor), StringComparison.OrdinalIgnoreCase),
                "contieneTexto" => ultima.Texto is not null && ultima.Texto.Contains(valor ?? "", StringComparison.OrdinalIgnoreCase),
                "valor" => (ultima.Valor ?? "") == (valor ?? ""),
                "cantidad" => ultima.Cantidad == int.Parse(valor ?? "0"),
                "url" => ultima.Url.Contains(valor ?? "", StringComparison.OrdinalIgnoreCase),
                _ => throw new FallaDePaso($"verificar no sabe '{que}'. Se acepta visible, oculto, habilitado, deshabilitado, texto, contieneTexto, valor, cantidad o url."),
            };
            return resultado != negar;
        }, timeoutMs ?? opciones.VerificarTimeoutMs, cancelacion);

        if (!cumple)
        {
            var esperado = $"{(negar ? "no " : "")}{que}{(valor is null ? "" : $" «{valor}»")}";
            var encontrado = ultima is null ? "nada"
                : $"{ultima.Cantidad} elementos{(ultima.Texto is null ? "" : $", texto «{ultima.Texto}»")}{(ultima.Valor is null ? "" : $", valor «{ultima.Valor}»")}";
            throw new FallaDePaso($"Se esperaba {esperado} en {Describir(selector)} y se encontró {encontrado} ({(timeoutMs ?? opciones.VerificarTimeoutMs) / 1000} s).");
        }
    }

    /// <summary>En modo lento resalta el elemento y espera; siempre le pasa el punto al registro para la captura.</summary>
    private async Task MarcarAsync(PuntoDeAccion punto, CancellationToken cancelacion)
    {
        if (registro is not null || opciones.Lento)
        {
            await pestania.MotorAsync("resaltar", cancelacion, punto.X, punto.Y, punto.Ancho, punto.Alto);
        }
        if (registro is not null)
        {
            await registro.CapturarAccionAsync(pestania, punto, cancelacion);
        }
        if (opciones.Lento)
        {
            await Task.Delay(opciones.LentitudMs, cancelacion);
        }
        if (registro is not null || opciones.Lento)
        {
            await pestania.MotorAsync("sacarResaltado", cancelacion);
        }
    }

    public static string Describir(JsonNode selector) => selector.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static string Normalizar(string? texto) => string.Join(' ', (texto ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string MensajeDeEspera(JsonNode selector, JsonElement ultimo)
    {
        var detalle = ultimo.TryGetProperty("detalle", out var d) ? d.GetString() : null;
        var motivo = ultimo.GetProperty("estado").GetString() switch
        {
            "noEncontrado" => "no apareció",
            "noVisible" => "está pero no se ve",
            "deshabilitado" => "está deshabilitado",
            "noEditable" => "es de sólo lectura",
            "inerte" => "está dentro de un bloque inerte",
            "noQuieto" => "se sigue moviendo",
            "tapado" => detalle ?? "otro elemento recibe el clic",
            var otro => otro,
        };
        return $"{Describir(selector)} {motivo}{(detalle is null || motivo == detalle ? "" : $": {detalle}")}.";
    }
}

public sealed record PuntoDeAccion(double X, double Y, double Ancho, double Alto, string Detalle);

public sealed record LecturaDeSelector(int Cantidad, string? Texto, string? Valor, bool Habilitado, string Url, IReadOnlyList<string> Textos);
