using AlgoritmoDevTools.Tools.PruebasUI.Services.Mcp;

namespace AlgoritmoDevTools.UI.Paginas;

/// <summary>Sección "Claude Code" de Configuraciones: si el servidor MCP de DevTools está registrado, y registrarlo o desinstalarlo.</summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
public partial class Configuraciones
{
    // Null mientras no se preguntó: claude mcp get tarda unos segundos, así que se pregunta al entrar a la sección y no al abrir Configuraciones.
    private EstadoDelRegistro? _mcp;
    private bool _revisandoMcp;
    private bool _registrandoMcp;
    private bool _desinstalandoMcp;

    private bool OcupadoConElMcp => _revisandoMcp || _registrandoMcp || _desinstalandoMcp;

    /// <summary>Si las tandas del MCP que graban preguntan antes. Destildado por defecto: el MCP corre desatendido.</summary>
    private static bool McpPregunta => AlgoritmoDevTools.Core.Infrastructure.ConfiguracionDevTools.Compartida.McpPreguntarAntesDeGrabar == true;

    private static void CambiarMcpPregunta(Microsoft.AspNetCore.Components.ChangeEventArgs e)
    {
        var configuracion = AlgoritmoDevTools.Core.Infrastructure.ConfiguracionDevTools.Compartida;
        configuracion.McpPreguntarAntesDeGrabar = e.Value is true ? true : null;
        configuracion.Guardar();
    }

    private void Elegir(Seccion seccion)
    {
        _seccion = seccion;
        if (seccion is Seccion.ClaudeCode && _mcp is null)
        {
            _ = RevisarMcp();
        }
    }

    private async Task RevisarMcp()
    {
        _revisandoMcp = true;
        await InvokeAsync(StateHasChanged);
        try
        {
            _mcp = await RegistroEnClaudeCode.EstadoAsync();
        }
        catch (Exception ex)
        {
            _mcp = new EstadoDelRegistro(null, false, $"No se pudo preguntar a Claude Code: {ex.Message}");
        }
        finally
        {
            _revisandoMcp = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task RegistrarEnClaudeCode()
    {
        _registrandoMcp = true;
        try
        {
            _mcp = await RegistroEnClaudeCode.RegistrarAsync();
            Barra.Informar(_mcp.Registrado == true ? "Servidor MCP registrado en Claude Code. Abrí una sesión nueva de Claude Code para verlo en /mcp." : _mcp.Detalle,
                _mcp.Registrado == true ? "estado-exito" : "estado-error");
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudo registrar en Claude Code: {ex.Message}", "estado-error");
        }
        finally
        {
            _registrandoMcp = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task DesinstalarDeClaudeCode()
    {
        if (!await Dialogos.Confirmar("Desinstalar el servidor MCP",
                "Se saca «devtools» de Claude Code (claude mcp remove devtools --scope user). Las sesiones nuevas de Claude Code ya no van a tener las herramientas de DevTools; las abiertas las siguen teniendo hasta cerrarlas. Pruebas de pantalla sigue andando igual. ¿Desinstalarlo?"))
        {
            return;
        }
        _desinstalandoMcp = true;
        try
        {
            _mcp = await RegistroEnClaudeCode.DesinstalarAsync();
            Barra.Informar(_mcp.HayRegistro ? _mcp.Detalle : "Servidor MCP desinstalado de Claude Code.", _mcp.HayRegistro ? "estado-error" : "estado-exito");
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudo desinstalar de Claude Code: {ex.Message}", "estado-error");
        }
        finally
        {
            _desinstalandoMcp = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private static string ClaseDelMcp(bool? registrado) => registrado switch
    {
        true => "estado-exito",
        false => "estado-advertencia",
        null => "estado-error"
    };
}
