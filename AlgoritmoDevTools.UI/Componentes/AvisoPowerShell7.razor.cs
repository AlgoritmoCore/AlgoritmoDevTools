using System.Text.Json;

using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;
using Microsoft.AspNetCore.Components;

namespace AlgoritmoDevTools.UI.Componentes;

/// <summary>
/// Aviso de que falta PowerShell 7, Windows Terminal o dejarlo como predeterminado, con el botón que resuelve lo que falte.
/// </summary>
/// <remarks>Referencia: docs/handoff-devtools-consolidacion-sql.md, «PowerShell 7» y «Windows Terminal».</remarks>
public partial class AvisoPowerShell7 : IDisposable
{
    [Flags]
    private enum Falta
    {
        Nada = 0,
        PowerShell7 = 1,
        Terminal = 2,
        PorDefecto = 4
    }

    private Falta _falta;
    private bool _trabajando, _cerrado;

    /// <summary>El nombre de la pantalla, para el texto del aviso.</summary>
    [Parameter, EditorRequired]
    public string Herramienta { get; set; } = "";

    /// <summary>Se llama cuando PowerShell 7 quedó instalado: la pantalla carga lo que no pudo cargar.</summary>
    [Parameter]
    public EventCallback Instalado { get; set; }

    private string Texto => (_falta & (Falta.PowerShell7 | Falta.Terminal)) switch
    {
        Falta.PowerShell7 | Falta.Terminal => $"{Herramienta} usa PowerShell 7 y Windows Terminal, y no están instalados.",
        Falta.PowerShell7 => $"{Herramienta} usa PowerShell 7, y no está instalado.",
        Falta.Terminal => $"{Herramienta} usa Windows Terminal, y no está instalado.",
        _ => "PowerShell 7 no es el predeterminado de Windows Terminal."
    };

    private string Accion => (_falta & (Falta.PowerShell7 | Falta.Terminal)) switch
    {
        Falta.PowerShell7 | Falta.Terminal => "Instalar PowerShell 7 y Windows Terminal",
        Falta.PowerShell7 => "Instalar PowerShell 7",
        Falta.Terminal => "Instalar Windows Terminal",
        _ => "Usar PowerShell 7 por defecto"
    };

    private string Detalle => _falta == Falta.PorDefecto
        ? "Cambia el perfil predeterminado de Windows Terminal y guarda una copia de la configuración anterior."
        : "Instala con winget y deja PowerShell 7 como predeterminado de Windows Terminal. No hace falta reiniciar DevTools.";

    protected override void OnInitialized() => _falta = Revisar();

    private static Falta Revisar()
    {
        var falta = InstaladorDePowerShell7.Disponible() ? Falta.Nada : Falta.PowerShell7;
        if (!TerminalDeWindows.Instalada()) return falta | Falta.Terminal;
        return TerminalDeWindows.PowerShell7PorDefecto() ? falta : falta | Falta.PorDefecto;
    }

    private async Task Resolver()
    {
        if (_trabajando) return;
        _trabajando = true;
        var faltabaPowerShell7 = _falta.HasFlag(Falta.PowerShell7);
        string? error = null;
        try
        {
            // Sin cancelación: cortar winget a mitad de la instalación es peor que dejarlo terminar.
            if (faltabaPowerShell7)
            {
                error = await Instalar("PowerShell 7", InstaladorDePowerShell7.InstalarAsync, InstaladorDePowerShell7.Disponible);
            }
            if (error is null && _falta.HasFlag(Falta.Terminal))
            {
                error = await Instalar("Windows Terminal", TerminalDeWindows.InstalarAsync, TerminalDeWindows.Instalada);
            }
            if (error is null)
            {
                TerminalDeWindows.DejarPowerShell7PorDefecto();
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            error = "No se encontró winget. Instalá «Instalador de aplicación» desde Microsoft Store y volvé a intentar.";
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            error = $"No se pudo dejar PowerShell 7 como predeterminado de Windows Terminal. {ex.Message}";
        }
        finally
        {
            _trabajando = false;
            _falta = Revisar();
        }
        if (_cerrado) return;
        Barra.Informar(error ?? "PowerShell 7 quedó como predeterminado de Windows Terminal.", error is null ? "estado-exito" : "estado-error");
        if (faltabaPowerShell7 && !_falta.HasFlag(Falta.PowerShell7))
        {
            await Instalado.InvokeAsync();
        }
    }

    /// <summary>Instala y devuelve el error, o null si quedó: decide si DevTools lo encuentra, no el código de winget.</summary>
    private async Task<string?> Instalar(string nombre, Func<Action<string, bool>?, Task<ProcessRunner.ProcessResult>> instalar, Func<bool> quedo)
    {
        if (!_cerrado) Barra.Informar($"Instalando {nombre} con winget. Puede tardar un par de minutos.");
        var ultimaLinea = "";
        var resultado = await instalar((linea, _) => { if (!string.IsNullOrWhiteSpace(linea)) ultimaLinea = linea.Trim(); });
        return quedo() ? null : $"winget terminó con código {resultado.ExitCode} y {nombre} sigue sin aparecer. {ultimaLinea}";
    }

    public void Dispose() => _cerrado = true;
}
