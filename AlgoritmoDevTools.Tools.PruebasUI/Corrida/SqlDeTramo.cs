using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// Un .sql que el caso corre antes de los pasos de un tramo (<c>"sql"</c> del caso). <c>inicio</c> es antes de abrir la app.
/// </summary>
/// <param name="Idempotente">Marcado <c>"idempotente": true</c>: correrlo de nuevo deja la base igual (permisos, configuración), así que no cuenta como que graba.</param>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9e «SQL del incidente en los tramos».</remarks>
public sealed record SqlDeTramo(string Tramo, string Archivo, IReadOnlyList<string> Contiene, IReadOnlyList<string> NoContiene, bool Idempotente = false)
{
    public const string Inicio = "inicio";

    public bool EsDeInicio => Tramo.Equals(Inicio, StringComparison.OrdinalIgnoreCase);

    /// <summary>Cuenta como que graba: todo SQL que no está marcado <c>idempotente</c>.</summary>
    public bool Graba => !Idempotente;

    /// <summary>
    /// Lo que corre al pasar la marca <paramref name="marcaPasada"/> (null: al empezar, con las de <c>inicio</c> primero):
    /// las entradas del tramo siguiente, en el orden del caso. Pasada la marca del <c>hasta</c> del caso no corre nada.
    /// </summary>
    public static IReadOnlyList<SqlDeTramo> AntesDe(Caso caso, Camino camino, string? marcaPasada)
    {
        if (caso.Sql.Count == 0)
        {
            return [];
        }
        var orden = camino.TramosEnOrden;
        string? siguiente;
        if (marcaPasada is null)
        {
            siguiente = orden.FirstOrDefault();
        }
        else
        {
            if (caso.Hasta is { } hasta && hasta.Equals(marcaPasada, StringComparison.OrdinalIgnoreCase))
            {
                return [];
            }
            var indice = orden.FindIndex(t => t.Equals(marcaPasada, StringComparison.OrdinalIgnoreCase));
            siguiente = indice >= 0 && indice + 1 < orden.Count ? orden[indice + 1] : null;
        }
        return caso.Sql
            .Where(s => (marcaPasada is null && s.EsDeInicio) || (siguiente is not null && s.Tramo.Equals(siguiente, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(s => s.EsDeInicio ? 0 : 1)
            .ToList();
    }

    /// <summary>Las entradas que alcanza una corrida hasta <paramref name="hasta"/> (null: entera): las de <c>inicio</c> y las de los tramos hasta ese, inclusive.</summary>
    public static IReadOnlyList<SqlDeTramo> Alcanzadas(IReadOnlyList<SqlDeTramo> sql, Camino? camino, string? hasta)
    {
        if (sql.Count == 0 || camino is null)
        {
            return sql;
        }
        var fin = hasta is null ? -1 : camino.TramosEnOrden.FindIndex(t => t.Equals(hasta, StringComparison.OrdinalIgnoreCase));
        return sql.Where(s =>
        {
            if (s.EsDeInicio || fin < 0)
            {
                return true;
            }
            var indice = camino.TramosEnOrden.FindIndex(t => t.Equals(s.Tramo, StringComparison.OrdinalIgnoreCase));
            return indice <= fin;
        }).ToList();
    }

    /// <summary>La lista <c>"sql"</c> del caso; vacía si no la trae.</summary>
    internal static IReadOnlyList<SqlDeTramo> Leer(JsonNode? nodo) => nodo is JsonArray lista
        ? lista.OfType<JsonObject>()
            .Select(s => new SqlDeTramo(s.Texto("tramo") ?? "", s.Texto("archivo") ?? "", Textos(s["contiene"]), Textos(s["noContiene"]), s.Booleano("idempotente")))
            .ToList()
        : [];

    private static List<string> Textos(JsonNode? nodo) =>
        nodo is JsonArray lista ? lista.Select(t => t?.GetValue<string>() ?? "").Where(t => t.Length > 0).ToList() : [];

    public override string ToString() => $"{Archivo} (tramo «{Tramo}»)";
}
