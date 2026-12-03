using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;

namespace AlgoritmoDevTools.Tools.PruebasUI.Motor;

/// <summary>Una línea de la consola del browser o un pedido de red, con su hora, para el registro de pasos.</summary>
public sealed record LineaDePagina(DateTime Hora, string Tipo, string Texto);

/// <summary>
/// Una pestaña del browser de pruebas: evaluar, hacer clic y tipear con eventos de verdad (CDP Input), capturar, y
/// juntar lo que la página dice por consola y por red. Todos sus comandos llevan su sesión.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class Pestania
{
    private static readonly Lazy<string> ScriptDelMotor = new(() => LeerRecurso("PruebasUI.motor.js"));

    private readonly NavegadorDePruebas _navegador;
    private bool _screencast;
    private int _anchoDelScreencast;

    internal Pestania(NavegadorDePruebas navegador, string id, string sesion)
    {
        _navegador = navegador;
        Id = id;
        Sesion = sesion;
        _navegador.Canal.Evento += AlEvento;
    }

    public string Id { get; }

    public string Sesion { get; }

    /// <summary>Consola y errores de la página desde que se abrió la pestaña o desde el último <see cref="VaciarConsola"/>.</summary>
    public ConcurrentQueue<LineaDePagina> Consola { get; } = new();

    /// <summary>Pedidos de red que fallaron o respondieron con error, con el mismo criterio que <see cref="Consola"/>.</summary>
    public ConcurrentQueue<LineaDePagina> Red { get; } = new();

    /// <summary>Un cuadro JPEG del screencast, para el panel en vivo.</summary>
    public event Action<byte[]>? Cuadro;

    /// <summary>Terminó una descarga: la ruta del archivo en la carpeta de descargas.</summary>
    public event Action<string>? Descargado;

    public static string LeerRecurso(string nombre)
    {
        using var flujo = Assembly.GetExecutingAssembly().GetManifestResourceStream(nombre)
            ?? throw new InvalidOperationException($"Falta el recurso {nombre}.");
        using var lector = new StreamReader(flujo);
        return lector.ReadToEnd();
    }

    internal Task<JsonElement> EnviarAsync(string metodo, object? parametros = null, CancellationToken cancelacion = default, int timeoutMs = 60000) =>
        _navegador.Canal.EnviarAsync(metodo, parametros, Sesion, cancelacion, timeoutMs);

    /// <summary>
    /// Deja la pestaña lista para una prueba: consola, red y página habilitadas, <c>motor.js</c> en cada documento, el
    /// tamaño fijo de la pantalla probada y el agente sin "Headless".
    /// </summary>
    internal async Task PrepararAsync(CancellationToken cancelacion)
    {
        await EnviarAsync("Page.enable", cancelacion: cancelacion);
        await EnviarAsync("Runtime.enable", cancelacion: cancelacion);
        await EnviarAsync("Log.enable", cancelacion: cancelacion);
        await EnviarAsync("Network.enable", cancelacion: cancelacion);
        await EnviarAsync("Page.addScriptToEvaluateOnNewDocument", new { source = ScriptDelMotor.Value }, cancelacion);
        await EnviarAsync("Emulation.setDeviceMetricsOverride", new
        {
            width = _navegador.Opciones.Ancho,
            height = _navegador.Opciones.Alto,
            deviceScaleFactor = 1,
            mobile = false,
        }, cancelacion);
        await EnviarAsync("Emulation.setUserAgentOverride", new { userAgent = _navegador.AgenteSinHeadless }, cancelacion);
        // Sin foco emulado, un browser sin ventana no dispara focus/blur como un usuario, y Syncfusion los escucha.
        await EnviarAsync("Emulation.setFocusEmulationEnabled", new { enabled = true }, cancelacion);
    }

    /// <summary>Un script más que corre en cada documento nuevo antes que la página (lo usa la sesión para el localStorage).</summary>
    public Task AgregarScriptAsync(string script) => EnviarAsync("Page.addScriptToEvaluateOnNewDocument", new { source = script });

    public void VaciarConsola()
    {
        Consola.Clear();
        Red.Clear();
    }

    /// <summary>Navega recargando la página. Dentro de la app no se usa: recarga el WASM (ver <c>navegar</c>).</summary>
    public async Task CargarAsync(string url, int timeoutMs, CancellationToken cancelacion = default)
    {
        var cargada = _navegador.Canal.EsperarEventoAsync(e => e.Sesion == Sesion && e.Metodo == "Page.loadEventFired", timeoutMs, cancelacion);
        var resultado = await EnviarAsync("Page.navigate", new { url }, cancelacion);
        if (resultado.TryGetProperty("errorText", out var error) && error.GetString() is { Length: > 0 } texto)
        {
            throw new InvalidOperationException($"No se pudo abrir {url}: {texto}");
        }
        await cargada;
        await AsegurarMotorAsync(cancelacion);
    }

    /// <summary>Evalúa una expresión (esperando la promesa si devuelve una) y devuelve su valor.</summary>
    public async Task<JsonElement> EvaluarAsync(string expresion, CancellationToken cancelacion = default, int timeoutMs = 60000)
    {
        var resultado = await EnviarAsync("Runtime.evaluate", new
        {
            expression = expresion,
            awaitPromise = true,
            returnByValue = true,
        }, cancelacion, timeoutMs);
        if (resultado.TryGetProperty("exceptionDetails", out var excepcion))
        {
            var texto = excepcion.TryGetProperty("exception", out var e) && e.TryGetProperty("description", out var d)
                ? d.GetString()
                : excepcion.GetProperty("text").GetString();
            throw new InvalidOperationException($"Error en la página: {texto}");
        }
        return resultado.GetProperty("result").TryGetProperty("value", out var valor) ? valor : default;
    }

    /// <summary>Llama a una función de <c>window.__pruebas</c> con argumentos JSON.</summary>
    public Task<JsonElement> MotorAsync(string funcion, CancellationToken cancelacion, params object?[] argumentos)
    {
        var json = string.Join(", ", argumentos.Select(a => JsonSerializer.Serialize(a)));
        return EvaluarAsync($"window.__pruebas.{funcion}({json})", cancelacion);
    }

    /// <summary><c>motor.js</c> se inyecta en cada documento nuevo; en el que ya estaba abierto se evalúa una vez.</summary>
    public async Task AsegurarMotorAsync(CancellationToken cancelacion = default)
    {
        var hay = await EvaluarAsync("typeof window.__pruebas === 'object'", cancelacion);
        if (hay.ValueKind != JsonValueKind.True)
        {
            await EvaluarAsync(ScriptDelMotor.Value, cancelacion);
        }
    }

    /// <summary>Un clic de verdad en esas coordenadas: mover, apretar y soltar el botón izquierdo.</summary>
    public async Task ClicAsync(double x, double y, CancellationToken cancelacion = default)
    {
        await EnviarAsync("Input.dispatchMouseEvent", new { type = "mouseMoved", x, y }, cancelacion);
        await EnviarAsync("Input.dispatchMouseEvent", new { type = "mousePressed", x, y, button = "left", buttons = 1, clickCount = 1 }, cancelacion);
        await EnviarAsync("Input.dispatchMouseEvent", new { type = "mouseReleased", x, y, button = "left", buttons = 0, clickCount = 1 }, cancelacion);
    }

    /// <summary>
    /// Un doble clic de verdad: dos pares apretar/soltar con clickCount 1 y 2, como el mouse. Así llegan click, click y
    /// dblclick, que es lo que esperan los árboles de selección (AlgJerarquiaItemSelectorDialog).
    /// </summary>
    public async Task DobleClicAsync(double x, double y, CancellationToken cancelacion = default)
    {
        await EnviarAsync("Input.dispatchMouseEvent", new { type = "mouseMoved", x, y }, cancelacion);
        for (var clics = 1; clics <= 2; clics++)
        {
            await EnviarAsync("Input.dispatchMouseEvent", new { type = "mousePressed", x, y, button = "left", buttons = 1, clickCount = clics }, cancelacion);
            await EnviarAsync("Input.dispatchMouseEvent", new { type = "mouseReleased", x, y, button = "left", buttons = 0, clickCount = clics }, cancelacion);
        }
    }

    public Task PasarAsync(double x, double y, CancellationToken cancelacion = default) =>
        EnviarAsync("Input.dispatchMouseEvent", new { type = "mouseMoved", x, y }, cancelacion);

    /// <summary>
    /// Tipea tecla por tecla (keydown con el carácter y keyup): los filtros de Syncfusion escuchan las teclas, no sólo el
    /// valor del campo. La pausa entre teclas deja que el filtro alcance a buscar.
    /// </summary>
    public async Task TipearAsync(string texto, int pausaMs = 0, CancellationToken cancelacion = default)
    {
        foreach (var caracter in texto)
        {
            var c = caracter.ToString();
            await EnviarAsync("Input.dispatchKeyEvent", new { type = "keyDown", key = c, text = c, unmodifiedText = c }, cancelacion);
            await EnviarAsync("Input.dispatchKeyEvent", new { type = "keyUp", key = c }, cancelacion);
            if (pausaMs > 0)
            {
                await Task.Delay(pausaMs, cancelacion);
            }
        }
    }

    /// <summary>Selecciona todo el texto del campo con foco, como Ctrl+A.</summary>
    public async Task SeleccionarTodoAsync(CancellationToken cancelacion = default)
    {
        await EnviarAsync("Input.dispatchKeyEvent", new { type = "keyDown", key = "a", code = "KeyA", windowsVirtualKeyCode = 65, modifiers = 2, commands = new[] { "selectAll" } }, cancelacion);
        await EnviarAsync("Input.dispatchKeyEvent", new { type = "keyUp", key = "a", code = "KeyA", windowsVirtualKeyCode = 65, modifiers = 2 }, cancelacion);
    }

    /// <summary>Una tecla especial por su nombre: Enter, Tab, Escape, Backspace, Delete, flechas, Home, End.</summary>
    public async Task TeclaAsync(string nombre, CancellationToken cancelacion = default)
    {
        var (codigo, texto) = nombre switch
        {
            "Enter" => (13, "\r"),
            "Tab" => (9, (string?)null),
            "Escape" => (27, null),
            "Backspace" => (8, null),
            "Delete" => (46, null),
            "ArrowDown" => (40, null),
            "ArrowUp" => (38, null),
            "ArrowLeft" => (37, null),
            "ArrowRight" => (39, null),
            "Home" => (36, null),
            "End" => (35, null),
            _ => throw new ArgumentException($"Tecla desconocida: {nombre}. Se aceptan Enter, Tab, Escape, Backspace, Delete, ArrowDown, ArrowUp, ArrowLeft, ArrowRight, Home y End."),
        };
        await EnviarAsync("Input.dispatchKeyEvent", texto is null
            ? new { type = "rawKeyDown", key = nombre, code = nombre, windowsVirtualKeyCode = codigo }
            : new { type = "keyDown", key = nombre, code = nombre, windowsVirtualKeyCode = codigo, text = texto }, cancelacion);
        await EnviarAsync("Input.dispatchKeyEvent", new { type = "keyUp", key = nombre, code = nombre, windowsVirtualKeyCode = codigo }, cancelacion);
    }

    /// <summary>
    /// Un evento de mouse tal como lo hizo el usuario sobre el panel en vivo (control manual), en coordenadas de la
    /// página. <paramref name="tipo"/> es el de CDP: mouseMoved, mousePressed, mouseReleased o mouseWheel.
    /// </summary>
    public Task RatonAsync(string tipo, double x, double y, string boton, int botones, int clics, int modificadores, double deltaX, double deltaY,
        CancellationToken cancelacion = default) =>
        tipo == "mouseWheel"
            ? EnviarAsync("Input.dispatchMouseEvent", new { type = tipo, x, y, deltaX, deltaY, modifiers = modificadores }, cancelacion)
            : EnviarAsync("Input.dispatchMouseEvent", new { type = tipo, x, y, button = boton, buttons = botones, clickCount = clics, modifiers = modificadores }, cancelacion);

    /// <summary>
    /// Una tecla tal como la apretó el usuario sobre el panel en vivo (control manual). Con <paramref name="texto"/> es un
    /// carácter que se escribe; sin él, una tecla de control (flechas, Tab, Backspace, atajos con Ctrl).
    /// </summary>
    public Task TeclaManualAsync(bool baja, string tecla, string codigo, int codigoWindows, string? texto, int modificadores, CancellationToken cancelacion = default)
    {
        if (!baja)
        {
            return EnviarAsync("Input.dispatchKeyEvent", new { type = "keyUp", key = tecla, code = codigo, windowsVirtualKeyCode = codigoWindows, modifiers = modificadores }, cancelacion);
        }
        return texto is null
            ? EnviarAsync("Input.dispatchKeyEvent", new { type = "rawKeyDown", key = tecla, code = codigo, windowsVirtualKeyCode = codigoWindows, modifiers = modificadores }, cancelacion)
            : EnviarAsync("Input.dispatchKeyEvent", new { type = "keyDown", key = tecla, code = codigo, windowsVirtualKeyCode = codigoWindows, text = texto, unmodifiedText = texto, modifiers = modificadores }, cancelacion);
    }

    /// <summary>Captura PNG de la pantalla probada.</summary>
    public async Task<byte[]> CapturarAsync(CancellationToken cancelacion = default)
    {
        var captura = await EnviarAsync("Page.captureScreenshot", new { format = "png" }, cancelacion);
        return Convert.FromBase64String(captura.GetProperty("data").GetString()!);
    }

    /// <summary>Empieza a mandar cuadros al panel en vivo. Sólo mientras el panel se ve: oculto no cuesta nada.</summary>
    /// <summary>Pide cuadros de hasta ese ancho. Con otro ancho lo reinicia: el panel cambió de tamaño.</summary>
    public async Task IniciarScreencastAsync(int anchoMaximo)
    {
        var ancho = Math.Max(320, anchoMaximo);
        if (_screencast && ancho == _anchoDelScreencast)
        {
            return;
        }
        if (_screencast)
        {
            await EnviarAsync("Page.stopScreencast");
        }
        _screencast = true;
        _anchoDelScreencast = ancho;
        await EnviarAsync("Page.startScreencast", new { format = "jpeg", quality = 85, maxWidth = ancho, everyNthFrame = 1 });
    }

    public async Task DetenerScreencastAsync()
    {
        if (!_screencast)
        {
            return;
        }
        _screencast = false;
        await EnviarAsync("Page.stopScreencast");
    }

    private void AlEvento(EventoCdp evento)
    {
        if (evento.Metodo == "Browser.downloadProgress" && evento.Parametros.GetProperty("state").GetString() == "completed")
        {
            if (evento.Parametros.TryGetProperty("filePath", out var ruta) && ruta.GetString() is { } archivo)
            {
                Descargado?.Invoke(archivo);
            }
            return;
        }
        if (evento.Sesion != Sesion)
        {
            return;
        }

        switch (evento.Metodo)
        {
            case "Page.screencastFrame":
                // Sin la confirmación, el browser deja de mandar cuadros.
                _ = EnviarAsync("Page.screencastFrameAck", new { sessionId = evento.Parametros.GetProperty("sessionId").GetInt32() });
                Cuadro?.Invoke(Convert.FromBase64String(evento.Parametros.GetProperty("data").GetString()!));
                break;
            case "Runtime.consoleAPICalled":
                var argumentos = evento.Parametros.GetProperty("args").EnumerateArray()
                    .Select(a => a.TryGetProperty("value", out var v) ? v.ToString() : a.TryGetProperty("description", out var d) ? d.GetString() : "")
                    .Where(t => !string.IsNullOrEmpty(t));
                Consola.Enqueue(new(DateTime.Now, evento.Parametros.GetProperty("type").GetString() ?? "log", string.Join(" ", argumentos)));
                break;
            case "Runtime.exceptionThrown":
                var detalle = evento.Parametros.GetProperty("exceptionDetails");
                var descripcion = detalle.TryGetProperty("exception", out var e) && e.TryGetProperty("description", out var dd) ? dd.GetString() : detalle.GetProperty("text").GetString();
                Consola.Enqueue(new(DateTime.Now, "error", $"página: {descripcion}"));
                break;
            case "Log.entryAdded":
                var entrada = evento.Parametros.GetProperty("entry");
                Consola.Enqueue(new(DateTime.Now, entrada.GetProperty("level").GetString() ?? "log", entrada.GetProperty("text").GetString() ?? ""));
                break;
            case "Network.responseReceived":
                var respuesta = evento.Parametros.GetProperty("response");
                var estado = respuesta.GetProperty("status").GetInt32();
                if (estado >= 400)
                {
                    Red.Enqueue(new(DateTime.Now, estado.ToString(), respuesta.GetProperty("url").GetString() ?? ""));
                }
                break;
            case "Network.loadingFailed":
                if (!evento.Parametros.TryGetProperty("canceled", out var cancelado) || !cancelado.GetBoolean())
                {
                    Red.Enqueue(new(DateTime.Now, "falló", evento.Parametros.GetProperty("errorText").GetString() ?? ""));
                }
                break;
        }
    }
}
