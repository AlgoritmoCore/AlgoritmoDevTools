using AlgoritmoDevTools.Tools.PruebasUI.Services;
using Microsoft.AspNetCore.Components;

namespace AlgoritmoDevTools.UI.Paginas;

/// <summary>Sección "Pruebas de pantalla" de Configuraciones: la carpeta del repo de pruebas.</summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public partial class Configuraciones
{
    [Inject]
    private ServicioDePruebas Pruebas { get; set; } = default!;

    private bool RepoDePruebasValido =>
        Directory.Exists(Path.Combine(Pruebas.CarpetaDelRepo, "Caminos")) && Directory.Exists(Path.Combine(Pruebas.CarpetaDelRepo, "Casos"));

    private async Task ElegirCarpetaDePruebas()
    {
        var elegida = await Dialogos.ElegirCarpeta("Elegí la carpeta del repo de pruebas", Pruebas.CarpetaDelRepo);
        if (string.IsNullOrWhiteSpace(elegida))
        {
            return;
        }
        Pruebas.CarpetaDelRepo = elegida;
        Barra.Informar(RepoDePruebasValido ? "Carpeta del repo de pruebas guardada." : "Guardada, pero no tiene Caminos\\ y Casos\\.", RepoDePruebasValido ? "estado-exito" : "estado-advertencia");
    }
}
