using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// Qué datos lee y escribe un caso: dos casos chocan si uno escribe algo que el otro lee o escribe. Las claves son libres
/// ("cvt", "producto:Glifosato"); una que termina en ":*" abarca su prefijo y <see cref="Todo"/> abarca todo. Portado de
/// <c>_pruebas-ui</c> (Infra\Efectos.cs).
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class Efectos
{
    public const string Todo = "*";

    public static readonly Efectos Ninguno = new([], []);

    /// <summary>Para lo que no se sabe qué toca: corre solo.</summary>
    public static readonly Efectos Exclusivo = new([], [Todo]);

    public IReadOnlyList<string> Lee { get; }
    public IReadOnlyList<string> Escribe { get; }

    public Efectos(IEnumerable<string> lee, IEnumerable<string> escribe)
    {
        Escribe = escribe.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Escribir algo implica leerlo.
        Lee = lee.Concat(Escribe).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public bool EscribeAlgo => Escribe.Count > 0;

    public bool EsExclusivo => Escribe.Contains(Todo);

    /// <summary>La clave por la que chocan, o null si pueden correr a la vez.</summary>
    public string? Choque(Efectos otro) => Comun(Escribe, otro.Lee) ?? Comun(otro.Escribe, Lee);

    /// <summary>
    /// Los efectos de un caso según su camino. Las claves se calculan con los datos del caso; una que usa un campo de una
    /// lista ("producto:{items.producto}") da una clave por elemento. Un caso que frena por una validación cuenta como que
    /// escribe (si la validación se rompe, graba): por eso se toman los efectos declarados tal cual, haya hasta o no.
    /// </summary>
    public static Efectos De(Caso caso, Camino? camino)
    {
        // Un SQL del caso cambia datos que el camino no declara: corre solo.
        if (camino is null || !camino.DeclaraEfectos || caso.Exclusivo || caso.Sql.Count > 0 || caso.Datos.Any(d => d.Key.StartsWith("sql", StringComparison.OrdinalIgnoreCase)))
        {
            return Exclusivo;
        }
        try
        {
            var ambito = caso.Ambito("", camino);
            return new Efectos(camino.Lee.SelectMany(c => Expandir(c, ambito, camino)), camino.Escribe.SelectMany(c => Expandir(c, ambito, camino)));
        }
        catch (Exception)
        {
            // Si falta un dato para decidir, el caso igual fallará al correr; mientras tanto, solo.
            return Exclusivo;
        }
    }

    private static IEnumerable<string> Expandir(string clave, Ambito ambito, Camino camino)
    {
        var lista = camino.Datos.Where(d => d.Value.Tipo == "lista").Select(d => d.Key).FirstOrDefault(l => clave.Contains("{" + l + "."));
        if (lista is null)
        {
            yield return Plantillas.Texto(clave, ambito);
            yield break;
        }
        if (ambito.Buscar(lista, out _) is not JsonArray elementos)
        {
            yield break;
        }
        foreach (var elemento in elementos)
        {
            var interno = new Ambito(ambito);
            interno.Definir(lista, elemento?.DeepClone());
            yield return Plantillas.Texto(clave, interno);
        }
    }

    private static string? Comun(IEnumerable<string> escritas, IEnumerable<string> leidas)
    {
        foreach (var escrita in escritas)
        {
            foreach (var leida in leidas)
            {
                if (Abarca(escrita, leida) || Abarca(leida, escrita))
                {
                    return escrita == Todo || leida == Todo ? Todo : escrita;
                }
            }
        }
        return null;
    }

    private static bool Abarca(string clave, string otra) =>
        clave == Todo
        || clave.Equals(otra, StringComparison.OrdinalIgnoreCase)
        || (clave.EndsWith(":*") && otra.StartsWith(clave[..^1], StringComparison.OrdinalIgnoreCase));

    public override string ToString() =>
        EsExclusivo ? "corre solo"
        : EscribeAlgo ? $"escribe {string.Join(", ", Escribe)}" + (Lee.Count > Escribe.Count ? $"; lee {string.Join(", ", Lee.Except(Escribe))}" : "")
        : Lee.Count > 0 ? $"lee {string.Join(", ", Lee)}"
        : "no toca datos";
}

/// <summary>
/// Qué casos de una tanda pueden ir a la vez: cada caso espera a los anteriores con los que choca, así que cada par que
/// choca corre en el mismo orden que en serie. Portado de <c>_pruebas-ui</c> (Infra\Plan.cs).
/// </summary>
public sealed class Plan
{
    public sealed class Paso
    {
        public required int Indice { get; init; }
        public required string Archivo { get; init; }
        public required Efectos Efectos { get; init; }
        public Caso? Caso { get; init; }
        public string? Problema { get; init; }
        public List<int> Espera { get; } = [];
        public int Ola { get; set; } = 1;
        public (int Indice, string Motivo)? Detras { get; set; }

        /// <summary>
        /// Si correrlo puede grabar (<see cref="ZonaQueGraba.PuedeGrabar"/>): con marcas <c>graba</c> en el camino,
        /// si hay una antes de su <c>hasta</c>; sin marcas, el caso que no es repetible o, corrido por tramos, un tramo
        /// que el camino no declara en <c>tramosQueNoGraban</c>. Con «Sólo repetibles», nunca: frena antes.
        /// </summary>
        public bool Graba { get; init; }

        /// <summary>Los <c>"sql"</c> del caso que la corrida va a alcanzar, para listarlos en la confirmación; vacía con «Sólo repetibles».</summary>
        public IReadOnlyList<SqlDeTramo> Sql { get; init; } = [];
    }

    public required IReadOnlyList<Paso> Pasos { get; init; }

    public int Olas => Pasos.Count == 0 ? 0 : Pasos.Max(p => p.Ola);

    /// <param name="tramo">Si no es null, cada caso corre hasta ese tramo en lugar del <c>hasta</c> de su archivo.</param>
    /// <param name="soloRepetibles">Cada caso frena en su primera marca <c>graba</c>: ninguno graba.</param>
    /// <param name="carpetaDePlanes">Donde buscar los <c>"sql"</c> de cada caso en la carpeta de su incidente; null no busca ahí.</param>
    public static Plan Armar(IReadOnlyList<string> archivos, CatalogoDeCaminos catalogo, Services.TramoPedido? tramo = null, bool soloRepetibles = false, string? carpetaDePlanes = null)
    {
        var pasos = new List<Paso>();
        foreach (var archivo in archivos)
        {
            Caso? caso = null;
            string? problema = null;
            Efectos efectos;
            try
            {
                caso = Caso.Leer(archivo);
                if (tramo is not null)
                {
                    caso = caso.ConHasta(tramo.Hasta);
                }
                var problemas = ValidadorDeCaso.Validar(caso, catalogo, carpetaDePlanes);
                problema = problemas.Count == 0 ? null : string.Join("; ", problemas);
                efectos = Efectos.De(caso, catalogo.Caminos.GetValueOrDefault(caso.Camino));
            }
            catch (Exception ex)
            {
                problema = ex.Message;
                efectos = Efectos.Exclusivo;
            }

            // Un caso que no se puede leer no corre (termina con su problema), así que no graba.
            var delCaso = caso is null ? null : catalogo.Caminos.GetValueOrDefault(caso.Camino);
            var graba = !soloRepetibles && caso is not null
                && ZonaQueGraba.PuedeGrabar(delCaso, catalogo, caso.Hasta, caso.Repetible, porTramos: tramo is not null, sql: caso.Sql);
            IReadOnlyList<SqlDeTramo> sql = soloRepetibles || caso is null || problema is not null ? [] : SqlDeTramo.Alcanzadas(caso.Sql, delCaso, caso.Hasta);
            var paso = new Paso { Indice = pasos.Count, Archivo = archivo, Efectos = efectos, Caso = caso, Problema = problema, Graba = graba, Sql = sql };
            for (var i = 0; i < pasos.Count; i++)
            {
                var motivo = pasos[i].Efectos.Choque(efectos);
                if (motivo is null)
                {
                    continue;
                }
                paso.Espera.Add(i);
                if (pasos[i].Ola + 1 > paso.Ola)
                {
                    paso.Ola = pasos[i].Ola + 1;
                    paso.Detras = (i, motivo);
                }
            }
            pasos.Add(paso);
        }
        return new Plan { Pasos = pasos };
    }
}
