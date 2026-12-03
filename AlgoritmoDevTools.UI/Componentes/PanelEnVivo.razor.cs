using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.UI.Servicios;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace AlgoritmoDevTools.UI.Componentes;

/// <summary>
/// El panel en vivo: muestra los cuadros que manda el browser de pruebas (CDP <c>Page.startScreencast</c>) y la franja
/// con el caso y el paso. Es sólo para mirar: no le pasa al browser ni el mouse ni el teclado.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public partial class PanelEnVivo : IAsyncDisposable
{
    // Más de 8 cuadros por segundo no se notan en el panel y cargan el visor de DevTools.
    private static readonly TimeSpan EntreCuadros = TimeSpan.FromMilliseconds(125);

    private readonly string _idImagen = $"panel-vivo-{Guid.NewGuid():N}";
    private ElementReference _pantalla;
    private DateTime _ultimoCuadro;
    private int _enviando;
    private bool _hayCuadro;
    private bool _desechado;
    private DotNetObjectReference<PanelEnVivo>? _referencia;

    [Inject] private ServicioDePruebas Servicio { get; set; } = default!;
    [Inject] private IVentanaDelPanel Ventana { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    /// <summary>Si está en la ventana separada y no al costado de la pantalla.</summary>
    [Parameter] public bool Separado { get; set; }

    private string Titulo
    {
        get
        {
            var caso = Servicio.Tanda?.Casos.FirstOrDefault(c => c.Estado == "corriendo" && c.Pestania == Servicio.PestaniaDelPanel)
                ?? Servicio.Tanda?.Casos.FirstOrDefault(c => c.Estado == "corriendo");
            return caso is null
                ? Servicio.DetalleDeActividad ?? "Browser de pruebas"
                : $"{caso.Nombre} · {caso.Paso}";
        }
    }

    protected override void OnInitialized()
    {
        Servicio.Cuadro += AlCuadro;
        Servicio.Cambio += AlCambio;
    }

    protected override async Task OnAfterRenderAsync(bool primera)
    {
        if (!primera)
        {
            return;
        }
        var ancho = await JS.InvokeAsync<int>("devtools.anchoDe", _pantalla);
        await Servicio.MostrarPanelAsync(true, ancho);
        _referencia = DotNetObjectReference.Create(this);
        await JS.InvokeVoidAsync("devtools.observarAncho", _pantalla, _referencia);
        await JS.InvokeVoidAsync("devtools.armarControlManual", _pantalla, _idImagen, _referencia);
        // Con la pantalla quieta el browser no manda cuadros: el panel que se abre (al separarlo o acoplarlo) arranca con
        // el último que llegó.
        if (!_hayCuadro && Servicio.UltimoCuadro is { } ultimo)
        {
            await JS.InvokeVoidAsync("devtools.mostrarCuadro", _idImagen, Convert.ToBase64String(ultimo));
            _hayCuadro = true;
            StateHasChanged();
        }
    }

    /// <summary>El panel cambió de tamaño: los cuadros se piden al ancho nuevo (en píxeles de la pantalla).</summary>
    [JSInvokable]
    public Task AnchoCambiado(int ancho) => _desechado ? Task.CompletedTask : Servicio.MostrarPanelAsync(true, ancho);

    private void AlternarControl()
    {
        if (Servicio.ConControl)
        {
            Servicio.SoltarControl();
        }
        else
        {
            Servicio.TomarControl();
        }
    }

    /// <summary>Mouse sobre la imagen con el control tomado; la posición viene de 0 a 1 sobre la imagen.</summary>
    [JSInvokable]
    public Task Raton(string tipo, double fx, double fy, string boton, int botones, int clics, int modificadores, double deltaX, double deltaY) =>
        Servicio.RatonManualAsync(tipo, fx, fy, boton, botones, clics, modificadores, deltaX, deltaY);

    /// <summary>Teclado con el foco en el panel y el control tomado.</summary>
    [JSInvokable]
    public Task Tecla(bool baja, string tecla, string codigo, int codigoWindows, string? texto, int modificadores) =>
        Servicio.TeclaManualAsync(baja, tecla, codigo, codigoWindows, texto, modificadores);

    private void AlCambio() => _ = InvokeAsync(StateHasChanged);

    private void AlCuadro(byte[] cuadro)
    {
        var ahora = DateTime.UtcNow;
        if (ahora - _ultimoCuadro < EntreCuadros || Interlocked.Exchange(ref _enviando, 1) == 1)
        {
            return;
        }
        _ultimoCuadro = ahora;
        _ = InvokeAsync(async () =>
        {
            try
            {
                await JS.InvokeVoidAsync("devtools.mostrarCuadro", _idImagen, Convert.ToBase64String(cuadro));
                if (!_hayCuadro)
                {
                    _hayCuadro = true;
                    StateHasChanged();
                }
            }
            catch (Exception)
            {
                // El visor se está cerrando.
            }
            finally
            {
                Interlocked.Exchange(ref _enviando, 0);
            }
        });
    }

    private Task ElegirPestania(int indice) => Servicio.ElegirPestaniaDelPanelAsync(indice);

    private void Detener() => Servicio.Detener();

    private void AlternarSeparado()
    {
        if (Separado)
        {
            Ventana.Acoplar();
        }
        else
        {
            Ventana.Separar();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _desechado = true;
        _referencia?.Dispose();
        // Oculto, nadie ve la imagen para seguir usándola: la tanda no puede quedar en pausa sin que se note.
        if (Ventana.Estado == EstadoDelPanel.Oculto && Servicio.ConControl)
        {
            Servicio.SoltarControl();
        }
        Servicio.Cuadro -= AlCuadro;
        Servicio.Cambio -= AlCambio;
        // Si el panel sigue en la otra ventana, ella vuelve a pedir los cuadros al dibujarse.
        if (Ventana.Estado != EstadoDelPanel.Separado || Separado)
        {
            await Servicio.MostrarPanelAsync(false, 0);
        }
    }
}
