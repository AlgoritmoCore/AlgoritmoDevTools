using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.UI.Paginas;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace AlgoritmoDevTools.UI.Componentes;

/// <summary>
/// Los casos de lo elegido (una carpeta o la regresión) en una grilla: cada subcarpeta es un grupo que se abre y se cierra
/// (una US y sus fases), cada caso una fila y, abierto, sus tramos. Checks por fila (los destildados quedan afuera de
/// Correr) y correr por fila. Agrupa por carpetas, sin importar cómo se llamen.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public partial class GrillaDeCasos
{
    [Inject] private ServicioDePruebas Servicio { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    /// <summary>La ruta de lo elegido desde <c>Casos\</c>; vacía para la regresión.</summary>
    [Parameter, EditorRequired]
    public required string RutaBase { get; set; }

    /// <summary>Todos los nodos del árbol, en su orden: de acá salen las carpetas.</summary>
    [Parameter, EditorRequired]
    public required IReadOnlyList<NodoDeCasos> Nodos { get; set; }

    /// <summary>Los casos que corre lo elegido (con «Sólo repetibles», sólo los repetibles).</summary>
    [Parameter, EditorRequired]
    public required IReadOnlyList<NodoDeCasos> Casos { get; set; }

    /// <summary>Los archivos destildados: el conjunto de la página, que los recuerda mientras está abierta.</summary>
    [Parameter, EditorRequired]
    public required IReadOnlySet<string> Excluidos { get; set; }

    [Parameter]
    public bool SoloRepetibles { get; set; }

    [Parameter]
    public bool Lento { get; set; }

    [Parameter]
    public bool Aislado { get; set; }

    /// <summary>Cambia cuando la página vuelve a leer los casos: los tramos abiertos se vuelven a leer.</summary>
    [Parameter]
    public object? Version { get; set; }

    /// <summary>Tildar o destildar: si alguno de los archivos estaba afuera, entran todos; si no, salen todos.</summary>
    [Parameter]
    public EventCallback<IReadOnlyList<string>> AlAlternar { get; set; }

    /// <summary>Correr una fila: la ruta de un grupo o el nombre de un caso.</summary>
    [Parameter]
    public EventCallback<string> AlCorrer { get; set; }

    [Parameter]
    public EventCallback<NodoDeCasos> AlElegirCaso { get; set; }

    /// <summary>Abrir el lector: título, y el archivo (un COBERTURA.md) o el texto (la descripción de un caso).</summary>
    [Parameter]
    public EventCallback<(string Titulo, string? Archivo, string? Texto)> AlLeer { get; set; }

    [Parameter]
    public EventCallback AlTerminarTramos { get; set; }

    // Los grupos arrancan abiertos y los casos cerrados: se guarda lo contrario de lo que arranca.
    private readonly HashSet<string> _cerrados = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _casosAbiertos = new(StringComparer.OrdinalIgnoreCase);

    private enum Tildado { Todos, Algunos, Ninguno }

    /// <summary>Una fila de la grilla: un grupo (con todos los casos que tiene adentro) o un caso.</summary>
    private sealed record Fila(bool EsGrupo, int Nivel, NodoDeCasos Nodo, IReadOnlyList<NodoDeCasos> Casos);

    // «A medias» es una propiedad del elemento, no un atributo: la pone devtools.sincronizarParciales con data-parcial.
    protected override async Task OnAfterRenderAsync(bool firstRender) =>
        await JS.InvokeVoidAsync("devtools.sincronizarParciales");

    /// <summary>Las filas visibles, en orden: en cada nivel, primero las subcarpetas y después los casos sueltos.</summary>
    private List<Fila> Filas()
    {
        var filas = new List<Fila>();
        Agregar(RutaBase, 0, filas);
        return filas;
    }

    private void Agregar(string ruta, int nivel, List<Fila> filas)
    {
        foreach (var carpeta in Nodos.Where(n => !n.EsCaso && EsHijo(n, ruta)))
        {
            var casos = Casos.Where(c => c.Ancestros.Contains(carpeta.Ruta, StringComparer.OrdinalIgnoreCase)).ToList();
            if (casos.Count == 0)
            {
                continue;
            }
            filas.Add(new Fila(true, nivel, carpeta, casos));
            if (!_cerrados.Contains(carpeta.Ruta))
            {
                Agregar(carpeta.Ruta, nivel + 1, filas);
            }
        }
        foreach (var caso in Casos.Where(c => EsHijo(c, ruta)))
        {
            filas.Add(new Fila(false, nivel, caso, [caso]));
        }
    }

    // La carpeta de un caso es la última de sus ancestros; la de arriba de una carpeta, también (sus ancestros no la incluyen).
    private static bool EsHijo(NodoDeCasos nodo, string ruta) =>
        string.Equals(nodo.Ancestros.Count > 0 ? nodo.Ancestros[^1] : "", ruta, StringComparison.OrdinalIgnoreCase);

    private Tildado EstadoDelGrupo(IReadOnlyList<NodoDeCasos> casos)
    {
        var archivos = Archivos(casos);
        var afuera = archivos.Count(Excluidos.Contains);
        return afuera == 0 ? Tildado.Todos : afuera == archivos.Count ? Tildado.Ninguno : Tildado.Algunos;
    }

    private static IReadOnlyList<string> Archivos(IEnumerable<NodoDeCasos> casos) =>
        casos.Where(c => c.Archivo is not null).Select(c => c.Archivo!).ToList();

    private static string Resumen(IEnumerable<NodoDeCasos> casos) =>
        ResumenDeCasos.De(casos.Select(c => (c.Ultimo?.Resultado, c.Graba))).ToString();

    private void AlternarGrupo(string ruta)
    {
        if (!_cerrados.Remove(ruta))
        {
            _cerrados.Add(ruta);
        }
    }

    private void AlternarCaso(string archivo)
    {
        if (!_casosAbiertos.Remove(archivo))
        {
            _casosAbiertos.Add(archivo);
        }
    }
}
