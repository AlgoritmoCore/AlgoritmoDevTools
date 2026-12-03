using System.Diagnostics;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;
using AlgoritmoDevTools.UI.Paginas;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace AlgoritmoDevTools.UI.Componentes;

/// <summary>Las capturas de un caso en Historial y fallas, en un diálogo con el carrusel que abre el ícono de imágenes.</summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public partial class CarruselDeCapturas
{
    /// <summary>Las capturas en orden: antes, acción y después de cada paso.</summary>
    [Parameter, EditorRequired]
    public IReadOnlyList<(EntradaDeRegistro Entrada, CapturaDelRegistro Captura)> Capturas { get; set; } = [];

    /// <summary>El título del diálogo: el caso y su resultado.</summary>
    [Parameter]
    public string Titulo { get; set; } = "Capturas";

    private IReadOnlyList<(EntradaDeRegistro Entrada, CapturaDelRegistro Captura)>? _mostradas;
    private ElementReference _dialogo;
    private bool _abierto;
    private bool _enfocar;
    private int _inicial;
    private int _indice;

    /// <summary>Con otro caso elegido se cierra, y la próxima apertura arranca en la última captura del paso que falló (o en la primera).</summary>
    protected override void OnParametersSet()
    {
        if (ReferenceEquals(Capturas, _mostradas))
        {
            return;
        }
        _mostradas = Capturas;
        _abierto = false;
        var ultimaDeLaFalla = Capturas.ToList().FindLastIndex(x => EsFalla(x.Entrada));
        _inicial = ultimaDeLaFalla >= 0 ? ultimaDeLaFalla : 0;
    }

    // El foco va al diálogo al abrirlo, para que las flechas y Esc respondan sin hacer clic antes.
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_enfocar && _abierto)
        {
            _enfocar = false;
            await _dialogo.FocusAsync();
        }
    }

    /// <summary>Abre el diálogo en la última captura del paso que falló (o en la primera): lo usa el ícono de imágenes del detalle.</summary>
    public void AbrirDesdeLaFalla()
    {
        if (Capturas.Count == 0) return;
        AbrirEn(_inicial);
        StateHasChanged();
    }

    private void AbrirEn(int indice)
    {
        Ir(indice);
        _enfocar = !_abierto;
        _abierto = true;
    }

    private void Cerrar() => _abierto = false;

    private void Ir(int indice) => _indice = Math.Clamp(indice, 0, Math.Max(0, Capturas.Count - 1));

    private void Tecla(KeyboardEventArgs e)
    {
        switch (e.Key)
        {
            case "ArrowLeft": Ir(_indice - 1); break;
            case "ArrowRight": Ir(_indice + 1); break;
            case "Home": Ir(0); break;
            case "End": Ir(Capturas.Count - 1); break;
            case "Escape": Cerrar(); break;
        }
    }

    private static bool EsFalla(EntradaDeRegistro entrada) => entrada.Resultado == "falla";

    private static string Pie(EntradaDeRegistro entrada, CapturaDelRegistro captura) =>
        $"{entrada.N}. {entrada.Paso} · {entrada.Tipo} · {captura.Momento} · {entrada.Ms} ms" +
        (entrada.Intentos > 1 ? $" · {entrada.Intentos} intentos" : "");

    private static void Abrir(string ruta)
    {
        try
        {
            Process.Start(new ProcessStartInfo(ruta) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Sin visor de imágenes asociado: queda la que se ve en el carrusel.
        }
    }
}
