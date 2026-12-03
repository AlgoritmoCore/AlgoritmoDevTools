using AlgoritmoDevTools.Tools.PruebasUI.Grabador;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;
using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.UI.Servicios;
using Microsoft.AspNetCore.Components;

namespace AlgoritmoDevTools.UI.Componentes;

/// <summary>La sección Grabar de Pruebas de pantalla: grabar, y revisar lo grabado antes de guardarlo en el repo.</summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public partial class PruebasUIGrabar : IDisposable
{
    [Inject] private ServicioDePruebas Servicio { get; set; } = default!;
    [Inject] private BarraDeEstado Barra { get; set; } = default!;

    private string _nombre = "";
    private List<GrabacionPendiente> _pendientes = [];
    private Grabacion? _grabacion;
    private List<PasoRevisado> _pasos = [];
    private ModoDeGuardado _modo = ModoDeGuardado.CaminoYCaso;
    private string _nombreDelCamino = "";
    private string _carpetaDelCamino = "_grabaciones";
    private string _caminoExistente = "";
    private string _nombreDelCaso = "";
    private string _carpetaDelCaso = @"_items\_grabaciones";
    private List<string> _caminos = [];
    private bool _confirmandoDescarte;
    private GeneradorDeGrabacion.Resultado? _resultado;

    protected override void OnInitialized()
    {
        Servicio.Cambio += AlCambio;
        Cargar();
    }

    private void AlCambio() => _ = InvokeAsync(() =>
    {
        if (Servicio.Actividad != Actividad.Grabando)
        {
            Cargar();
        }
        StateHasChanged();
    });

    private void Cargar()
    {
        _pendientes = Servicio.Repositorio.GrabacionesPendientes();
        _caminos = Servicio.Catalogo().Caminos.Keys.Order().ToList();
    }

    private void Grabar()
    {
        var nombre = _nombre.Trim();
        _ = Task.Run(async () =>
        {
            try
            {
                await Servicio.GrabarAsync(nombre);
            }
            catch (Exception ex)
            {
                await InvokeAsync(() => Barra.Informar(ex.Message, "estado-error"));
            }
        });
    }

    private void Revisar(GrabacionPendiente pendiente)
    {
        _grabacion = Grabacion.Leer(pendiente.Contenido);
        _pasos = _grabacion.Revisar();
        _nombreDelCamino = string.Concat(_grabacion.Nombre.Split(['-', '_', ' '], StringSplitOptions.RemoveEmptyEntries).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
        _nombreDelCaso = _grabacion.Nombre;
        _resultado = null;
        _confirmandoDescarte = false;
    }

    private static string Selector(PasoRevisado paso) =>
        paso.Paso[paso.Accion] is { } selector && selector is System.Text.Json.Nodes.JsonObject ? Actuador.Describir(selector) : paso.Paso.Texto(paso.Accion) ?? "";

    private void Guardar()
    {
        if (_grabacion is null)
        {
            return;
        }
        try
        {
            var camino = _modo == ModoDeGuardado.SoloCaso ? _caminoExistente : _nombreDelCamino.Trim();
            if (string.IsNullOrWhiteSpace(camino))
            {
                Barra.Informar("Falta el camino.", "estado-advertencia");
                return;
            }
            _resultado = GeneradorDeGrabacion.Guardar(
                Servicio.CarpetaDelRepo, _pasos, _modo, camino, _carpetaDelCamino.Trim(), _nombreDelCaso.Trim(), _carpetaDelCaso.Trim(), Servicio.Catalogo(), DateTime.Now);
            Servicio.Repositorio.BorrarGrabacion(_grabacion.Nombre);
            Barra.Informar($"Guardado: {string.Join(", ", _resultado.Archivos.Select(Path.GetFileName))}.", _resultado.Avisos.Count == 0 ? "estado-exito" : "estado-advertencia");
            _grabacion = null;
            Cargar();
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se guardó: {ex.Message}", "estado-error");
        }
    }

    private void Descartar()
    {
        if (_grabacion is not null)
        {
            Servicio.Repositorio.BorrarGrabacion(_grabacion.Nombre);
        }
        _grabacion = null;
        _confirmandoDescarte = false;
        Cargar();
    }

    public void Dispose() => Servicio.Cambio -= AlCambio;
}
