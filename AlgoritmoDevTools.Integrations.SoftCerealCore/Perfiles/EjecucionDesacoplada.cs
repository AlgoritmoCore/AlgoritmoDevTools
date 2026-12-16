using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Actualizaciones;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

/// <summary>Una acción larga de dev.ps1 que corre fuera de DevTools.</summary>
/// <param name="Accion">Texto para mostrar: "Crear la base", "Actualizar la base"…</param>
/// <param name="Log">Archivo donde el proceso va dejando su salida; al terminar escribe el código en <c>Log.exit</c>.</param>
/// <param name="Total">Pasos esperados de la migración, o null si la acción no recorre dominios.</param>
/// <param name="Previos">Pasos que ya se hicieron antes de esta corrida (al retomar con -FromDomain): el avance arranca ahí.</param>
public sealed record EstadoDeEjecucion(string Accion, string Perfil, string Log, int Pid, DateTime Inicio, int? Total, int Previos = 0);

/// <summary>
/// Corre db 30 / db 31 / db adopt desacoplados del proceso de DevTools: si la aplicación se cierra, la acción sigue,
/// y al volver a abrirla se retoma leyendo su log. Sólo hay una en curso por vez.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.Perfiles/README.referencia-tecnica-funcional-perfiles-de-desarrollo.md.</remarks>
public static class EjecucionDesacoplada
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string Carpeta => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlgoritmoDevTools", "Perfiles", "ejecuciones");

    private static string ArchivoDeEstado => Path.Combine(Carpeta, "en-curso.json");

    /// <summary>La acción registrada, terminada o no, o null si no hay ninguna.</summary>
    public static EstadoDeEjecucion? Actual()
    {
        try
        {
            return File.Exists(ArchivoDeEstado)
                ? JsonSerializer.Deserialize<EstadoDeEjecucion>(File.ReadAllText(ArchivoDeEstado))
                : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// La acción de dev.ps1 (30, 31, adopt, restaurar) que sigue corriendo, o null. Lee el estado en disco, así que
    /// sirve desde cualquier ventana: el Selector y la barra la usan para no levantar Tye en medio de una migración.
    /// </summary>
    public static EstadoDeEjecucion? EnCurso() => Actual() is { } estado && CodigoDeSalida(estado) is null ? estado : null;

    /// <summary>Por qué no se puede levantar Tye mientras corre <paramref name="estado"/>: el texto del aviso.</summary>
    public static string MotivoParaNoLevantar(EstadoDeEjecucion estado) =>
        $"No se puede levantar el entorno mientras corre «{estado.Accion}» sobre el perfil {estado.Perfil}: dev.ps1 escribe en la base "
        + "y exige que Tye, las APIs y la UI estén detenidos. Esperá a que termine (se ve en Migraciones o en Perfiles).";

    /// <param name="argumentos">Los de dev.ps1; sus dos primeros también nombran el log.</param>
    /// <param name="lanzar">Otro lanzamiento en lugar de dev.ps1 (la restauración): recibe el log y devuelve el PID.</param>
    public static EstadoDeEjecucion Iniciar(string accion, string perfil, IReadOnlyList<string> argumentos, int? total, int previos = 0,
        Func<string, int>? lanzar = null, string identificadorLog = "")
    {
        Directory.CreateDirectory(Carpeta);
        var log = Path.Combine(Carpeta, $"{DateTime.Now:yyyyMMdd-HHmmss}-{argumentos.FirstOrDefault()}-{argumentos.ElementAtOrDefault(1)}{identificadorLog}.log");
        File.WriteAllText(log, string.Empty, new UTF8Encoding(false));
        var pid = lanzar is null ? LanzadorDevPs1.IniciarDesacoplado(argumentos, log) : lanzar(log);
        var estado = new EstadoDeEjecucion(accion, perfil, log, pid, DateTime.Now, total, previos);
        File.WriteAllText(ArchivoDeEstado, JsonSerializer.Serialize(estado, Json));
        return estado;
    }

    /// <summary>
    /// Código de salida si terminó; null si sigue corriendo. Un proceso que ya no existe y no dejó código terminó
    /// cortado (se cerró la consola o se apagó la máquina): devuelve -1.
    /// </summary>
    public static int? CodigoDeSalida(EstadoDeEjecucion estado)
    {
        var archivo = estado.Log + ".exit";
        if (File.Exists(archivo))
        {
            return int.TryParse(File.ReadAllText(archivo).Trim(), out var codigo) ? codigo : -1;
        }
        return SigueVivo(estado) ? null : -1;
    }

    /// <summary>Lo que el log tiene desde la posición indicada; actualiza la posición.</summary>
    public static string LeerDesde(EstadoDeEjecucion estado, ref long posicion)
    {
        try
        {
            using var stream = new FileStream(estado.Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= posicion)
            {
                return string.Empty;
            }
            stream.Seek(posicion, SeekOrigin.Begin);
            using var lector = new StreamReader(stream, Encoding.UTF8);
            var texto = lector.ReadToEnd();
            posicion = stream.Length;
            return texto;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    /// <summary>Olvida la acción terminada una vez mostrado su resultado. El log queda en la carpeta.</summary>
    public static void Descartar()
    {
        if (File.Exists(ArchivoDeEstado))
        {
            File.Delete(ArchivoDeEstado);
        }
    }

    /// <summary>La copia de referencia necesita terminar su limpieza antes de salir.</summary>
    public static bool PuedeDetener(EstadoDeEjecucion estado) =>
        estado.Accion != PlanesDeActualizacionService.AccionTraerReferencia;

    /// <summary>
    /// Corta la ejecución con todo su árbol (envoltorio, dev.ps1, dotnet ef). El envoltorio no llega a escribir el
    /// <c>.exit</c>, así que <see cref="CodigoDeSalida"/> devuelve -1. Una migración EF a medio aplicar se revierte
    /// en SQL con su transacción.
    /// </summary>
    public static void Detener(EstadoDeEjecucion estado)
    {
        if (!PuedeDetener(estado) || !SigueVivo(estado))
        {
            return;
        }
        try
        {
            using var proceso = Process.GetProcessById(estado.Pid);
            proceso.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Terminó justo antes, o no se pudo: el sondeo lo va a ver igual.
        }
    }

    // El PID se compara también con la hora de inicio: Windows reutiliza los números de proceso.
    private static bool SigueVivo(EstadoDeEjecucion estado)
    {
        try
        {
            using var proceso = Process.GetProcessById(estado.Pid);
            return !proceso.HasExited && Math.Abs((proceso.StartTime - estado.Inicio).TotalMinutes) < 1;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
