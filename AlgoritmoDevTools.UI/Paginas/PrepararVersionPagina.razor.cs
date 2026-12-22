using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Actualizaciones;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;
using Microsoft.AspNetCore.Components;

namespace AlgoritmoDevTools.UI.Paginas;

public partial class PrepararVersionPagina
{
    [CascadingParameter(Name = "AbrirHerramienta")]
    public EventCallback<HerramientaUI> AbrirHerramienta { get; set; }

    private readonly string _core = RutasDeTrabajo.AlgoritmoCore;
    private readonly HashSet<string> _seleccion = new(StringComparer.OrdinalIgnoreCase);
    private string _uiRoot = Path.Combine(RutasDeTrabajo.CarpetaDeRepositorios, "Algoritmo.SoftCerealCore.UI");
    private string _tipo = "patch", _linea = "", _anio = DateTime.Today.Year.ToString(), _componentes = "full";
    private string _base = "", _incidencia = "", _aviso = "";
    private const string LeyendoRepositorios = "Leyendo los repositorios…";

    private string? _tarea, _error, _mensaje;
    private bool _baseConfirmada, _cerrada;
    private ResultadoPreparacion? _estado;
    private VistaPreviaVersion? _previa;

    // Sin PowerShell 7 Prepare-Release.ps1 no corre: queda bloqueada hasta instalarlo desde AvisoPowerShell7.
    // Referencia: docs/handoff-devtools-consolidacion-sql.md, «PowerShell 7».
    private bool _hayPowerShell7 = true;
    private bool Ocupada => _tarea is not null || !_hayPowerShell7;
    private bool Parche => _tipo == "patch";
    private bool Selectivo => Parche && _componentes == "selectivo";
    private bool FaltaBase => _estado?.NeedsBaseline == true;
    private bool PuedeCalcular => !Ocupada && (!Selectivo || _seleccion.Count > 0)
        && (!FaltaBase || (_baseConfirmada && !string.IsNullOrWhiteSpace(_base)));
    private SolicitudPreparacion Solicitud => new(_uiRoot.Trim(), _tipo, Parche ? _linea.Trim() : "",
        Parche ? "" : _anio.Trim(), Selectivo ? string.Join(",", _seleccion.Order()) : Parche ? _componentes : "",
        FaltaBase && _baseConfirmada ? _base.Trim() : "", _incidencia.Trim(), _aviso.Trim());

    protected override Task OnInitializedAsync()
    {
        _hayPowerShell7 = InstaladorDePowerShell7.Disponible();
        return _hayPowerShell7 ? Cargar() : Task.CompletedTask;
    }

    /// <summary>PowerShell 7 quedó instalado desde el aviso: lee los repositorios, que no pudo leer al abrir.</summary>
    private Task AlInstalarPowerShell7()
    {
        _hayPowerShell7 = true;
        return Cargar();
    }

    private Task Cargar() => Ejecutar(LeyendoRepositorios, async servicio =>
    {
        _estado = null;
        _baseConfirmada = false;
        _seleccion.Clear();
        var estado = await servicio.EstadoAsync(_uiRoot.Trim());
        _uiRoot = estado.UiRoot ?? _uiRoot.Trim();
        _linea = estado.Line ?? "";
        _base = estado.SuggestedBaseline ?? estado.Baseline ?? "";
        _estado = estado;
    });

    private async Task ElegirCarpeta()
    {
        if (Ocupada) return;
        if (await Dialogos.ElegirCarpeta("Repositorio de la interfaz", _uiRoot) is not { } carpeta) return;
        _uiRoot = carpeta;
        await Cargar();
    }

    private void Seleccionar(string nombre, bool activo)
    {
        if (activo) _seleccion.Add(nombre);
        else _seleccion.Remove(nombre);
    }

    private Task Calcular() => !PuedeCalcular ? Task.CompletedTask :
        Ejecutar("Calculando la versión…", async servicio => _previa = await servicio.PrevisualizarAsync(Solicitud));

    private Task Preparar()
    {
        if (_previa is not { } previa || !previa.PermiteAplicar(Solicitud)) return Task.CompletedTask;
        var solicitud = Solicitud;
        return Ejecutar("Preparando los commits locales…", async servicio =>
        {
            var resultado = await servicio.AplicarAsync(solicitud, previa);
            _estado = resultado with { PreparedVersion = resultado.PreparedVersion ?? resultado.SuiteVersion };
            _mensaje = resultado.PlanUpdated ? "Versión preparada. Se actualizó el destino del plan." : "Versión preparada en Git local.";
        });
    }

    private Task Verificar() => _estado?.PreparedVersion is not { Length: > 0 } version ? Task.CompletedTask :
        Ejecutar("Verificando los commits y la entrega SQL…", async servicio =>
        {
            var resultado = await servicio.VerificarAsync(_uiRoot.Trim(), version);
            _mensaje = resultado.Message ?? $"La entrega local de {version} pasó la verificación.";
        });

    private async Task Ejecutar(string tarea, Func<PrepararVersionService, Task> accion)
    {
        if (Ocupada) return;
        _tarea = tarea;
        _previa = null;
        _error = _mensaje = null;
        Barra.Informar(tarea);
        try
        {
            await accion(new PrepararVersionService(_core));
        }
        catch (Exception ex)
        {
            _error = ex.Message;
        }
        finally
        {
            _tarea = null;
            var texto = _error ?? _mensaje;
            var clase = _error is null ? "estado-exito" : "estado-error";
            if (_cerrada)
            {
                if (texto is not null) Avisos.Mostrar($"Preparar versión · {texto}", clase);
            }
            else if (texto is not null) Barra.Informar(texto, clase);
            else Barra.Limpiar();
        }
    }

    public void Dispose()
    {
        _cerrada = true;
        Barra.Limpiar();
    }

    private Task AbrirPlanes() => AbrirHerramienta.InvokeAsync(
        CatalogoDeHerramientas.Todas.Single(h => h.Id == "PlanesDeActualizacion"));

    private static string Corto(string? id) => id is { Length: > 12 } ? id[..12] : id ?? "—";
}
