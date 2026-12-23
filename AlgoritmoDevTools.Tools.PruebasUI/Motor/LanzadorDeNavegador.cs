using System.Diagnostics;
using Microsoft.Win32;

namespace AlgoritmoDevTools.Tools.PruebasUI.Motor;

/// <summary>Cómo arrancar el browser de pruebas.</summary>
/// <param name="Perfil">Carpeta de perfil propia. Nunca la del desarrollador.</param>
/// <param name="SinVentana">Las corridas van sin ventana; login y grabación, con ventana.</param>
/// <param name="UrlDeAplicacion">Con ventana, se abre en modo aplicación (<c>--app</c>) sobre esta dirección.</param>
public sealed record OpcionesDeNavegador(
    string Ejecutable,
    string Perfil,
    bool SinVentana,
    int Ancho,
    int Alto,
    string? UrlDeAplicacion = null,
    bool PreferirPipe = true);

/// <summary>Encuentra el Edge o el Chrome instalado.</summary>
public static class UbicadorDeNavegador
{
    /// <summary>"msedge" o "chrome": la ruta del ejecutable, o null si no está instalado.</summary>
    public static string? Buscar(string nombre)
    {
        var exe = nombre.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? nombre : nombre + ".exe";
        foreach (var raiz in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var clave = raiz.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exe}");
            if (clave?.GetValue(null) is string ruta && File.Exists(ruta.Trim('"')))
            {
                return ruta.Trim('"');
            }
        }

        var conocidas = exe.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase)
            ? new[] { @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe", @"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe" }
            : [@"%ProgramFiles%\Google\Chrome\Application\chrome.exe", @"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe", @"%LOCALAPPDATA%\Google\Chrome\Application\chrome.exe"];
        return conocidas.Select(Environment.ExpandEnvironmentVariables).FirstOrDefault(File.Exists);
    }

    /// <summary>La política de empresa que bloquea la depuración remota o el modo sin ventana, o null si no hay ninguna.</summary>
    public static string? PoliticaQueBloquea(string nombre)
    {
        var producto = nombre.Contains("edge", StringComparison.OrdinalIgnoreCase) ? @"Microsoft\Edge" : @"Google\Chrome";
        foreach (var raiz in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var clave = raiz.OpenSubKey($@"SOFTWARE\Policies\{producto}");
            if (clave is null)
            {
                continue;
            }
            // RemoteDebuggingAllowed = 0 corta CDP; HeadlessMode = 2 prohíbe el modo sin ventana.
            if (clave.GetValue("RemoteDebuggingAllowed") is int depuracion && depuracion == 0)
            {
                return $@"{raiz.Name}\SOFTWARE\Policies\{producto}\RemoteDebuggingAllowed = 0";
            }
            if (clave.GetValue("HeadlessMode") is int sinVentana && sinVentana == 2)
            {
                return $@"{raiz.Name}\SOFTWARE\Policies\{producto}\HeadlessMode = 2";
            }
        }
        return null;
    }
}

/// <summary>
/// Arranca el browser de pruebas y lo conecta por CDP: primero por pipe y, si no responde, por un puerto al azar en
/// 127.0.0.1. Antes cierra el browser que haya quedado vivo sobre el mismo perfil.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static class LanzadorDeNavegador
{
    /// <summary>
    /// Se bloquea la salida a todo lo que no sea localhost: una prueba nunca llega a internet. Sin proxy, porque el proxy
    /// resolvería los nombres por su cuenta.
    /// </summary>
    internal const string SoloLocalhost = "--host-resolver-rules=MAP * ~NOTFOUND , EXCLUDE localhost";

    /// <summary>
    /// Sin esto, si DevTools corre con una capa de compatibilidad de Windows (<c>__COMPAT_LAYER</c>, que el browser hereda),
    /// Edge termina con código 0 y se relanza en otro proceso: se pierden el pipe y el proceso, y el perfil queda tomado.
    /// </summary>
    internal const string SinRelanzarse = "--edge-skip-compat-layer-relaunch";

    private const string ArchivoDelProceso = "devtools-pid.txt";

    public static async Task<NavegadorDePruebas> LanzarAsync(OpcionesDeNavegador opciones, Action<string>? avisar = null, CancellationToken cancelacion = default)
    {
        Directory.CreateDirectory(opciones.Perfil);
        CerrarElQueQuedo(opciones.Perfil);

        if (opciones.PreferirPipe)
        {
            Process? proceso = null;
            try
            {
                var (conPipe, transporte) = ProcesoConPipe.Arrancar(opciones.Ejecutable, Argumentos(opciones, "--remote-debugging-pipe"));
                proceso = conPipe;
                var canal = new CanalCdp(transporte);
                await canal.EnviarAsync("Browser.getVersion", cancelacion: cancelacion, timeoutMs: 15000);
                return await NavegadorDePruebas.CrearAsync(proceso, canal, opciones, cancelacion);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancelacion.IsCancellationRequested)
            {
                avisar?.Invoke($"El pipe de CDP no respondió ({ex.Message}); se usa un puerto local.");
                Matar(proceso);
                await EsperarQueSuelteElPerfil(opciones.Perfil, cancelacion);
            }
        }

        var archivoDelPuerto = Path.Combine(opciones.Perfil, "DevToolsActivePort");
        File.Delete(archivoDelPuerto);
        // Mismo arranque que con pipe (sin heredar nada y dentro del job), para que un browser huérfano no quede vivo.
        var conPuerto = ProcesoConPipe.ArrancarSinPipe(opciones.Ejecutable, Argumentos(opciones, "--remote-debugging-port=0"));
        try
        {
            var (puerto, ruta) = await LeerPuertoAsync(archivoDelPuerto, conPuerto, cancelacion);
            var canal = new CanalCdp(await TransporteWebSocket.ConectarAsync(puerto, ruta, cancelacion));
            return await NavegadorDePruebas.CrearAsync(conPuerto, canal, opciones, cancelacion);
        }
        catch
        {
            Matar(conPuerto);
            throw;
        }
    }

    internal static IEnumerable<string> Argumentos(OpcionesDeNavegador opciones, string transporte)
    {
        if (opciones.SinVentana)
        {
            yield return "--headless=new";
        }
        else
        {
            // Con ventana, Edge avisa "Estás usando una marca de línea de comandos no admitida" por --host-resolver-rules.
            // --test-type es la marca de las ventanas de automatización: el cartel no sale y el bloqueo sigue igual.
            yield return "--test-type";
        }
        yield return $"--user-data-dir={opciones.Perfil}";
        yield return transporte;
        yield return "--no-first-run";
        yield return "--no-default-browser-check";
        yield return "--disable-sync";
        yield return "--no-proxy-server";
        yield return SoloLocalhost;
        yield return SinRelanzarse;
        yield return $"--window-size={opciones.Ancho},{opciones.Alto}";
        yield return opciones.UrlDeAplicacion is null ? "about:blank" : $"--app={opciones.UrlDeAplicacion}";
    }

    /// <summary>Anota qué proceso usa el perfil, para cerrarlo la próxima vez si DevTools se cortó sin cerrarlo.</summary>
    internal static void Anotar(string perfil, Process proceso)
    {
        try
        {
            File.WriteAllText(Path.Combine(perfil, ArchivoDelProceso), $"{proceso.Id}|{proceso.StartTime.Ticks}");
        }
        catch (Exception)
        {
            // Sin la anotación sólo se pierde la limpieza del arranque siguiente.
        }
    }

    /// <summary>
    /// Cierra el browser que quedó sobre el perfil de pruebas. Se lo reconoce por el número de proceso y su hora de
    /// arranque anotados: nunca por nombre, porque el desarrollador tiene su propio Edge abierto.
    /// </summary>
    private static void CerrarElQueQuedo(string perfil)
    {
        var archivo = Path.Combine(perfil, ArchivoDelProceso);
        if (!File.Exists(archivo))
        {
            return;
        }
        try
        {
            var partes = File.ReadAllText(archivo).Split('|');
            var proceso = Process.GetProcessById(int.Parse(partes[0]));
            if (proceso.StartTime.Ticks == long.Parse(partes[1]))
            {
                Matar(proceso);
            }
        }
        catch (Exception)
        {
            // Ya no existe, o el número lo reusó otro proceso: no hay nada que cerrar.
        }
        File.Delete(archivo);
    }

    internal static void Matar(Process? proceso)
    {
        try
        {
            if (proceso is { HasExited: false })
            {
                proceso.Kill(entireProcessTree: true);
                proceso.WaitForExit(5000);
            }
        }
        catch (Exception)
        {
            // Ya terminó.
        }
    }

    private static async Task EsperarQueSuelteElPerfil(string perfil, CancellationToken cancelacion)
    {
        var bloqueo = Path.Combine(perfil, "lockfile");
        for (var i = 0; i < 20 && File.Exists(bloqueo); i++)
        {
            try
            {
                File.Delete(bloqueo);
            }
            catch (IOException)
            {
                await Task.Delay(250, cancelacion);
            }
        }
    }

    private static async Task<(int Puerto, string Ruta)> LeerPuertoAsync(string archivo, Process proceso, CancellationToken cancelacion)
    {
        for (var intento = 0; intento < 120; intento++)
        {
            if (proceso.HasExited)
            {
                throw new InvalidOperationException($"El browser de pruebas terminó al arrancar (código {proceso.ExitCode}).");
            }
            if (File.Exists(archivo))
            {
                try
                {
                    var lineas = await File.ReadAllLinesAsync(archivo, cancelacion);
                    if (lineas.Length >= 2 && int.TryParse(lineas[0], out var puerto))
                    {
                        return (puerto, lineas[1]);
                    }
                }
                catch (IOException)
                {
                    // Lo está escribiendo.
                }
            }
            await Task.Delay(250, cancelacion);
        }
        throw new TimeoutException("El browser de pruebas no informó su puerto de CDP en 30 s.");
    }
}
