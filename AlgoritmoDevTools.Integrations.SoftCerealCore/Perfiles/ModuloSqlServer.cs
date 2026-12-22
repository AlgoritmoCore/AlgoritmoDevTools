using AlgoritmoDevTools.Core.Infrastructure;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

/// <summary>
/// Detecta e instala el módulo SqlServer que cargan los scripts de base de AlgoritmoCore (<c>AlgFunctions.psm1</c>), en
/// el PowerShell con el que DevTools corre <c>dev.ps1</c>.
/// </summary>
/// <remarks>Referencia: docs/handoff-devtools-consolidacion-sql.md, «Módulo SqlServer».</remarks>
public static class ModuloSqlServer
{
    // Windows PowerShell 5.1 necesita TLS 1.2 y el proveedor NuGet para hablar con la galería; -Force acepta la galería
    // como origen sin preguntar y -NonInteractive hace que cualquier otra pregunta falle en vez de colgarse.
    private const string Instalacion = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        if ($PSVersionTable.PSVersion.Major -lt 6 -and -not (Get-PackageProvider -Name NuGet -ListAvailable -ErrorAction SilentlyContinue | Where-Object { $_.Version -ge [version]'2.8.5.201' })) {
            Install-PackageProvider -Name NuGet -MinimumVersion 2.8.5.201 -Scope CurrentUser -Force | Out-Null
        }
        Install-Module -Name SqlServer -Scope CurrentUser -AllowClobber -Force
        """;

    // Una vez que está, no deja de estar mientras DevTools corre: no se vuelve a lanzar PowerShell para preguntarlo.
    private static readonly HashSet<string> Confirmados = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>El nombre del PowerShell que DevTools usa, para el aviso: PowerShell 7 o Windows PowerShell.</summary>
    public static string NombreDelPowerShell(bool requierePowerShell7) =>
        string.Equals(Path.GetFileName(LanzadorDevPs1.Ejecutable(requierePowerShell7)), "powershell.exe", StringComparison.OrdinalIgnoreCase)
            ? "Windows PowerShell"
            : "PowerShell 7";

    /// <summary>
    /// Si el PowerShell que usa DevTools puede cargar el módulo SqlServer. Lo carga y no sólo lo busca: una versión vieja
    /// instalada para 5.1 figura en la lista de PowerShell 7 pero puede no cargar.
    /// </summary>
    public static async Task<bool> DisponibleAsync(bool requierePowerShell7, CancellationToken cancellationToken = default)
    {
        var powershell = LanzadorDevPs1.Ejecutable(requierePowerShell7);
        lock (Confirmados)
        {
            if (Confirmados.Contains(powershell)) return true;
        }
        var resultado = await ProcessRunner.RunStreamingAsync(
            powershell,
            ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "try { Import-Module SqlServer -ErrorAction Stop; exit 0 } catch { exit 1 }"],
            null,
            null,
            cancellationToken: cancellationToken);
        if (resultado.ExitCode != 0) return false;
        lock (Confirmados)
        {
            Confirmados.Add(powershell);
        }
        return true;
    }

    /// <summary>
    /// <c>Install-Module SqlServer -Scope CurrentUser</c> en el PowerShell que usa DevTools: no pide permisos de
    /// administrador. Cada PowerShell tiene su carpeta de módulos: el instalado para 5.1 no le sirve a PowerShell 7.
    /// </summary>
    public static Task<ProcessRunner.ProcessResult> InstalarAsync(bool requierePowerShell7, Action<string, bool>? alRecibirLinea) =>
        ProcessRunner.RunStreamingAsync(
            LanzadorDevPs1.Ejecutable(requierePowerShell7),
            ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", Instalacion],
            null,
            alRecibirLinea);
}
