using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;

/// <summary>
/// Los <c>"sql"</c> de un caso: dónde se buscan, qué corre al pasar cada marca, qué impide arrancar y por qué cuentan
/// como que graban.
/// </summary>
public sealed class SqlDelIncidenteTest : IDisposable
{
    // Tramos en orden: cabecera (en un bloque), item (dentro de un si) y confirmar.
    private const string Camino = """
        { "camino": "Factura",
          "datos": { "hasta": { "tipo": "opcion", "valores": ["cabecera", "item", "confirmar"] } },
          "pasos": [
            { "navegar": "/factura" },
            { "usar": "Cabecera" },
            { "si": { "visible": { "texto": "Item" } }, "pasos": [ { "clic": { "texto": "Item" } }, { "hasta": "item" } ] },
            { "clic": { "texto": "Confirmar" } },
            { "hasta": "confirmar" },
            { "clic": { "texto": "Aceptar" } } ] }
        """;

    private const string Bloque = """{ "bloque": "Cabecera", "pasos": [ { "clic": { "texto": "Cabecera" } }, { "hasta": "cabecera" } ] }""";

    private readonly RepoDePrueba _repo = new();

    private string Planes => Path.Combine(_repo.Raiz, ".planes");

    private CatalogoDeCaminos Catalogo()
    {
        _repo.Escribir(@"Caminos\Factura.camino.json", Camino);
        _repo.Escribir(@"Bloques\Cabecera.bloque.json", Bloque);
        var catalogo = CatalogoDeCaminos.Cargar(_repo.Raiz);
        Assert.Empty(catalogo.Errores);
        return catalogo;
    }

    private Caso Caso(string sql, string? hasta = null) => PruebasUI.Corrida.Caso.Leer(_repo.Escribir(@"Casos\_items\USER1\factura.json",
        $$"""{ "camino": "Factura", "sql": {{sql}}, "datos": { {{(hasta is null ? "" : $"\"hasta\": \"{hasta}\"")}} } }"""));

    // ── Dónde se busca el archivo ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void BuscaEnElCasoDespuesEnElCaminoYDespuesEnElIncidente()
    {
        var caso = _repo.Escribir(@"Casos\a.sql", "caso");
        var camino = _repo.Escribir(@"Caminos\b.sql", "camino");
        _repo.Escribir(@"Caminos\a.sql", "camino");
        var incidente = _repo.Escribir(@".planes\USER1 - Factura\scripts\c.sql", "incidente");
        _repo.Escribir(@".planes\USER1 - Factura\a.sql", "incidente");
        string[] carpetasDelIncidente = [Path.Combine(Planes, "USER1 - Factura")];
        var carpetaDelCaso = Path.Combine(_repo.Raiz, "Casos");
        var carpetaDelCamino = Path.Combine(_repo.Raiz, "Caminos");

        Assert.Equal(caso, ArchivoSql.Resolver("a.sql", carpetaDelCaso, carpetaDelCamino, carpetasDelIncidente).Ruta);
        Assert.Equal(camino, ArchivoSql.Resolver("b.sql", carpetaDelCaso, carpetaDelCamino, carpetasDelIncidente).Ruta);
        Assert.Equal(incidente, ArchivoSql.Resolver("c.sql", carpetaDelCaso, carpetaDelCamino, carpetasDelIncidente).Ruta);
        Assert.Equal(incidente, ArchivoSql.Resolver(@"scripts\c.sql", carpetaDelCaso, carpetaDelCamino, carpetasDelIncidente).Ruta);
    }

    [Fact]
    public void DesdeUnaFaseSubeHastaLaCarpetaDeLaUsAntesQueElCamino()
    {
        var deLaUs = _repo.Escribir(@"Casos\_items\USER1\comun.sql", "us");
        var intermedio = _repo.Escribir(@"Casos\_items\USER1\Fase2\seeds.sql", "intermedio");
        _repo.Escribir(@"Caminos\comun.sql", "camino");
        var carpetaDelCaso = Path.Combine(_repo.Raiz, @"Casos\_items\USER1\Fase2\Grupo");
        var carpetaDelCamino = Path.Combine(_repo.Raiz, "Caminos");

        Assert.Equal(deLaUs, ArchivoSql.Resolver("comun.sql", carpetaDelCaso, carpetaDelCamino, []).Ruta);
        Assert.Equal(intermedio, ArchivoSql.Resolver("seeds.sql", carpetaDelCaso, carpetaDelCamino, []).Ruta);
    }

    [Fact]
    public void ConElMismoNombreEnLaFaseYEnLaUsGanaElMasCercano()
    {
        var deLaFase = _repo.Escribir(@"Casos\_items\USER1\Fase2\resolucion.sql", "fase");
        _repo.Escribir(@"Casos\_items\USER1\resolucion.sql", "us");

        var resolucion = ArchivoSql.Resolver("resolucion.sql", Path.Combine(_repo.Raiz, @"Casos\_items\USER1\Fase2"), Path.Combine(_repo.Raiz, "Caminos"), []);

        Assert.Equal(deLaFase, resolucion.Ruta);
    }

    [Fact]
    public void FueraDeUnaCarpetaDeUsNoSubeNiPasaDeLaCarpetaDeLaUs()
    {
        _repo.Escribir(@"Casos\Dominio\arriba.sql", "dominio");
        _repo.Escribir(@"Casos\_items\arriba.sql", "items");

        Assert.Null(ArchivoSql.Resolver("arriba.sql", Path.Combine(_repo.Raiz, @"Casos\Dominio\Base"), Path.Combine(_repo.Raiz, "Caminos"), []).Ruta);
        Assert.Null(ArchivoSql.Resolver("arriba.sql", Path.Combine(_repo.Raiz, @"Casos\_items\USER1\Fase1"), Path.Combine(_repo.Raiz, "Caminos"), []).Ruta);
        Assert.Equal(new[] { Path.Combine(_repo.Raiz, @"Casos\_items\USER1") }, ArchivoSql.CarpetasDeArriba(Path.Combine(_repo.Raiz, @"Casos\_items\USER1\Fase1")));
        Assert.Empty(ArchivoSql.CarpetasDeArriba(Path.Combine(_repo.Raiz, @"Casos\_items\USER1")));
    }

    [Fact]
    public void ElMismoNombreDosVecesEnElIncidenteEsErrorYNombraLasDosRutas()
    {
        var primera = _repo.Escribir(@".planes\BUG3 - Empresa de transporte\seed.sql", "");
        var segunda = _repo.Escribir(@".planes\BUG3 - Habilitar campos\viejos\seed.sql", "");

        var resolucion = ArchivoSql.Resolver("seed.sql", _repo.Raiz, _repo.Raiz,
            [Path.Combine(Planes, "BUG3 - Empresa de transporte"), Path.Combine(Planes, "BUG3 - Habilitar campos")]);

        Assert.Null(resolucion.Ruta);
        Assert.Contains(primera, resolucion.Problema);
        Assert.Contains(segunda, resolucion.Problema);
    }

    [Fact]
    public void UnDeployDelCatalogoNoSeCorreAunqueEste()
    {
        _repo.Escribir(@"Casos\USER198207-F3.Autorizacion.Catalogo.deploy.sql", "");

        var resolucion = ArchivoSql.Resolver("USER198207-F3.Autorizacion.Catalogo.deploy.sql", Path.Combine(_repo.Raiz, "Casos"), _repo.Raiz, []);

        Assert.Null(resolucion.Ruta);
        Assert.Contains("lo cubre «Update database» de Seguridad", resolucion.Problema);
    }

    [Fact]
    public void UnArchivoQueNoEstaNombraDondeSeBusco()
    {
        var incidente = Directory.CreateDirectory(Path.Combine(Planes, "USER1 - Factura")).FullName;

        var problema = ArchivoSql.Resolver("falta.sql", @"C:\casos", @"C:\caminos", [incidente]).Problema;

        Assert.Contains("falta.sql", problema);
        Assert.Contains(@"C:\casos", problema);
        Assert.Contains(@"C:\caminos", problema);
        Assert.Contains(incidente, problema);
        Assert.Contains("que el caso no tiene", ArchivoSql.Resolver("falta.sql", @"C:\casos", @"C:\caminos", []).Problema);
    }

    // ── El modelo ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ElCasoLeeSusSqlYLosConservaAlCambiarElHasta()
    {
        var caso = Caso("""[ { "tramo": "inicio", "archivo": "permiso.sql" }, { "tramo": "confirmar", "archivo": "verificar.sql", "contiene": ["PENDIENTE"], "noContiene": ["ERROR"] } ]""");

        Assert.Equal(2, caso.Sql.Count);
        Assert.True(caso.Sql[0].EsDeInicio);
        Assert.Equal(["PENDIENTE"], caso.Sql[1].Contiene);
        Assert.Equal(["ERROR"], caso.Sql[1].NoContiene);
        Assert.Same(caso.Sql, caso.ConHasta("item").Sql);
    }

    [Fact]
    public void UnCasoSinSqlNoTraeNinguno()
    {
        var caso = PruebasUI.Corrida.Caso.Leer(_repo.Escribir(@"Casos\sin.json", """{ "camino": "Factura" }"""));

        Assert.Empty(caso.Sql);
        Assert.Empty(SqlDeTramo.AntesDe(caso, Catalogo().Caminos["Factura"], null));
    }

    // ── Qué corre en cada punto ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AlEmpezarCorrenLosDeInicioPrimeroYDespuesLosDelPrimerTramo()
    {
        var camino = Catalogo().Caminos["Factura"];
        var caso = Caso("""[ { "tramo": "cabecera", "archivo": "1.sql" }, { "tramo": "inicio", "archivo": "2.sql" }, { "tramo": "item", "archivo": "3.sql" }, { "tramo": "inicio", "archivo": "4.sql" } ]""");

        Assert.Equal(["2.sql", "4.sql", "1.sql"], SqlDeTramo.AntesDe(caso, camino, null).Select(s => s.Archivo));
    }

    [Fact]
    public void AlPasarUnaMarcaCorrenLosDelTramoSiguienteAunqueLaMarcaEsteEnUnBloque()
    {
        var camino = Catalogo().Caminos["Factura"];
        var caso = Caso("""[ { "tramo": "item", "archivo": "a.sql" }, { "tramo": "confirmar", "archivo": "b.sql" }, { "tramo": "item", "archivo": "c.sql" } ]""");

        Assert.Equal(["a.sql", "c.sql"], SqlDeTramo.AntesDe(caso, camino, "cabecera").Select(s => s.Archivo));
        Assert.Equal(["b.sql"], SqlDeTramo.AntesDe(caso, camino, "item").Select(s => s.Archivo));
        Assert.Empty(SqlDeTramo.AntesDe(caso, camino, "confirmar"));
    }

    [Fact]
    public void PasadaLaMarcaDelHastaDelCasoNoCorreNada()
    {
        var camino = Catalogo().Caminos["Factura"];
        var caso = Caso("""[ { "tramo": "confirmar", "archivo": "b.sql" } ]""", hasta: "item");

        Assert.Empty(SqlDeTramo.AntesDe(caso, camino, "item"));
        Assert.Empty(SqlDeTramo.Alcanzadas(caso.Sql, camino, "item"));
        Assert.Single(SqlDeTramo.Alcanzadas(caso.Sql, camino, "confirmar"));
        Assert.Single(SqlDeTramo.Alcanzadas(caso.Sql, camino, null));
    }

    // ── Qué impide arrancar ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void UnCasoConSqlDelIncidenteBienPuestoSeValida()
    {
        var catalogo = Catalogo();
        _repo.Escribir(@".planes\USER1 - Factura\USER1-F3.Seed.sql", "SELECT 1");
        var caso = Caso("""[ { "tramo": "inicio", "archivo": "USER1-F3.Seed.sql" }, { "tramo": "item", "archivo": "USER1-F3.Seed.sql" } ]""");

        Assert.Empty(ValidadorDeCaso.Validar(caso, catalogo, Planes));
        // Sin la carpeta de planes, el archivo del incidente no se encuentra.
        Assert.Contains(ValidadorDeCaso.Validar(caso, catalogo), p => p.Contains("USER1-F3.Seed.sql"));
    }

    [Fact]
    public void UnTramoQueElCaminoNoTieneListaLosValidosConInicio()
    {
        var catalogo = Catalogo();
        _repo.Escribir(@"Casos\_items\USER1\a.sql", "");

        var problema = Assert.Single(ValidadorDeCaso.Validar(Caso("""[ { "tramo": "grabar", "archivo": "a.sql" } ]"""), catalogo, Planes));

        Assert.Contains("\"grabar\"", problema);
        Assert.Contains("inicio, cabecera, item, confirmar", problema);
    }

    [Fact]
    public void UnTramoQueEmpiezaEnUnaMarcaDentroDeUnSiNoSePuedeUsar()
    {
        var catalogo = Catalogo();
        _repo.Escribir(@"Casos\_items\USER1\a.sql", "");

        var problema = Assert.Single(ValidadorDeCaso.Validar(Caso("""[ { "tramo": "confirmar", "archivo": "a.sql" } ]"""), catalogo, Planes));

        Assert.Contains("\"item\"", problema);
        Assert.Contains("si o un repetir", problema);
    }

    [Fact]
    public void UnArchivoQueNoSeEncuentraOUnDeployImpidenArrancar()
    {
        var catalogo = Catalogo();
        _repo.Escribir(@".planes\USER1 - Factura\USER1-F3.Autorizacion.Catalogo.deploy.sql", "");

        var problemas = ValidadorDeCaso.Validar(Caso("""[ { "tramo": "inicio", "archivo": "falta.sql" }, { "tramo": "inicio", "archivo": "USER1-F3.Autorizacion.Catalogo.deploy.sql" } ]"""), catalogo, Planes);

        Assert.Equal(2, problemas.Count);
        Assert.Contains("falta.sql", problemas[0]);
        Assert.Contains("lo cubre «Update database» de Seguridad", problemas[1]);
    }

    // ── Cuenta como que graba ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void UnSqlQueLaCorridaAlcanzaGrabaAunqueElCasoSeaRepetible()
    {
        var catalogo = Catalogo();
        var camino = catalogo.Caminos["Factura"];
        var caso = Caso("""[ { "tramo": "confirmar", "archivo": "b.sql" } ]""");

        Assert.False(ZonaQueGraba.PuedeGrabar(camino, catalogo, "item", repetible: true, porTramos: false, sql: caso.Sql));
        Assert.True(ZonaQueGraba.PuedeGrabar(camino, catalogo, "confirmar", repetible: true, porTramos: false, sql: caso.Sql));
        Assert.True(ZonaQueGraba.PuedeGrabar(camino, catalogo, "item", repetible: true, porTramos: true,
            sql: Caso("""[ { "tramo": "inicio", "archivo": "a.sql" } ]""").Sql));
        Assert.True(ZonaQueGraba.CorreConSoloRepetibles(camino, catalogo, repetible: false, caso.Sql));
        Assert.False(ZonaQueGraba.CorreConSoloRepetibles(camino, catalogo, repetible: false));
    }

    [Fact]
    public void UnSqlIdempotenteNoCuentaComoQueGrabaNiDecideSoloRepetibles()
    {
        var catalogo = Catalogo();
        var camino = catalogo.Caminos["Factura"];
        var idempotente = Caso("""[ { "tramo": "inicio", "archivo": "permiso.sql", "idempotente": true } ]""");
        var mezclado = Caso("""[ { "tramo": "inicio", "archivo": "permiso.sql", "idempotente": true }, { "tramo": "confirmar", "archivo": "b.sql" } ]""");

        Assert.True(idempotente.Sql[0].Idempotente);
        Assert.False(idempotente.Sql[0].Graba);
        Assert.False(mezclado.Sql[1].Idempotente);
        Assert.False(ZonaQueGraba.PuedeGrabar(camino, catalogo, null, repetible: true, porTramos: false, sql: idempotente.Sql));
        Assert.False(ZonaQueGraba.PuedeGrabar(camino, catalogo, "item", repetible: true, porTramos: false, sql: mezclado.Sql));
        Assert.True(ZonaQueGraba.PuedeGrabar(camino, catalogo, "confirmar", repetible: true, porTramos: false, sql: mezclado.Sql));
        // Sólo idempotentes: con «Sólo repetibles» corre si el caso es repetible, igual que sin "sql".
        Assert.False(ZonaQueGraba.CorreConSoloRepetibles(camino, catalogo, repetible: false, idempotente.Sql));
        Assert.True(ZonaQueGraba.CorreConSoloRepetibles(camino, catalogo, repetible: true, idempotente.Sql));
        Assert.True(ZonaQueGraba.CorreConSoloRepetibles(camino, catalogo, repetible: false, mezclado.Sql));
    }

    [Fact]
    public void ElPlanListaLosSqlQueVanACorrerYConSoloRepetiblesNinguno()
    {
        var catalogo = Catalogo();
        _repo.Escribir(@"Casos\_items\USER1\a.sql", "");
        var archivo = _repo.Escribir(@"Casos\_items\USER1\factura.json",
            """{ "camino": "Factura", "repetible": true, "sql": [ { "tramo": "inicio", "archivo": "a.sql" } ] }""");

        var plan = Plan.Armar([archivo], catalogo, carpetaDePlanes: Planes);
        var soloRepetibles = Plan.Armar([archivo], catalogo, soloRepetibles: true, carpetaDePlanes: Planes);

        Assert.Null(plan.Pasos[0].Problema);
        Assert.True(plan.Pasos[0].Graba);
        Assert.Equal("a.sql (tramo «inicio»)", Assert.Single(plan.Pasos[0].Sql).ToString());
        Assert.True(plan.Pasos[0].Efectos.EsExclusivo);
        Assert.False(soloRepetibles.Pasos[0].Graba);
        Assert.Empty(soloRepetibles.Pasos[0].Sql);
    }

    [Fact]
    public void UnCasoRepetibleConSoloSqlIdempotentesNoGrabaEnElPlan()
    {
        var catalogo = Catalogo();
        _repo.Escribir(@"Casos\_items\USER1\permiso.sql", "");
        var archivo = _repo.Escribir(@"Casos\_items\USER1\factura.json",
            """{ "camino": "Factura", "repetible": true, "sql": [ { "tramo": "inicio", "archivo": "permiso.sql", "idempotente": true } ] }""");

        var plan = Plan.Armar([archivo], catalogo, carpetaDePlanes: Planes);

        Assert.Null(plan.Pasos[0].Problema);
        Assert.False(plan.Pasos[0].Graba);
        // Igual corre solo: el SQL cambia datos que el camino no declara.
        Assert.True(plan.Pasos[0].Efectos.EsExclusivo);
    }

    public void Dispose() => _repo.Dispose();
}
