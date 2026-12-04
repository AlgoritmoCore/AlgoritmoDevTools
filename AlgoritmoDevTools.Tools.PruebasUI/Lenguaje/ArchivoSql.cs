using System.Text.RegularExpressions;

namespace AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

/// <summary>Dónde está un .sql: la ruta encontrada, o por qué no se puede correr.</summary>
public sealed record ResolucionDeSql(string? Ruta, string? Problema);

/// <summary>
/// Busca el .sql que nombra un caso o un paso <c>sql</c>: en la carpeta del caso, en las de arriba hasta la de su US, en
/// la del camino y en la del incidente (con subcarpetas), en ese orden. Los deploy del catálogo de Seguridad no se corren: los publica «Update database» de Seguridad.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static partial class ArchivoSql
{
    public static ResolucionDeSql Resolver(string nombre, string carpetaDelCaso, string carpetaDelCamino, IReadOnlyList<string> carpetasDelIncidente)
    {
        if (DeployDelCatalogo().IsMatch(Path.GetFileName(nombre)))
        {
            return new(null, $"{nombre} es un deploy del catálogo de Seguridad: lo cubre «Update database» de Seguridad");
        }
        foreach (var carpeta in new[] { carpetaDelCaso }.Concat(CarpetasDeArriba(carpetaDelCaso)).Append(carpetaDelCamino))
        {
            var ruta = Path.Combine(carpeta, nombre);
            if (File.Exists(ruta))
            {
                return new(Path.GetFullPath(ruta), null);
            }
        }

        var enElIncidente = carpetasDelIncidente.SelectMany(c => EnLaCarpeta(nombre, c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return enElIncidente.Count switch
        {
            1 => new(enElIncidente[0], null),
            > 1 => new(null, $"{nombre} está más de una vez en la carpeta del incidente: {string.Join(", ", enElIncidente)}"),
            _ => new(null, $"no está el archivo {nombre}: se buscó en la carpeta del caso ({carpetaDelCaso}), en la del camino ({carpetaDelCamino}) y en "
                + (carpetasDelIncidente.Count == 0 ? "la del incidente, que el caso no tiene" : $"la del incidente ({string.Join(", ", carpetasDelIncidente)})")),
        };
    }

    /// <summary>
    /// Las carpetas de arriba del caso, de la más cercana a la de la US inclusive (<c>_items\USER198207\Fase2\</c> →
    /// <c>_items\USER198207\</c>): un .sql común a dos fases queda en la de la US. Fuera de una carpeta de US, ninguna.
    /// </summary>
    internal static IEnumerable<string> CarpetasDeArriba(string carpetaDelCaso)
    {
        for (var carpeta = Path.GetDirectoryName(Path.GetFullPath(carpetaDelCaso));
             carpeta is not null && AlgoritmoDevTools.Tools.PruebasUI.Corrida.Caso.ItemDe(carpeta) is not null;
             carpeta = Path.GetDirectoryName(carpeta))
        {
            yield return carpeta;
        }
    }

    // Un nombre con carpeta ("seeds\x.sql") se toma tal cual; uno suelto se busca en todas las subcarpetas.
    private static IEnumerable<string> EnLaCarpeta(string nombre, string carpeta)
    {
        if (!Directory.Exists(carpeta))
        {
            return [];
        }
        if (nombre.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0)
        {
            var ruta = Path.Combine(carpeta, nombre);
            return File.Exists(ruta) ? [Path.GetFullPath(ruta)] : [];
        }
        return Directory.EnumerateFiles(carpeta, nombre, SearchOption.AllDirectories)
            .Where(r => Path.GetFileName(r).Equals(nombre, StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFullPath);
    }

    [GeneratedRegex(@"\.Autorizacion\..*\.deploy\.sql$", RegexOptions.IgnoreCase)]
    private static partial Regex DeployDelCatalogo();
}
