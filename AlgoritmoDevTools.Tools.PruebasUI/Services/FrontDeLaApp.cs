using System.Diagnostics;
using System.Text;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>En qué anda el front de la app.</summary>
public enum EstadoDelFront
{
    Detenido,
    Compilando,
    Arrancando,
    Arriba,
    Fallo,

    /// <summary>Lo levantó otro (Visual Studio, otra consola): se ve por el puerto, no se toca solo.</summary>
    Ajeno,
}

/// <summary>Cómo se levanta el front: el comando, su carpeta y la dirección que tiene que responder.</summary>
public sealed record ComandoDelFront(string Ejecutable, IReadOnlyList<string> Argumentos, string Carpeta, string Url)
{
    /// <summary>
    /// <c>dotnet run --project &lt;repos.ui&gt;\&lt;front.proyecto&gt; --launch-profile "&lt;front.perfil&gt;"</c>: el
    /// perfil «WASM.Server DEV» escucha en https 5590 y http 5190 (que redirige a https) y trae las variables de Dapr. <c>dotnet run</c> compila antes.
    /// Sin <paramref name="compilar"/> suma <c>--no-build</c> al final: usa lo último compilado, también el WASM del
    /// Client. El proyecto queda siempre en <c>Argumentos[2]</c> (lo lee <c>ChequeoDeInstalacion</c>).
    /// </summary>
    public static ComandoDelFront De(ConfiguracionDePruebas configuracion, bool compilar = true)
    {
        var repoUi = Path.GetFullPath(Path.Combine(configuracion.Raiz, configuracion.Repos.GetValueOrDefault("ui") ?? @"..\Algoritmo.SoftCerealCore.UI"));
        var proyecto = Path.Combine(repoUi, configuracion.Front.Proyecto);
        string[] argumentos = ["run", "--project", proyecto, "--launch-profile", configuracion.Front.Perfil];
        return new ComandoDelFront("dotnet", compilar ? argumentos : [.. argumentos, "--no-build"], Path.GetDirectoryName(proyecto)!, configuracion.UrlBase);
    }

    /// <summary>Si el comando compila antes de levantar (no lleva <c>--no-build</c>).</summary>
    public bool Compila => !Argumentos.Contains("--no-build");
}

/// <summary>
/// El front de la app (<c>Algoritmo.SoftCerealCore.UI.WASM.Server</c>) levantado desde Pruebas de pantalla. Corre por
/// <c>cmd</c> con la salida a <c>front.log</c>: así sigue vivo y legible aunque se cierre DevTools, como Tye, y al volver a
/// abrir se lo reconoce como propio por <c>front-pid.txt</c> (número y hora de arranque). Reiniciar termina sólo el árbol
/// del proceso propio; uno que levantó otro se corta únicamente si el desarrollador lo confirma.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class FrontDeLaApp
{
    private const int LineasEnPantalla = 60;

    private readonly string _log;
    private readonly string _archivoDelProceso;
    private readonly LinkedList<string> _lineas = new();
    private readonly object _candado = new();
    private Process? _proceso;
    private CancellationTokenSource? _vigilancia;
    private bool _deteniendo;

    public FrontDeLaApp(string carpetaDeDatos)
    {
        Directory.CreateDirectory(carpetaDeDatos);
        _log = Path.Combine(carpetaDeDatos, "front.log");
        _archivoDelProceso = Path.Combine(carpetaDeDatos, "front-pid.txt");
    }

    public EstadoDelFront Estado { get; private set; } = EstadoDelFront.Detenido;

    /// <summary>Qué proceso es: el propio, o el ajeno que escucha en el puerto.</summary>
    public string? Detalle { get; private set; }

    /// <summary>El proceso ajeno que escucha en el puerto de la app, si lo hay.</summary>
    public int? ProcesoAjeno { get; private set; }

    public string Log => _log;

    public bool EsPropio => _proceso is { HasExited: false };

    public event Action? Cambio;

    /// <summary>Las últimas líneas de la salida de <c>dotnet run</c>.</summary>
    public IReadOnlyList<string> Lineas
    {
        get
        {
            lock (_candado)
            {
                return [.. _lineas];
            }
        }
    }

    /// <summary>
    /// Mira cómo está el front: el propio de esta sesión o de una anterior (por <c>front-pid.txt</c>), uno ajeno en el
    /// puerto, o ninguno.
    /// </summary>
    public async Task RevisarAsync(string url, CancellationToken cancelacion = default)
    {
        if (_proceso is null && LeerProcesoAnotado() is { } anotado)
        {
            _proceso = anotado;
            Vigilar(url, desdeElPrincipio: false);
        }
        if (EsPropio)
        {
            return;
        }

        var puerto = new Uri(url).Port;
        ProcesoAjeno = await Task.Run(() => Versiones.ProcesoQueEscucha(puerto), cancelacion);
        if (ProcesoAjeno is { } pid)
        {
            Cambiar(EstadoDelFront.Ajeno, $"levantado fuera de DevTools: {NombreDe(pid)} (proceso {pid})");
            return;
        }
        if (Estado is not EstadoDelFront.Fallo)
        {
            Cambiar(EstadoDelFront.Detenido, null);
        }
    }

    /// <summary>Levanta el front. Si ya hay uno escuchando en el puerto, no levanta otro.</summary>
    public async Task LevantarAsync(ComandoDelFront comando, CancellationToken cancelacion = default)
    {
        await RevisarAsync(comando.Url, cancelacion);
        if (EsPropio || Estado == EstadoDelFront.Ajeno)
        {
            return;
        }
        if (!Directory.Exists(comando.Carpeta))
        {
            Cambiar(EstadoDelFront.Fallo, $"No está la carpeta del front: {comando.Carpeta}. Revisá \"repos.ui\" y \"front.proyecto\" en pruebas.json.");
            return;
        }

        lock (_candado)
        {
            _lineas.Clear();
        }
        File.WriteAllText(_log, $"{DateTime.Now:dd/MM HH:mm:ss} · {comando.Ejecutable} {string.Join(' ', comando.Argumentos)}{Environment.NewLine}", new UTF8Encoding(false));
        var linea = string.Join(' ', comando.Argumentos.Select(a => Motor.ProcesoConPipe.Citar(a)).Prepend(Motor.ProcesoConPipe.Citar(comando.Ejecutable)));
        var inicio = new ProcessStartInfo("cmd.exe")
        {
            // La salida va a un archivo y no a DevTools: si DevTools se cierra, el front sigue y su log también.
            Arguments = $"/d /s /c \"chcp 65001 >nul & {linea} >> \"{_log}\" 2>&1\"",
            WorkingDirectory = comando.Carpeta,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        inicio.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        _proceso = Process.Start(inicio) ?? throw new InvalidOperationException("No arrancó cmd.exe.");
        File.WriteAllText(_archivoDelProceso, $"{_proceso.Id}|{_proceso.StartTime.Ticks}");
        _deteniendo = false;
        // Sin compilar arranca directo: «Now listening on» sólo pasa de Compilando a Arrancando, y Arrancando ya se vigila.
        Cambiar(comando.Compila ? EstadoDelFront.Compilando : EstadoDelFront.Arrancando, $"proceso {_proceso.Id}{(comando.Compila ? "" : ", sin compilar")}");
        Vigilar(comando.Url, desdeElPrincipio: true);
    }

    /// <summary>Detiene el front propio: su proceso y todos sus hijos, nada más.</summary>
    public async Task DetenerAsync(string url)
    {
        if (_proceso is null)
        {
            return;
        }
        _deteniendo = true;
        _vigilancia?.Cancel();
        try
        {
            if (!_proceso.HasExited)
            {
                _proceso.Kill(entireProcessTree: true);
                await _proceso.WaitForExitAsync(new CancellationTokenSource(15000).Token);
            }
        }
        catch (Exception)
        {
            // Ya terminó.
        }
        _proceso = null;
        File.Delete(_archivoDelProceso);
        await EsperarPuertoLibreAsync(url);
        Cambiar(EstadoDelFront.Detenido, null);
    }

    /// <summary>
    /// Reinicia: detiene el propio y vuelve a levantar, que recompila. Si el que escucha es ajeno, sólo lo corta con
    /// <paramref name="cortarAjeno"/> (la pantalla lo confirma antes con el desarrollador).
    /// </summary>
    public async Task ReiniciarAsync(ComandoDelFront comando, bool cortarAjeno, CancellationToken cancelacion = default)
    {
        await RevisarAsync(comando.Url, cancelacion);
        if (EsPropio)
        {
            await DetenerAsync(comando.Url);
        }
        else if (Estado == EstadoDelFront.Ajeno)
        {
            if (!cortarAjeno || ProcesoAjeno is not { } pid)
            {
                return;
            }
            try
            {
                Process.GetProcessById(pid).Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
                // Terminó solo mientras tanto.
            }
            await EsperarPuertoLibreAsync(comando.Url);
            Cambiar(EstadoDelFront.Detenido, null);
        }
        await LevantarAsync(comando, cancelacion);
    }

    /// <summary>
    /// Lee <c>front.log</c> a medida que crece y mira si la app responde: compilando → arrancando (Now listening on) →
    /// arriba (responde). Si el proceso termina sin que lo hayan detenido, falló.
    /// </summary>
    private void Vigilar(string url, bool desdeElPrincipio)
    {
        _vigilancia?.Cancel();
        _vigilancia = new CancellationTokenSource();
        var cancelacion = _vigilancia.Token;
        var proceso = _proceso!;
        _ = Task.Run(async () =>
        {
            long posicion = desdeElPrincipio ? 0 : Math.Max(0, new FileInfo(_log) is { Exists: true } f ? f.Length - 8000 : 0);
            var pendiente = "";
            while (!cancelacion.IsCancellationRequested)
            {
                try
                {
                    if (File.Exists(_log))
                    {
                        using var flujo = new FileStream(_log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        if (flujo.Length > posicion)
                        {
                            flujo.Seek(posicion, SeekOrigin.Begin);
                            using var lector = new StreamReader(flujo, Encoding.UTF8);
                            var nuevo = pendiente + await lector.ReadToEndAsync(cancelacion);
                            posicion = flujo.Length;
                            var partes = nuevo.Split('\n');
                            pendiente = partes[^1];
                            Sumar(partes[..^1].Select(p => p.TrimEnd('\r')));
                        }
                    }

                    if (proceso.HasExited)
                    {
                        if (!_deteniendo)
                        {
                            var error = Lineas.LastOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)) ?? "el proceso terminó";
                            Cambiar(EstadoDelFront.Fallo, error);
                        }
                        return;
                    }
                    if (Estado is EstadoDelFront.Compilando or EstadoDelFront.Arrancando or EstadoDelFront.Detenido
                        && await ChequeoDeInstalacion.AppRespondeAsync(url, cancelacion))
                    {
                        Cambiar(EstadoDelFront.Arriba, $"proceso {proceso.Id}");
                    }
                }
                catch (Exception) when (!cancelacion.IsCancellationRequested)
                {
                    // Un tropiezo leyendo el log no corta la vigilancia.
                }
                await Task.Delay(700, cancelacion).ContinueWith(_ => { });
            }
        });
    }

    private void Sumar(IEnumerable<string> nuevas)
    {
        var cambio = false;
        lock (_candado)
        {
            foreach (var linea in nuevas.Where(l => l.Length > 0))
            {
                _lineas.AddLast(linea);
                if (_lineas.Count > LineasEnPantalla)
                {
                    _lineas.RemoveFirst();
                }
                if (linea.Contains("Now listening on", StringComparison.OrdinalIgnoreCase) && Estado == EstadoDelFront.Compilando)
                {
                    Estado = EstadoDelFront.Arrancando;
                }
                cambio = true;
            }
        }
        if (cambio)
        {
            Cambio?.Invoke();
        }
    }

    private Process? LeerProcesoAnotado()
    {
        if (!File.Exists(_archivoDelProceso))
        {
            return null;
        }
        try
        {
            var partes = File.ReadAllText(_archivoDelProceso).Split('|');
            var proceso = Process.GetProcessById(int.Parse(partes[0]));
            return proceso.StartTime.Ticks == long.Parse(partes[1]) && !proceso.HasExited ? proceso : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async Task EsperarPuertoLibreAsync(string url)
    {
        var puerto = new Uri(url).Port;
        for (var i = 0; i < 30 && Versiones.ProcesoQueEscucha(puerto) is not null; i++)
        {
            await Task.Delay(500);
        }
    }

    private static string NombreDe(int pid)
    {
        try
        {
            return Process.GetProcessById(pid).ProcessName;
        }
        catch (Exception)
        {
            return "?";
        }
    }

    private void Cambiar(EstadoDelFront estado, string? detalle)
    {
        Estado = estado;
        Detalle = detalle;
        Cambio?.Invoke();
    }
}
