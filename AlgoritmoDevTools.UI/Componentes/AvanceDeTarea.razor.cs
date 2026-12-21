using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;
using AlgoritmoDevTools.UI.Servicios;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace AlgoritmoDevTools.UI.Componentes;

/// <summary>Muestra el avance de <see cref="TareaDePerfiles"/> y se redibuja solo a medida que lee el log.</summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.Perfiles/README.referencia-tecnica-funcional-perfiles-de-desarrollo.md.</remarks>
public partial class AvanceDeTarea : IDisposable
{
    /// <summary>Qué hace Detener, o por qué no se puede.</summary>
    private string TituloDeDetener => Tarea.PausaPedida
        ? "Ya se pidió: el 31 termina el dominio en curso y se corta al arrancar el siguiente."
        : Tarea.PuedePausar
            ? "Detener sin dejar un dominio a medias: termina el dominio en curso y corta al arrancar el siguiente. Después se sigue con Desde."
            : Tarea.Progreso?.Fase == LectorDeProgreso.FaseFinal || Tarea.EnElUltimoDominio
                ? "Es el último dominio de la corrida (o ya está en los objetos finales): no hay un dominio siguiente donde cortar, dejalo terminar."
                : "Para cortar entre dominios hace falta un dev.ps1 que acepte -FromDomain, para poder seguir después.";

    [Inject]
    private TareaDePerfiles Tarea { get; set; } = default!;

    [Inject]
    private BarraDeEstado Barra { get; set; } = default!;

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    private async Task Copiar(ErrorDeMigracion error)
    {
        try
        {
            await JS.InvokeVoidAsync("navigator.clipboard.writeText", error.ParaCopiar());
            Barra.Informar("Error copiado al portapapeles.", "estado-exito");
        }
        catch (Exception)
        {
            Barra.Informar("No se pudo copiar: el error completo está en la salida de dev.ps1.", "estado-advertencia");
        }
    }

    /// <summary>Retoma el 31 desde el dominio que recibe. Sin esto, el botón no aparece.</summary>
    [Parameter]
    public EventCallback<string> AlRetomar { get; set; }

    [Parameter]
    public bool Deshabilitado { get; set; }

    private string ClaseDeLaBarra => Tarea.Corriendo
        ? Tarea.Porcentaje is null ? "indeterminada" : string.Empty
        : Tarea.Codigo == 0 ? "exito" : Tarea.Detenida ? string.Empty : "error";

    protected override void OnInitialized() => Tarea.Cambio += AlCambiar;

    private void AlCambiar(object? sender, EventArgs e) => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => Tarea.Cambio -= AlCambiar;
}
