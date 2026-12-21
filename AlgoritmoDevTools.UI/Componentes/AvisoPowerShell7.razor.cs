using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;
using Microsoft.AspNetCore.Components;

namespace AlgoritmoDevTools.UI.Componentes;

/// <summary>Aviso de que falta PowerShell 7 con el botón que lo instala con winget.</summary>
/// <remarks>Referencia: docs/handoff-devtools-consolidacion-sql.md, «PowerShell 7».</remarks>
public partial class AvisoPowerShell7 : IDisposable
{
    private bool _instalando, _cerrado;

    /// <summary>El nombre de la pantalla, para el texto del aviso.</summary>
    [Parameter, EditorRequired]
    public string Herramienta { get; set; } = "";

    /// <summary>Se llama cuando PowerShell 7 quedó instalado: la pantalla carga lo que no pudo cargar.</summary>
    [Parameter]
    public EventCallback Instalado { get; set; }

    private async Task Instalar()
    {
        if (_instalando) return;
        _instalando = true;
        Barra.Informar("Instalando PowerShell 7 con winget. Windows va a pedir permiso de administrador.");
        var ultimaLinea = "";
        string mensaje, clase;
        var instalado = false;
        try
        {
            // Sin cancelación: cortar winget a mitad de la instalación es peor que dejarlo terminar.
            var resultado = await InstaladorDePowerShell7.InstalarAsync(
                (linea, _) => { if (!string.IsNullOrWhiteSpace(linea)) ultimaLinea = linea.Trim(); });
            // No alcanza con el código de winget: lo que importa es que DevTools lo encuentre.
            instalado = InstaladorDePowerShell7.Disponible();
            (mensaje, clase) = instalado
                ? ("PowerShell 7 instalado.", "estado-exito")
                : ($"winget terminó con código {resultado.ExitCode} y PowerShell 7 sigue sin aparecer. {ultimaLinea}", "estado-error");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            (mensaje, clase) = ("No se encontró winget. Instalá PowerShell 7 desde https://aka.ms/powershell y volvé a abrir la pantalla.", "estado-error");
        }
        finally
        {
            _instalando = false;
        }
        if (_cerrado) return;
        Barra.Informar(mensaje, clase);
        if (instalado)
        {
            await Instalado.InvokeAsync();
        }
    }

    public void Dispose() => _cerrado = true;
}
