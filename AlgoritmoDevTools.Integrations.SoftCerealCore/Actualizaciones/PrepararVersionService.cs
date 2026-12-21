using System.Text.Json;
using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Actualizaciones;

public sealed record SolicitudPreparacion(string UiRoot, string Tipo, string Linea, string Anio,
    string Componentes, string LineaBase, string Incidencia, string Aviso);

public sealed record ResultadoPreparacion
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public string? Message { get; init; }
    public string? CoreBranch { get; init; }
    public string? FrontendBranch { get; init; }
    public string? CoreCommit { get; init; }
    public string? FrontendCommit { get; init; }
    public string? UiRoot { get; init; }
    public string[] Services { get; init; } = [];
    public string? Line { get; init; }
    public string? Baseline { get; init; }
    public string? SuggestedBaseline { get; init; }
    public bool NeedsBaseline { get; init; }
    public string? PreparedVersion { get; init; }
    public string? SuiteVersion { get; init; }
    public string? BackendVersion { get; init; }
    public string? FrontendVersion { get; init; }
    public string? BackendServicesVersion { get; init; }
    public bool? BuildBackend { get; init; }
    public bool BuildFrontend { get; init; }
    public string? Components { get; init; }
    public string? Token { get; init; }
    public bool PlanUpdated { get; init; }
}

public sealed record VistaPreviaVersion(SolicitudPreparacion Solicitud, ResultadoPreparacion Resultado)
{
    public bool PermiteAplicar(SolicitudPreparacion actual) => Solicitud == actual && Resultado.Ok
        && !string.IsNullOrWhiteSpace(Resultado.Token) && !string.IsNullOrWhiteSpace(Resultado.SuiteVersion);
}

/// <summary>Core decide las versiones y revalida el token antes de modificar ambos repositorios.</summary>
public sealed class PrepararVersionService(string core)
{
    private static readonly SemaphoreSlim EnCurso = new(1, 1);

    public Task<ResultadoPreparacion> EstadoAsync(string uiRoot) => Ejecutar("status", uiRoot);

    public async Task<VistaPreviaVersion> PrevisualizarAsync(SolicitudPreparacion solicitud) =>
        new(solicitud, await Ejecutar("preview", solicitud.UiRoot, solicitud));

    public Task<ResultadoPreparacion> AplicarAsync(SolicitudPreparacion solicitud, VistaPreviaVersion previa)
    {
        if (!previa.PermiteAplicar(solicitud))
            throw new InvalidOperationException("Volvé a calcular la vista previa antes de confirmar.");
        return Ejecutar("apply", solicitud.UiRoot, solicitud, token: previa.Resultado.Token);
    }

    public Task<ResultadoPreparacion> VerificarAsync(string uiRoot, string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        return Ejecutar("check", uiRoot, version: version);
    }

    private async Task<ResultadoPreparacion> Ejecutar(string accion, string uiRoot,
        SolicitudPreparacion? solicitud = null, string? token = null, string? version = null)
    {
        var script = Path.Combine(core, "Dev", "Prepare-Release.ps1");
        if (!File.Exists(script))
            throw new InvalidOperationException($"El checkout de Core no incluye {script}. Revisá la rama y la carpeta de repositorios.");
        var archivo = Path.Combine(Path.GetTempPath(), $"devtools-release-{Guid.NewGuid():N}.json");
        var args = new List<string> { "-NoProfile", "-NonInteractive", "-File", script, "-Action", accion, "-Result", archivo };
        void Agregar(string nombre, string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor)) return;
            // pwsh -File interpreta otro parámetro si un valor empieza con guion.
            if (valor.TrimStart().StartsWith('-'))
                throw new ArgumentException($"El valor de {nombre} no puede comenzar con un guion.");
            args.Add(nombre);
            args.Add(valor);
        }

        Agregar("-UiRoot", uiRoot);
        Agregar("-Version", version);
        Agregar("-Token", token);
        if (solicitud is not null)
        {
            Agregar("-Type", solicitud.Tipo);
            if (solicitud.Tipo == "patch")
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(solicitud.Componentes);
                Agregar("-Line", solicitud.Linea);
                Agregar("-Components", solicitud.Componentes);
            }
            else Agregar("-Year", solicitud.Anio);
            Agregar("-Baseline", solicitud.LineaBase);
            Agregar("-Issue", solicitud.Incidencia);
            Agregar("-Advisory", solicitud.Aviso);
        }

        // Navegar a otra herramienta no debe interrumpir un commit ni iniciar una segunda preparación.
        if (!await EnCurso.WaitAsync(0))
            throw new InvalidOperationException("Ya hay una operación de versión en curso. Actualizá cuando termine.");
        try
        {
            // El mismo PowerShell 7 que Planes de actualización: SOFTCEREALCORE_PWSH, el PATH o la instalación estándar.
            var pwsh = LanzadorDevPs1.Ejecutable(requierePowerShell7: true);
            var proceso = await Task.Run(() => ProcessRunner.RunProcess(pwsh, args, core));
            var resultado = File.Exists(archivo)
                ? JsonSerializer.Deserialize<ResultadoPreparacion>(await File.ReadAllTextAsync(archivo), JsonSerializerOptions.Web)
                : null;
            if (proceso.ExitCode != 0 || resultado is not { Ok: true })
                throw new InvalidOperationException(resultado?.Error ?? resultado?.Message ??
                    (!string.IsNullOrWhiteSpace(proceso.StdErr) ? proceso.StdErr.Trim() :
                     !string.IsNullOrWhiteSpace(proceso.StdOut) ? proceso.StdOut.Trim() : "Core no devolvió un resultado válido."));
            return resultado;
        }
        finally
        {
            EnCurso.Release();
            try { File.Delete(archivo); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
