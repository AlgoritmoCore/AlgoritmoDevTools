using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

/// <summary>
/// Dónde empieza lo que graba en un camino: sus marcas <c>graba</c>, puestas justo antes de cada acción que graba. Al
/// correr, el intérprete frena en la primera si la corrida es «Sólo repetibles»; acá se mira sin correr, para saber si
/// un caso puede grabar antes de llegar a su <c>hasta</c> (la confirmación, el plan, los tramos).
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static class ZonaQueGraba
{
    /// <summary>El camino (o alguno de sus bloques) tiene marcas <c>graba</c>.</summary>
    public static bool TieneMarcas(Camino camino, CatalogoDeCaminos catalogo) => PrimeraMarca(camino, catalogo, null) is not null;

    /// <summary>
    /// La primera marca <c>graba</c> que puede aparecer antes de la marca <c>hasta</c> <paramref name="hasta"/> (null: el
    /// camino entero), o null si no hay. Recorre en el orden del archivo y entra a los dos lados de cada <c>si</c>, a los
    /// <c>repetir</c> y a los bloques: no sabe qué rama va a tomar la pantalla, así que puede decir que graba de más,
    /// nunca de menos.
    /// </summary>
    public static string? PrimeraMarca(Camino camino, CatalogoDeCaminos catalogo, string? hasta)
    {
        string? marca = null;
        var llego = false;

        void Recorrer(JsonArray? pasos, int profundidad)
        {
            if (pasos is null || profundidad > 10)
            {
                return;
            }
            foreach (var paso in pasos.OfType<JsonObject>())
            {
                if (marca is not null || llego)
                {
                    return;
                }
                switch (CatalogoDeCaminos.AccionDe(paso))
                {
                    case "graba":
                        marca = paso.Texto("graba") ?? "graba";
                        return;
                    case "hasta":
                        llego = hasta is not null && hasta.Equals(paso.Texto("hasta"), StringComparison.OrdinalIgnoreCase);
                        break;
                    case "si":
                        Recorrer(paso["pasos"] as JsonArray, profundidad + 1);
                        Recorrer(paso["sino"] as JsonArray, profundidad + 1);
                        break;
                    case "repetir":
                        Recorrer(paso["pasos"] as JsonArray, profundidad + 1);
                        break;
                    case "usar":
                        if (catalogo.Bloques.TryGetValue(paso.Texto("usar") ?? "", out var bloque))
                        {
                            Recorrer(bloque.Pasos, profundidad + 1);
                        }
                        break;
                }
            }
        }

        Recorrer(camino.Pasos, 0);
        return marca;
    }

    /// <summary>
    /// Si correr el caso hasta <paramref name="hasta"/> puede grabar. Con marcas <c>graba</c> en el camino, lo dicen
    /// ellas; sin marcas, lo de antes: el tramo pedido fuera de <c>tramosQueNoGraban</c> o, corrido entero, el caso no
    /// marcado <c>repetible</c>.
    /// </summary>
    /// <param name="porTramos">Corrido desde la lista de tramos (el hasta lo pidió la pantalla, no el archivo).</param>
    /// <param name="sql">Los <c>"sql"</c> del caso: si la corrida alcanza alguno que no es <c>idempotente</c>, graba (un SQL modifica la base igual que un alta).</param>
    public static bool PuedeGrabar(Camino? camino, CatalogoDeCaminos catalogo, string? hasta, bool repetible, bool porTramos, IReadOnlyList<SqlDeTramo>? sql = null)
    {
        if (sql is { Count: > 0 } && SqlDeTramo.Alcanzadas(sql, camino, hasta).Any(s => s.Graba))
        {
            return true;
        }
        if (camino is not null && TieneMarcas(camino, catalogo))
        {
            return PrimeraMarca(camino, catalogo, hasta) is not null;
        }
        return porTramos
            ? hasta is null || camino is null || !camino.TramosQueNoGraban.Contains(hasta, StringComparer.OrdinalIgnoreCase)
            : !repetible;
    }

    /// <summary>
    /// Si el caso corre con «Sólo repetibles»: con marcas en su camino o con un <c>"sql"</c> que graba siempre (frena en
    /// la primera marca o antes de ese SQL), si no, sólo si está marcado <c>repetible</c>. Los <c>idempotente</c> no
    /// deciden: corren igual.
    /// </summary>
    public static bool CorreConSoloRepetibles(Camino? camino, CatalogoDeCaminos catalogo, bool repetible, IReadOnlyList<SqlDeTramo>? sql = null) =>
        repetible || (sql is not null && sql.Any(s => s.Graba)) || (camino is not null && TieneMarcas(camino, catalogo));
}
