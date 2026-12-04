using System.Diagnostics;
using System.Text;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>
/// Los dos botones de Seguridad de Pruebas de pantalla. «Update database» corre el actualizador habitual sólo para
/// Seguridad (<c>Utils/DataBase/Objects/31_MigrationsIncrementalAddUpdate.ps1 -Domain Seguridad</c>, unos 6 minutos).
/// «Dar permisos» le concede al Administrador General del usuario del login automático lo que le falte, para que vea
/// los puntos de menú nuevos. La salida va a <c>seguridad.log</c> en la carpeta de datos y las últimas líneas a la pantalla.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class ActualizadorDeSeguridad(string carpetaDeDatos)
{
    private const int LineasEnPantalla = 60;
    private const string Script = "31_MigrationsIncrementalAddUpdate.ps1";

    private readonly LinkedList<string> _lineas = new();
    private readonly object _candado = new();

    public string Log { get; } = Path.Combine(carpetaDeDatos, "seguridad.log");

    public bool Corriendo { get; private set; }

    /// <summary>En qué anda o cómo terminó la última vez.</summary>
    public string? Detalle { get; private set; }

    public bool Fallo { get; private set; }

    public event Action? Cambio;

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
    /// «Update database»: corre el actualizador de Seguridad aunque el catálogo ya coincida (migraciones u objetos
    /// nuevos). No corre si el catálogo del código no está compilado en el API que corre, ni si el actualizador apunta a
    /// otra base que <c>baseLocal</c>.
    /// </summary>
    public Task ActualizarBaseAsync(ConfiguracionDePruebas configuracion) => CorrerAsync("Revisando el catálogo de Seguridad...", async () =>
    {
        var catalogo = await SeguridadLocal.CatalogoAsync(configuracion);
        if (catalogo.HayQueCompilar)
        {
            // El actualizador publicaría el catálogo nuevo y el API que corre seguiría esperando el viejo.
            throw new InvalidOperationException(catalogo.Detalle);
        }
        await CorrerActualizadorAsync(configuracion);
        catalogo = await SeguridadLocal.CatalogoAsync(configuracion);
        if (catalogo.Ok == false)
        {
            throw new InvalidOperationException($"El actualizador terminó pero el catálogo sigue sin coincidir: {catalogo.Detalle}");
        }
        Cambiar($"Base de Seguridad actualizada. Catálogo: {catalogo.Detalle}");
    });

    /// <summary>
    /// «Dar permisos»: le concede al Administrador General del usuario las acciones activas que le falten. Devuelve
    /// false si falló. Quien lo llama descarta la sesión guardada, porque el menú se arma al iniciar sesión.
    /// </summary>
    public async Task<bool> ConcederPermisosAsync(ConfiguracionDePruebas configuracion, string usuario, string grupo)
    {
        await CorrerAsync($"Concediendo al Administrador General de {usuario} lo que le falta...", async () =>
        {
            var concedidas = await SeguridadLocal.ConcederAlAdministradorGeneralAsync(configuracion, usuario, grupo);
            Cambiar(concedidas == 0
                ? $"{usuario} ya tenía todos los permisos. Se descartó la sesión guardada: la próxima tanda entra de nuevo y arma el menú."
                : $"Se concedieron {concedidas} acciones al Administrador General de {usuario}. Se descartó la sesión guardada: la próxima tanda entra de nuevo y arma el menú con los permisos nuevos.");
        });
        return !Fallo;
    }

    private async Task CorrerAsync(string inicio, Func<Task> trabajo)
    {
        if (Corriendo)
        {
            return;
        }
        Corriendo = true;
        Fallo = false;
        lock (_candado)
        {
            _lineas.Clear();
        }
        File.WriteAllText(Log, "", new UTF8Encoding(false));
        Cambiar(inicio);
        try
        {
            await trabajo();
        }
        catch (Exception ex)
        {
            Fallo = true;
            Cambiar(ex.Message);
        }
        finally
        {
            Corriendo = false;
            Cambio?.Invoke();
        }
    }

    private async Task CorrerActualizadorAsync(ConfiguracionDePruebas configuracion)
    {
        var carpeta = Path.Combine(SeguridadLocal.RepoBack(configuracion), "Utils", "DataBase", "Objects");
        var script = Path.Combine(carpeta, Script);
        if (!File.Exists(script))
        {
            throw new InvalidOperationException($"No está el actualizador {script}: revisá \"repos.back\" en pruebas.json.");
        }

        // El actualizador toma la base de su propia configuración (Utils/DataBase/AlgDomainFunctions.psm1), no de
        // pruebas.json: si apunta a otra, actualizaría una base que las pruebas no usan.
        Cambiar("Revisando a qué base apunta el actualizador...");
        var ayuda = new List<string>();
        await PowerShellAsync(carpeta, $"& '{script}' -Help", ayuda.Add);
        var baseDelScript = Valor(ayuda, "Base");
        var servidorDelScript = Valor(ayuda, "Servidor");
        if (!string.Equals(baseDelScript, configuracion.BaseLocal.Base, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(servidorDelScript, configuracion.BaseLocal.Servidor, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"El actualizador apunta a {servidorDelScript ?? "?"} · {baseDelScript ?? "?"} y las pruebas usan "
                + $"{configuracion.BaseLocal.Servidor} · {configuracion.BaseLocal.Base}. No se corrió: alineá baseLocal en pruebas.json o la configuración del actualizador.");
        }

        Cambiar($"Corriendo el actualizador de Seguridad sobre {baseDelScript} (tarda unos minutos)...");
        var codigo = await PowerShellAsync(carpeta, $"& '{script}' -Domain Seguridad", Anotar);
        if (codigo != 0)
        {
            throw new InvalidOperationException($"El actualizador terminó con error (código {codigo}). La salida completa está en {Log}.");
        }
    }

    private static string? Valor(IEnumerable<string> lineas, string clave) =>
        lineas.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(clave + " ", StringComparison.Ordinal))?[clave.Length..].Trim();

    private static async Task<int> PowerShellAsync(string carpeta, string comando, Action<string> linea)
    {
        var inicio = new ProcessStartInfo("powershell.exe")
        {
            WorkingDirectory = carpeta,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argumento in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
                     $"[Console]::OutputEncoding = [Text.Encoding]::UTF8; $ErrorActionPreference = 'Stop'; {comando}; exit $LASTEXITCODE" })
        {
            inicio.ArgumentList.Add(argumento);
        }
        inicio.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        using var proceso = new Process { StartInfo = inicio };
        proceso.OutputDataReceived += (_, e) => { if (e.Data is not null) linea(e.Data); };
        proceso.ErrorDataReceived += (_, e) => { if (e.Data is not null) linea(e.Data); };
        proceso.Start();
        proceso.BeginOutputReadLine();
        proceso.BeginErrorReadLine();
        await proceso.WaitForExitAsync();
        return proceso.ExitCode;
    }

    private void Anotar(string linea)
    {
        lock (_candado)
        {
            _lineas.AddLast(linea);
            while (_lineas.Count > LineasEnPantalla)
            {
                _lineas.RemoveFirst();
            }
            File.AppendAllText(Log, linea + Environment.NewLine, new UTF8Encoding(false));
        }
        Cambio?.Invoke();
    }

    private void Cambiar(string detalle)
    {
        Detalle = detalle;
        Anotar(detalle);
    }
}
