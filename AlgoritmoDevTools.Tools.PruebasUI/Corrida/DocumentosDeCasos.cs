using System.Text.RegularExpressions;
using Markdig;

namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// La <c>descripcion</c> de un caso (en Markdown) y el documento de una carpeta de casos (<c>COBERTURA.md</c> o
/// <c>README.md</c>), para leerlos desde la pantalla.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static partial class DocumentosDeCasos
{
    private const int LargoDeLaBreve = 160;

    private static readonly string[] DeCarpeta = ["COBERTURA.md", "README.md"];

    // Sin HTML crudo: el Markdown lo escribe cualquiera (o la skill) y se muestra dentro de DevTools.
    private static readonly MarkdownPipeline Tuberia = new MarkdownPipelineBuilder().UseAdvancedExtensions().DisableHtml().Build();

    /// <summary>El documento de una carpeta: <c>COBERTURA.md</c> o, si no hay, <c>README.md</c>.</summary>
    public static string? DeLaCarpeta(string carpeta) =>
        DeCarpeta.Select(n => Path.Combine(carpeta, n)).FirstOrDefault(File.Exists);

    /// <summary>
    /// Lo que se muestra al lado del nombre: el primer párrafo de la descripción, sin las marcas de Markdown. Si pasa de
    /// <see cref="LargoDeLaBreve"/>, su primera oración o el principio cortado en una palabra.
    /// </summary>
    public static string Breve(string descripcion)
    {
        var parrafo = PrimerParrafo(descripcion);
        if (parrafo.Length <= LargoDeLaBreve)
        {
            return parrafo;
        }
        var fin = parrafo.IndexOf(". ", StringComparison.Ordinal);
        if (fin > 0 && fin < LargoDeLaBreve)
        {
            return parrafo[..(fin + 1)];
        }
        var corte = parrafo.LastIndexOf(' ', LargoDeLaBreve);
        return parrafo[..(corte > 0 ? corte : LargoDeLaBreve)].TrimEnd(',', ';', ':') + "…";
    }

    /// <summary>Si la descripción tiene más que su breve (otro párrafo, o un párrafo que la breve corta).</summary>
    public static bool HayMasQueLaBreve(string descripcion) =>
        ParrafoSeparador().Split(descripcion.Trim()).Count(p => p.Trim().Length > 0) > 1 || Breve(descripcion) != PrimerParrafo(descripcion);

    /// <summary>El Markdown como HTML para mostrar (tablas, código, listas; el HTML crudo del texto no pasa).</summary>
    public static string AHtml(string markdown) => Markdown.ToHtml(markdown, Tuberia);

    /// <summary>El primer párrafo no vacío, en una línea y sin <c>#</c>, <c>*</c>, <c>_</c>, <c>`</c> ni <c>&gt;</c> de Markdown.</summary>
    private static string PrimerParrafo(string descripcion)
    {
        var parrafo = ParrafoSeparador().Split(descripcion.Trim()).FirstOrDefault(p => p.Trim().Length > 0) ?? string.Empty;
        var enUnaLinea = string.Join(" ", parrafo.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimStart('#', '>', ' ')));
        return MarcasEnLinea().Replace(enUnaLinea, string.Empty).Trim();
    }

    [GeneratedRegex(@"\r?\n\s*\r?\n")]
    private static partial Regex ParrafoSeparador();

    [GeneratedRegex(@"\*\*|__|`")]
    private static partial Regex MarcasEnLinea();
}
