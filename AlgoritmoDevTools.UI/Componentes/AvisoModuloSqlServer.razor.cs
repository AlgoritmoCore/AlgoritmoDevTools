using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;
using Microsoft.AspNetCore.Components;

namespace AlgoritmoDevTools.UI.Componentes;

/// <summary>Aviso de que falta el módulo SqlServer, con el botón que lo instala; sin nada que mostrar si está.</summary>
/// <remarks>Referencia: docs/handoff-devtools-consolidacion-sql.md, «Módulo SqlServer».</remarks>
public partial class AvisoModuloSqlServer : IDisposable
{
    private readonly CancellationTokenSource _vida = new();
    private bool _falta, _instalando, _cerrado;
    private string _powershell = "";

    /// <summary>El nombre de la pantalla, para el texto del aviso.</summary>
    [Parameter, EditorRequired]
    public string Herramienta { get; set; } = "";

    /// <summary>Si la pantalla corre dev.ps1 con PowerShell 7 (Planes de actualización) y no con el de siempre.</summary>
    [Parameter]
    public bool RequierePowerShell7 { get; set; }

    protected override async Task OnInitializedAsync()
    {
        try
        {
            _powershell = ModuloSqlServer.NombreDelPowerShell(RequierePowerShell7);
            _falta = !await ModuloSqlServer.DisponibleAsync(RequierePowerShell7, _vida.Token);
        }
        // Sin PowerShell 7 lo avisa AvisoPowerShell7; si no se pudo preguntar, no se inventa un aviso.
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            _falta = false;
        }
    }

    private async Task Instalar()
    {
        if (_instalando) return;
        _instalando = true;
        Barra.Informar($"Instalando el módulo SqlServer en {_powershell}. Puede tardar un par de minutos.");
        var ultimaLinea = "";
        string mensaje, clase;
        try
        {
            // Sin cancelación: cortar Install-Module a mitad de camino puede dejar el módulo a medias.
            var resultado = await ModuloSqlServer.InstalarAsync(RequierePowerShell7,
                (linea, _) => { if (!string.IsNullOrWhiteSpace(linea)) ultimaLinea = linea.Trim(); });
            // No alcanza con el código de salida: lo que importa es que el PowerShell de DevTools lo encuentre.
            _falta = !await ModuloSqlServer.DisponibleAsync(RequierePowerShell7);
            (mensaje, clase) = _falta
                ? ($"Install-Module terminó con código {resultado.ExitCode} y el módulo SqlServer sigue sin aparecer. {ultimaLinea}", "estado-error")
                : ("Módulo SqlServer instalado.", "estado-exito");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            (mensaje, clase) = ($"No se pudo instalar el módulo SqlServer. {ex.Message}", "estado-error");
        }
        finally
        {
            _instalando = false;
        }
        if (!_cerrado) Barra.Informar(mensaje, clase);
    }

    public void Dispose()
    {
        _cerrado = true;
        _vida.Cancel();
        _vida.Dispose();
    }
}
