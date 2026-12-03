using AlgoritmoDevTools.Core.Theming;
using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.UI;
using AlgoritmoDevTools.UI.Servicios;
using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoritmoDevTools.Shell;

/// <summary>
/// El panel en vivo de Pruebas de pantalla separado en una ventana propia, en el mismo proceso: comparte el servicio de
/// pruebas con la ventana principal, así que los cuadros salen del mismo lugar. Separar o acoplar no toca la corrida,
/// porque el browser de pruebas no tiene ventana. Arranca oculto y se muestra cuando se corre (tanda o login automático);
/// detener la tanda lo vuelve a ocultar, cerrando también la ventana separada.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
internal sealed class VentanaDelPanel : IVentanaDelPanel
{
    private const string PreferenciaPosicion = "VentanaSeparadaPosicion";

    private readonly Form principal;
    private readonly ServicioDePruebas servicio;
    private readonly RepositorioDePruebas repositorio;
    private Form? _ventana;

    public VentanaDelPanel(Form principal, ServicioDePruebas servicio, RepositorioDePruebas repositorio)
    {
        this.principal = principal;
        this.servicio = servicio;
        this.repositorio = repositorio;
        servicio.PanelPedido += AlPedirElPanel;
        servicio.Detenido += Ocultar;
    }

    // No se recuerda entre sesiones: hasta que se corre no hay nada que mirar.
    public EstadoDelPanel Estado { get; private set; } = EstadoDelPanel.Oculto;

    public event Action? Cambio;

    // Si ya se ve (al costado o en su ventana) queda donde está.
    private void AlPedirElPanel() => principal.BeginInvoke(() =>
    {
        if (Estado == EstadoDelPanel.Oculto)
        {
            Cambiar(EstadoDelPanel.Incrustado);
        }
    });

    public void Separar() => principal.BeginInvoke(() =>
    {
        if (_ventana is null)
        {
            _ventana = Crear();
            _ventana.Show();
        }
        _ventana.Activate();
        Cambiar(EstadoDelPanel.Separado);
    });

    public void Acoplar() => principal.BeginInvoke(() =>
    {
        Cerrar();
        Cambiar(EstadoDelPanel.Incrustado);
    });

    public void Ocultar() => principal.BeginInvoke(() =>
    {
        Cerrar();
        Cambiar(EstadoDelPanel.Oculto);
        _ = servicio.MostrarPanelAsync(false, 0);
    });

    private void Cambiar(EstadoDelPanel estado)
    {
        Estado = estado;
        Cambio?.Invoke();
    }

    private void Cerrar()
    {
        if (_ventana is null)
        {
            return;
        }
        var ventana = _ventana;
        _ventana = null;
        ventana.FormClosed -= AlCerrarse;
        ventana.Close();
    }

    private void AlCerrarse(object? sender, FormClosedEventArgs e)
    {
        _ventana = null;
        Cambiar(EstadoDelPanel.Incrustado);
    }

    private Form Crear()
    {
        var temas = ServicioDeTemas.Instancia;
        var ventana = new Form
        {
            Text = "Pruebas de pantalla · en vivo",
            Icon = principal.Icon,
            StartPosition = FormStartPosition.Manual,
            Size = new Size(1000, 680),
            MinimumSize = new Size(420, 320),
            BackColor = temas.Actual.FondoPrincipal,
        };
        if (repositorio.Preferencia(PreferenciaPosicion)?.Split(',').Select(int.Parse).ToArray() is [var x, var y, var ancho, var alto]
            && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(x, y, ancho, alto))))
        {
            ventana.Bounds = new Rectangle(x, y, ancho, alto);
        }
        else
        {
            ventana.Location = new Point(principal.Right - 1000, principal.Top + 40);
        }

        var servicios = new ServiceCollection();
        servicios.AddWindowsFormsBlazorWebView();
        servicios.AddSingleton(servicio);
        servicios.AddSingleton<IVentanaDelPanel>(this);
#if DEBUG
        servicios.AddBlazorWebViewDeveloperTools();
#endif
        var visor = new VisorEmbebido
        {
            Dock = DockStyle.Fill,
            HostPage = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"),
            Services = servicios.BuildServiceProvider(),
        };
        visor.RootComponents.Add<RaizDelPanel>("#app");
        ventana.Controls.Add(visor);
        ventana.FormClosing += (_, _) =>
            repositorio.GuardarPreferencia(PreferenciaPosicion, $"{ventana.Bounds.X},{ventana.Bounds.Y},{ventana.Bounds.Width},{ventana.Bounds.Height}");
        ventana.FormClosed += AlCerrarse;
        return ventana;
    }
}
