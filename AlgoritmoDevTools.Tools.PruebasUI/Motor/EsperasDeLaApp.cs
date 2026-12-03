using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AlgoritmoDevTools.Tools.PruebasUI.Motor;

/// <summary>Errores de arranque que no impiden probar y otros datos de la app que necesitan las esperas.</summary>
public sealed record OpcionesDeLaApp(string UrlBase, int ArranqueTimeoutMs, IReadOnlyList<string> ErroresDeArranqueTolerados);

/// <summary>La app pidió login: la sesión venció.</summary>
public sealed class SesionVencida() : Exception("La app pidió login: la sesión venció.");

/// <summary>
/// Las esperas propias de SoftCereal y de Syncfusion: el arranque del WASM, "Preparando su espacio de trabajo", el
/// spinner de Syncfusion y el combo (<c>AlgComboBox</c>), sacadas de <c>_pruebas-ui</c> (Infra\Aplicacion.cs,
/// Infra\Syncfusion.cs y Caminos\Comun\Pantalla.cs).
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static partial class EsperasDeLaApp
{
    public static readonly JsonNode Spinner = new JsonObject { ["css"] = ".e-spinner-pane.e-spin-show" };
    private static readonly JsonNode Loader = new JsonObject { ["css"] = "#app .loader", ["incluirOcultos"] = true };
    private static readonly JsonNode CargandoModulos = new JsonObject { ["texto"] = "Cargando la configuración de los módulos" };
    private static readonly JsonNode EspacioDeTrabajo = new JsonObject { ["texto"] = "Preparando su espacio de trabajo" };
    private static readonly JsonNode CartelDeBlazor = new JsonObject { ["css"] = "#blazor-error-ui" };
    private static readonly JsonNode CerrarCartelDeBlazor = new JsonObject { ["css"] = "#blazor-error-ui .dismiss" };
    private static readonly JsonNode Contrasenia = new JsonObject { ["css"] = "input[type=password]" };
    private static readonly JsonNode PopupDelCombo = new JsonObject { ["css"] = ".e-ddl.e-popup.e-popup-open" };

    /// <summary>
    /// La barra de estado del pie (<c>AlgGeneralLoader</c>) con un mensaje: «Procesando…» mientras hay trabajo pendiente
    /// por más de 500 ms, o el mensaje de una actividad en curso.
    /// </summary>
    private static readonly JsonNode BarraDeEstadoOcupada = new JsonObject { ["css"] = ".alg-general-loader.has-message" };

    /// <summary>Lo más que se espera a que la barra de estado se libere: el GetEntidad de un alta CVT tarda 30 s en una base cargada.</summary>
    private const int TopeBarraDeEstadoMs = 120000;

    /// <summary>
    /// El «Procesando…» recién aparece a los 500 ms de empezar el trabajo (el <c>WorkWatcher</c> del
    /// <c>GeneralLoaderViewModel</c>): la pantalla tiene que seguir libre este tiempo para darla por quieta.
    /// </summary>
    private const int EstableMs = 700;

    /// <summary>
    /// Ningún spinner de Syncfusion girando y la barra de estado sin «Procesando…», las dos cosas sostenidas
    /// <see cref="EstableMs"/>. Algunas pantallas dejan un spinner girando de más (el alta CVT después de elegir la
    /// cuenta): pasado <paramref name="topeMs"/> se deja de mirar el spinner. La barra se espera hasta
    /// <see cref="TopeBarraDeEstadoMs"/> (o <paramref name="topeMs"/>, si es mayor). Vencidos los topes, el camino sigue igual.
    /// </summary>
    /// <remarks>
    /// Sin mirar la barra, después de elegir el comprobante de un alta CVT el paso daba quieto mientras el back todavía
    /// inicializaba la operación, y la Cuenta seguía deshabilitada (f2-5 de USER198207, 03/12/2026).
    /// </remarks>
    public static async Task QuietoAsync(Actuador actuador, CancellationToken cancelacion, int topeMs = 15000)
    {
        var limiteSpinner = DateTime.UtcNow.AddMilliseconds(topeMs);
        var limiteBarra = DateTime.UtcNow.AddMilliseconds(Math.Max(topeMs, TopeBarraDeEstadoMs));
        DateTime? libreDesde = null;

        await actuador.EsperarAsync(async ct =>
        {
            var ahora = DateTime.UtcNow;
            var spinner = ahora < limiteSpinner && (await actuador.LeerAsync(Spinner, ct)).Cantidad > 0;
            var barra = ahora < limiteBarra && (await actuador.LeerAsync(BarraDeEstadoOcupada, ct)).Cantidad > 0;
            if (spinner || barra)
            {
                libreDesde = null;
                return false;
            }
            libreDesde ??= ahora;
            return ahora - libreDesde.Value >= TimeSpan.FromMilliseconds(EstableMs);
        }, Math.Max(topeMs, TopeBarraDeEstadoMs) + EstableMs * 2, cancelacion);
    }

    /// <summary>
    /// Que se vaya "Preparando su espacio de trabajo": si se navega antes, la navegación se pierde. Si el WASM se cae
    /// mientras tanto, el texto no se va nunca: falla en el momento con la excepción del cartel de Blazor.
    /// </summary>
    public static async Task EspacioDeTrabajoAsync(Actuador actuador, OpcionesDeLaApp app, CancellationToken cancelacion)
    {
        const string Cuando = "preparando el espacio de trabajo";
        if (!await actuador.EsperarAsync(async ct =>
            {
                await FallarSiSeCayoAsync(actuador, app, Cuando, ct);
                return (await actuador.LeerAsync(EspacioDeTrabajo, ct)).Cantidad == 0;
            }, app.ArranqueTimeoutMs, cancelacion))
        {
            throw new FallaDePaso($"«Preparando su espacio de trabajo» no se fue en {app.ArranqueTimeoutMs / 1000} s.");
        }
        await QuietoAsync(actuador, cancelacion);
    }

    /// <summary>
    /// Abre la app y espera que el WASM termine de arrancar: el loader de index.html se va, después la carga de módulos,
    /// y el spinner. Si pide contraseña, la sesión venció. El cartel de Blazor por la espera del wasm no es una caída
    /// (<see cref="EsperaDelWasm"/>).
    /// </summary>
    public static async Task<IReadOnlyList<string>> ArranqueAsync(Actuador actuador, OpcionesDeLaApp app, CancellationToken cancelacion)
    {
        var pestania = actuador.Pestania;
        pestania.VaciarConsola();
        await CargarAsync(actuador, app, cancelacion);

        if ((await actuador.LeerAsync(Contrasenia, cancelacion)).Cantidad > 0)
        {
            throw new SesionVencida();
        }

        if (await HayCartelAsync(actuador, cancelacion))
        {
            await FallarSiSeCayoAsync(actuador, app, "al arrancar", cancelacion);
            // Lo explican errores tolerados (o era la espera del wasm, que ya lo ocultó): se cierra y se sigue.
            if (await HayCartelAsync(actuador, cancelacion))
            {
                await actuador.ClicAsync(CerrarCartelDeBlazor, cancelacion: cancelacion);
            }
        }
        return MapeosDuplicados(ErroresDeLaConsola(pestania));
    }

    /// <summary>
    /// Lo que escribe el runtime de .NET por stderr cuando compilar el wasm tarda más de 10 s («still waiting on run
    /// dependencies: dependency: wasm-instantiate…», y lo repite cada 10 s). <c>blazor.webassembly.js</c> trata
    /// cualquier línea de stderr como crítica: <c>console.error</c> y muestra <c>#blazor-error-ui</c>. Pero la app sigue
    /// arrancando bien. Con el browser sin ventana, una CPU ocupada o un browser recién lanzado (sin el wasm compilado en
    /// caché) pasa seguido.
    /// </summary>
    private const string EsperaDelWasm = "still waiting on run dependencies";

    /// <summary>Saca el cartel de la vista: Blazor lo vuelve a mostrar si algo más escribe en stderr.</summary>
    private static Task OcultarCartelAsync(Pestania pestania, CancellationToken cancelacion) =>
        pestania.EvaluarAsync("(() => { const c = document.getElementById('blazor-error-ui'); if (c) c.style.display = 'none'; })()", cancelacion);

    /// <summary>Si el cartel «An unhandled error has occurred» de Blazor está a la vista.</summary>
    public static async Task<bool> HayCartelAsync(Actuador actuador, CancellationToken cancelacion) =>
        (await actuador.LeerAsync(CartelDeBlazor, cancelacion)).Cantidad > 0;

    /// <summary>
    /// El motivo de la caída si el cartel de Blazor está a la vista y no lo explican los errores tolerados
    /// (<c>erroresDeArranqueTolerados</c>) ni la espera del wasm (<see cref="EsperaDelWasm"/>, que oculta el cartel);
    /// <c>null</c> si no hay cartel o si lo explican.
    /// </summary>
    public static async Task<string?> CaidaAsync(Actuador actuador, OpcionesDeLaApp app, string cuando, CancellationToken cancelacion)
    {
        if (!await HayCartelAsync(actuador, cancelacion))
        {
            return null;
        }
        // Con sólo errores tolerados en la consola no se espera: las esperas preguntan en cada vuelta y la demora se sumaría.
        if (SoloTolerados(ExcepcionesDeLaConsola(actuador.Pestania), app))
        {
            return null;
        }
        var reportados = await ExcepcionesDelCartelAsync(actuador.Pestania, app, cancelacion);
        if (SoloTolerados(reportados, app))
        {
            return null;
        }
        // Sin ninguna excepción que no esté tolerada y con la espera del wasm en la consola, el cartel es de esa espera.
        if (reportados.All(e => Tolerada(e, app)) && actuador.Pestania.Consola.Any(l => l.Texto.Contains(EsperaDelWasm)))
        {
            await OcultarCartelAsync(actuador.Pestania, cancelacion);
            return null;
        }
        return MensajeDelCartel(cuando, reportados, app);
    }

    /// <summary>Si la app se cayó (<see cref="CaidaAsync"/>), falla con su excepción: esperar no sirve.</summary>
    public static async Task FallarSiSeCayoAsync(Actuador actuador, OpcionesDeLaApp app, string cuando, CancellationToken cancelacion)
    {
        if (await CaidaAsync(actuador, app, cuando, cancelacion) is { } motivo)
        {
            throw new FallaDePaso(motivo);
        }
    }

    /// <summary>
    /// Las excepciones que acompañan al cartel de Blazor. El cartel puede verse antes de que la excepción llegue a la
    /// consola por CDP (o puede no llegar nunca): se espera hasta <paramref name="esperaMs"/> a que aparezca una que no
    /// esté tolerada.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ExcepcionesDelCartelAsync(Pestania pestania, OpcionesDeLaApp app, CancellationToken cancelacion, int esperaMs = 3000)
    {
        var limite = DateTime.UtcNow.AddMilliseconds(esperaMs);
        while (true)
        {
            var reportados = ExcepcionesDeLaConsola(pestania);
            if (reportados.Any(e => !Tolerada(e, app)) || DateTime.UtcNow >= limite)
            {
                return reportados;
            }
            await Task.Delay(250, cancelacion);
        }
    }

    /// <summary>El motivo de la falla con la primera excepción no tolerada, o diciendo que no hubo ninguna en la consola.</summary>
    public static string MensajeDelCartel(string cuando, IReadOnlyList<string> reportados, OpcionesDeLaApp app)
    {
        var primera = reportados.FirstOrDefault(e => !Tolerada(e, app));
        if (primera is null)
        {
            return $"Blazor mostró 'An unhandled error has occurred' {cuando} y la excepción no llegó a la consola del browser de pruebas: mirarla con F12 en tu Edge.";
        }
        var resumen = string.Join(" ", primera.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(3));
        return $"Blazor mostró 'An unhandled error has occurred' {cuando}: {(resumen.Length > 400 ? resumen[..400] + "…" : resumen)} (completa en la consola del registro).";
    }

    private static List<string> ErroresDeLaConsola(Pestania pestania) =>
        pestania.Consola.Where(l => l.Tipo is "error" or "warning").Select(l => l.Texto).ToList();

    private static List<string> ExcepcionesDeLaConsola(Pestania pestania) =>
        ErroresDeLaConsola(pestania).Where(l => l.Contains("fail:") || l.Contains("crit:") || l.Contains("Exception") || l.StartsWith("página:")).ToList();

    private static bool Tolerada(string error, OpcionesDeLaApp app) => app.ErroresDeArranqueTolerados.Any(t => error.Contains(t));

    private static bool SoloTolerados(IReadOnlyList<string> reportados, OpcionesDeLaApp app) =>
        reportados.Count > 0 && reportados.All(e => Tolerada(e, app));

    private static async Task CargarAsync(Actuador actuador, OpcionesDeLaApp app, CancellationToken cancelacion)
    {
        await actuador.Pestania.CargarAsync(app.UrlBase, app.ArranqueTimeoutMs, cancelacion);
        if (!await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(Loader, ct)).Cantidad == 0, app.ArranqueTimeoutMs, cancelacion))
        {
            throw new FallaDePaso($"La app no terminó de arrancar en {app.ArranqueTimeoutMs / 1000} s (sigue el loader de index.html).");
        }
        if (!await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(CargandoModulos, ct)).Cantidad == 0, app.ArranqueTimeoutMs, cancelacion))
        {
            throw new FallaDePaso($"«Cargando la configuración de los módulos» no se fue en {app.ArranqueTimeoutMs / 1000} s.");
        }
        await QuietoAsync(actuador, cancelacion, app.ArranqueTimeoutMs);
    }

    /// <summary>
    /// Elige en un <c>AlgComboBox</c> (SfDropDownList con filtro "Contains"): abre, tipea en el filtro, espera la opción
    /// (la carga el back) y prefiere la exacta, porque "Solicitud de Despacho" también está contenida en "Anulación
    /// Solicitud de Despacho".
    /// </summary>
    public static async Task ElegirAsync(Actuador actuador, JsonNode combo, string texto, CancellationToken cancelacion)
    {
        await actuador.ClicAsync(combo, cancelacion: cancelacion);
        if (!await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(PopupDelCombo, ct)).Cantidad > 0, actuador.Opciones.TimeoutMs, cancelacion))
        {
            throw new FallaDePaso($"El combo {Actuador.Describir(combo)} no abrió su lista.");
        }

        var filtro = new JsonObject { ["css"] = "input.e-input-filter", ["dentroDe"] = PopupDelCombo.DeepClone() };
        if ((await actuador.LeerAsync(filtro, cancelacion)).Cantidad > 0)
        {
            await actuador.Pestania.TipearAsync(texto, 40, cancelacion);
        }

        var exacta = Opcion(texto, true);
        var contiene = Opcion(texto, false);
        if (!await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(contiene, ct)).Cantidad > 0, actuador.Opciones.TimeoutMs, cancelacion))
        {
            var hay = await actuador.LeerAsync(new JsonObject { ["css"] = "li.e-list-item", ["dentroDe"] = PopupDelCombo.DeepClone() }, cancelacion);
            throw new FallaDePaso($"El combo {Actuador.Describir(combo)} no tiene la opción «{texto}». Muestra: {string.Join(" | ", hay.Textos)}.");
        }
        var elegida = (await actuador.LeerAsync(exacta, cancelacion)).Cantidad > 0 ? exacta : contiene;
        elegida["primero"] = true;
        await actuador.ClicAsync(elegida, cancelacion: cancelacion);
        if (!await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(PopupDelCombo, ct)).Cantidad == 0, actuador.Opciones.TimeoutMs, cancelacion))
        {
            throw new FallaDePaso($"La lista del combo {Actuador.Describir(combo)} no se cerró después de elegir «{texto}».");
        }
    }

    /// <summary>
    /// Elige en un combo la opción que está en el lugar <paramref name="posicion"/> de la lista (1 es la primera), sin
    /// filtrar ni mirar su texto. Es para el rodeo de un defecto, como la opción «&lt;Todos&gt;» que el combo muestra en blanco.
    /// </summary>
    public static async Task ElegirPorPosicionAsync(Actuador actuador, JsonNode combo, int posicion, CancellationToken cancelacion)
    {
        if (posicion < 1)
        {
            throw new FallaDePaso($"\"posicion\" empieza en 1 (la primera opción) y vino {posicion}.");
        }
        // Si quedó abierta (el elegir por texto que falló antes del rodeo la deja así, quizás filtrada), se cierra con un
        // clic en el combo y se vuelve a abrir entera. Escape no: cerraría también el diálogo que tiene el combo.
        if ((await actuador.LeerAsync(PopupDelCombo, cancelacion)).Cantidad > 0)
        {
            await actuador.ClicAsync(combo, cancelacion: cancelacion);
            await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(PopupDelCombo, ct)).Cantidad == 0, actuador.Opciones.TimeoutMs, cancelacion);
        }
        await actuador.ClicAsync(combo, cancelacion: cancelacion);
        if (!await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(PopupDelCombo, ct)).Cantidad > 0, actuador.Opciones.TimeoutMs, cancelacion))
        {
            throw new FallaDePaso($"El combo {Actuador.Describir(combo)} no abrió su lista.");
        }
        var opcion = new JsonObject { ["css"] = "li.e-list-item", ["dentroDe"] = PopupDelCombo.DeepClone(), ["n"] = posicion - 1 };
        if (!await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(opcion, ct)).Cantidad > 0, actuador.Opciones.TimeoutMs, cancelacion))
        {
            var hay = await actuador.LeerAsync(new JsonObject { ["css"] = "li.e-list-item", ["dentroDe"] = PopupDelCombo.DeepClone() }, cancelacion);
            throw new FallaDePaso($"El combo {Actuador.Describir(combo)} no tiene {posicion} opciones. Muestra: {string.Join(" | ", hay.Textos)}.");
        }
        await actuador.ClicAsync(opcion, cancelacion: cancelacion);
        if (!await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(PopupDelCombo, ct)).Cantidad == 0, actuador.Opciones.TimeoutMs, cancelacion))
        {
            throw new FallaDePaso($"La lista del combo {Actuador.Describir(combo)} no se cerró después de elegir la opción {posicion}.");
        }
    }

    /// <summary>
    /// El aviso «La sesión está próxima a vencer» de la app (<c>Client/Shared/Reautenticacion.razor</c>): un
    /// <c>aside role="status"</c> fijo abajo a la derecha, con el z-index más alto, que sale cuando faltan dos minutos para
    /// que la sesión venza por inactividad o por su duración máxima. Tapa lo que haya debajo hasta que se toca
    /// «Continuar trabajando».
    /// </summary>
    private static readonly JsonObject ContinuarTrabajando = new()
    {
        ["css"] = "button",
        ["conTexto"] = "Continuar trabajando",
        ["dentroDe"] = new JsonObject { ["css"] = "aside[role=status]", ["conTexto"] = "La sesión está próxima a vencer" },
    };

    /// <summary>
    /// Si está el aviso de la sesión por vencer, toca «Continuar trabajando» (renueva la inactividad, como haría el
    /// usuario) y espera a que se vaya. Devuelve true si lo tocó. No lanza: un aviso que no se cierra deja la acción como
    /// estaba, que falla tapada con su motivo. Si la sesión venció por su duración máxima, la tanda lo maneja como
    /// siempre (vuelve a entrar y repite el caso).
    /// </summary>
    public static async Task<bool> ContinuarLaSesionAsync(Actuador actuador, CancellationToken cancelacion)
    {
        try
        {
            var boton = await actuador.Pestania.MotorAsync("preparar", cancelacion, ContinuarTrabajando, Actuador.ParaClic, false);
            if (boton.GetProperty("estado").GetString() != "ok")
            {
                return false;
            }
            await actuador.Pestania.ClicAsync(boton.GetProperty("x").GetDouble(), boton.GetProperty("y").GetDouble(), cancelacion);
            await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(ContinuarTrabajando, ct)).Cantidad == 0, 5000, cancelacion);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private static JsonObject Opcion(string texto, bool exacta) => new()
    {
        ["css"] = "li.e-list-item",
        ["dentroDe"] = PopupDelCombo.DeepClone(),
        ["conTexto"] = texto,
        ["conTextoExacto"] = exacta,
    };

    /// <summary>
    /// AutoMapper valida la configuración al arrancar y loguea "Duplicate CreateMap calls" si un par de tipos está en dos
    /// perfiles. No corta la app, por eso se avisa en cada corrida (pedido en USER#201195). Devuelve los pares abreviados.
    /// </summary>
    public static IReadOnlyList<string> MapeosDuplicados(IEnumerable<string> mensajes)
    {
        var texto = string.Join("\n", mensajes.Where(m => m.Contains("Duplicate CreateMap calls")));
        if (texto.Length == 0)
        {
            return [];
        }

        var corto = Generico().Replace(texto, m => $"<{m.Groups[1].Value}>");
        corto = Namespace().Replace(corto, "$1");
        var pares = Par().Matches(corto)
            .Select(m => $"{m.Groups[1].Value} → {m.Groups[2].Value} ({string.Join(" y ", m.Groups[3].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))})")
            .Distinct()
            .ToList();
        return pares.Count > 0 ? pares : ["(hay mapeos duplicados pero no se pudo leer el detalle: ver la consola)"];
    }

    [GeneratedRegex(@"`\d+\[\[([^\],]+),[^\]]*\]\]")]
    private static partial Regex Generico();

    [GeneratedRegex(@"\b(?:[A-Za-z_]\w*\.)+([A-Za-z_]\w*)")]
    private static partial Regex Namespace();

    [GeneratedRegex(@"(\S+) to (\S+) defined in profiles:\s*((?:[A-Z]{2,10}\s+)+)")]
    private static partial Regex Par();
}
