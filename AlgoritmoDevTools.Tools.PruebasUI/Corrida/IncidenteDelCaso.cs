namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// Las carpetas de <c>.planes</c> de la US o el BUG de un caso: ahí se buscan los .sql que el caso nombra.
/// El incidente es el de la carpeta del caso (<c>Casos\_items\USER198207\</c>); fuera de una, los de <c>items</c>.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static class IncidenteDelCaso
{
    /// <summary>Los números del incidente: el de la carpeta del caso, o si no está en una, los de <c>items</c>.</summary>
    public static IReadOnlyList<string> Numeros(Caso caso) =>
        Caso.ItemDe(caso.Carpeta) is { } deLaCarpeta ? [deLaCarpeta] : caso.Items;

    /// <summary>
    /// Las carpetas <c>&lt;planes&gt;\&lt;NRO&gt; - *</c> de cada número, en orden. Un número puede tener más de una
    /// (hoy <c>BUG197187</c> y <c>USER189518</c>): vuelven todas. Un número sin carpeta no suma ninguna.
    /// </summary>
    public static IReadOnlyList<string> Carpetas(Caso caso, string carpetaDePlanes)
    {
        if (!Directory.Exists(carpetaDePlanes))
        {
            return [];
        }
        return Numeros(caso)
            .SelectMany(numero => Directory.GetDirectories(carpetaDePlanes, $"{numero} - *").Order(StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
