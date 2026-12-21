using AlgoritmoDevTools.Core.Infrastructure;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

/// <summary>Detecta e instala con winget el PowerShell 7 que pide Planes de actualización.</summary>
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
    /// Corre <c>winget install Microsoft.PowerShell</c> sin preguntas de winget. Es el MSI de máquina: Windows pide
    /// permiso de administrador. Sin winget tira <see cref="System.ComponentModel.Win32Exception"/>.
    /// </summary>
    public static Task<ProcessRunner.ProcessResult> InstalarAsync(Action<string, bool>? alRecibirLinea, CancellationToken cancellationToken = default) =>
        ProcessRunner.RunStreamingAsync(
            "winget",
            ["install", "--id", "Microsoft.PowerShell", "--exact", "--source", "winget",
                "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"],
            null,
            alRecibirLinea,
            cancellationToken: cancellationToken);
}
