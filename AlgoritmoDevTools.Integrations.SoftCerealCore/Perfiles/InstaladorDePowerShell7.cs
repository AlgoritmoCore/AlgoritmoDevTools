using AlgoritmoDevTools.Core.Infrastructure;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

/// <summary>Detecta e instala con winget el PowerShell 7 con el que DevTools corre los scripts de AlgoritmoCore.</summary>
/// <remarks>Referencia: docs/handoff-devtools-consolidacion-sql.md, «PowerShell 7».</remarks>
public static class InstaladorDePowerShell7
{
    /// <summary>Si hay un PowerShell 7 que <see cref="LanzadorDevPs1"/> pueda usar.</summary>
    public static bool Disponible()
    {
        try
        {
            LanzadorDevPs1.Ejecutable(requierePowerShell7: true);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Corre <c>winget install Microsoft.PowerShell</c> sin preguntas de winget. Sin winget tira
    /// <see cref="System.ComponentModel.Win32Exception"/>.
    /// </summary>
    public static Task<ProcessRunner.ProcessResult> InstalarAsync(Action<string, bool>? alRecibirLinea) =>
        InstalarConWingetAsync("Microsoft.PowerShell", alRecibirLinea);

    internal static Task<ProcessRunner.ProcessResult> InstalarConWingetAsync(string paquete, Action<string, bool>? alRecibirLinea) =>
        ProcessRunner.RunStreamingAsync(
            "winget",
            ["install", "--id", paquete, "--exact", "--source", "winget",
                "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"],
            null,
            alRecibirLinea);
}
