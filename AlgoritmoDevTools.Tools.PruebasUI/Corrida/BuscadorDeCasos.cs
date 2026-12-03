namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// Qué casos corren, como el <c>correr</c> de <c>_pruebas-ui</c> (Infra\Corredor.cs): "todos" (la regresión, sin las
/// carpetas que empiezan con "_"), una ruta desde <c>Casos\</c>, una carpeta de cualquier nivel (una UF, "Base"), un item
/// ("USER200177", con o sin "#"), un nombre exacto o un pedazo. Se ordena por nombre de archivo y no por ruta: un item
/// repartido en carpetas corre en el orden de sus prefijos, que pone los casos que frenan antes de los que graban.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static class BuscadorDeCasos
{
    /// <summary>Todos los casos del repo (sin las plantillas "_*.json"), en el orden en que corren.</summary>
    public static List<string> Todos(string carpetaDeCasos) =>
        Directory.Exists(carpetaDeCasos)
            ? Directory.GetFiles(carpetaDeCasos, "*.json", SearchOption.AllDirectories)
                .Where(a => !Path.GetFileName(a).StartsWith('_'))
                .OrderBy(a => Path.GetFileName(a), StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : [];

    /// <summary>
    /// Los casos con el mismo nombre en distintas carpetas: el historial reconoce cada caso por su nombre, así que dos
    /// iguales mezclarían sus resultados.
    /// </summary>
    public static IEnumerable<string> Repetidos(string carpetaDeCasos) =>
        Todos(carpetaDeCasos)
            .GroupBy(a => Path.GetFileName(a), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key} ({string.Join(" y ", g.Select(a => Path.GetRelativePath(carpetaDeCasos, Path.GetDirectoryName(a)!)))})");

    public static List<string> Buscar(string carpetaDeCasos, IEnumerable<string> pedidos)
    {
        var todos = Todos(carpetaDeCasos);

        IEnumerable<string> Elegir(string pedido)
        {
            if (pedido.Equals("todos", StringComparison.OrdinalIgnoreCase))
            {
                return todos.Where(a => !Carpetas(carpetaDeCasos, a).Any(c => c.StartsWith('_')));
            }

            var carpeta = Path.Combine(carpetaDeCasos, pedido);
            if (Directory.Exists(carpeta))
            {
                return todos.Where(a => a.StartsWith(carpeta + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            }

            var sinNumeral = pedido.Replace("#", "");
            var enCarpeta = todos.Where(a => Carpetas(carpetaDeCasos, a).Contains(sinNumeral, StringComparer.OrdinalIgnoreCase)
                                          || Caso.ItemsDe(a).Contains(sinNumeral, StringComparer.OrdinalIgnoreCase)).ToList();
            if (enCarpeta.Count > 0)
            {
                return enCarpeta;
            }

            var exactos = todos.Where(a => Path.GetFileNameWithoutExtension(a).Equals(pedido, StringComparison.OrdinalIgnoreCase)).ToList();
            return exactos.Count > 0
                ? exactos
                : todos.Where(a => Path.GetFileNameWithoutExtension(a).Contains(pedido, StringComparison.OrdinalIgnoreCase));
        }

        var elegidos = pedidos.SelectMany(Elegir).Distinct().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return todos.Where(elegidos.Contains).ToList();
    }

    /// <summary>Las carpetas entre <c>Casos\</c> y el archivo: dominio, UF y caso de uso, o _items e item.</summary>
    public static string[] Carpetas(string carpetaDeCasos, string archivo) =>
        (Path.GetDirectoryName(Path.GetRelativePath(carpetaDeCasos, archivo)) ?? "").Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
}
