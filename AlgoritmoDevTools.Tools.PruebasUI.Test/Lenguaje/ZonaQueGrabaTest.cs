using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Services;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;

/// <summary>Las marcas «graba»: dónde empieza lo que graba, qué dice el plan con y sin «Sólo repetibles», y los tramos.</summary>
public sealed class ZonaQueGrabaTest
{
    // Como la imputación: la cabecera se da de alta sólo si no existe (un si), y aceptar el ítem graba.
    private const string Camino = """
        { "camino": "Imputacion",
          "datos": { "hasta": { "tipo": "opcion", "valores": ["pantalla", "item", "producto"] } },
          "pasos": [
            { "navegar": "/imputacion" },
            { "hasta": "pantalla" },
            { "si": { "visible": { "texto": "Seleccione la jerarquía" } },
              "pasos": [ { "graba": "da de alta la cabecera" }, { "clic": { "texto": "Aceptar" } } ],
              "sino": [ { "clic": { "texto": "Cerrar" } } ] },
            { "clic": { "texto": "Item" } },
            { "hasta": "item" },
            { "clic": { "texto": "Producto" } },
            { "hasta": "producto" },
            { "graba": "graba el ítem" },
            { "clic": { "texto": "Aceptar" } } ] }
        """;

    [Fact]
    public void LaPrimeraMarcaEsLaQueApareceAntesDelHasta()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Imputacion.camino.json", Camino);
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Empty(catalogo.Errores);
        var camino = catalogo.Caminos["Imputacion"];

        Assert.True(ZonaQueGraba.TieneMarcas(camino, catalogo));
        Assert.Null(ZonaQueGraba.PrimeraMarca(camino, catalogo, "pantalla"));
        // La del si cuenta aunque la pantalla pueda ir por el sino: puede decir que graba de más, nunca de menos.
        Assert.Equal("da de alta la cabecera", ZonaQueGraba.PrimeraMarca(camino, catalogo, "item"));
        Assert.Equal("da de alta la cabecera", ZonaQueGraba.PrimeraMarca(camino, catalogo, null));
    }

    [Fact]
    public void LaMarcaDeUnBloqueCuenta()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Bloques\Grabar.bloque.json", """{ "bloque": "Grabar", "pasos": [ { "graba": "graba el comprobante" }, { "clic": { "texto": "Grabar" } } ] }""");
        repo.Escribir(@"Caminos\ConBloque.camino.json", """{ "camino": "ConBloque", "pasos": [ { "navegar": "/x" }, { "usar": "Grabar" } ] }""");
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Empty(catalogo.Errores);
        Assert.Equal("graba el comprobante", ZonaQueGraba.PrimeraMarca(catalogo.Caminos["ConBloque"], catalogo, null));
    }

    [Fact]
    public void UnaMarcaSinTextoNoValida()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Mal.camino.json", """{ "camino": "Mal", "pasos": [ { "graba": "" } ] }""");
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Contains(catalogo.Errores, e => e.Motivo.Contains("\"graba\" necesita"));
        Assert.False(catalogo.Caminos.ContainsKey("Mal"));
    }

    [Fact]
    public void ConMarcasElPlanDiceQueGrabaPorLasMarcasYConSoloRepetiblesNinguno()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Imputacion.camino.json", Camino);
        // "repetible" no cuenta con marcas en el camino: lo dicen ellas.
        var pantalla = repo.Escribir(@"Casos\x\a-pantalla.json", """{ "camino": "Imputacion", "repetible": false, "datos": { "hasta": "pantalla" } }""");
        var entero = repo.Escribir(@"Casos\x\b-entero.json", """{ "camino": "Imputacion", "repetible": true }""");
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);

        var plan = Plan.Armar([pantalla, entero], catalogo);
        Assert.Equal([false, true], plan.Pasos.Select(p => p.Graba));

        var soloRepetibles = Plan.Armar([pantalla, entero], catalogo, soloRepetibles: true);
        Assert.All(soloRepetibles.Pasos, p => Assert.False(p.Graba));

        var camino = catalogo.Caminos["Imputacion"];
        Assert.True(ZonaQueGraba.CorreConSoloRepetibles(camino, catalogo, repetible: false));
    }

    [Fact]
    public void SinMarcasSigueValiendoRepetibleYTramosQueNoGraban()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Viejo.camino.json", """
            { "camino": "Viejo", "tramosQueNoGraban": ["pantalla"],
              "datos": { "hasta": { "tipo": "opcion", "valores": ["pantalla", "item"] } },
              "pasos": [ { "navegar": "/x" }, { "hasta": "pantalla" }, { "clic": { "texto": "Item" } }, { "hasta": "item" } ] }
            """);
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        var camino = catalogo.Caminos["Viejo"];

        Assert.False(ZonaQueGraba.TieneMarcas(camino, catalogo));
        Assert.False(ZonaQueGraba.PuedeGrabar(camino, catalogo, "pantalla", repetible: false, porTramos: true));
        Assert.True(ZonaQueGraba.PuedeGrabar(camino, catalogo, "item", repetible: true, porTramos: true));
        Assert.True(ZonaQueGraba.PuedeGrabar(camino, catalogo, null, repetible: false, porTramos: false));
        Assert.False(ZonaQueGraba.PuedeGrabar(camino, catalogo, null, repetible: true, porTramos: false));
        Assert.False(ZonaQueGraba.CorreConSoloRepetibles(camino, catalogo, repetible: false));
        Assert.True(ZonaQueGraba.CorreConSoloRepetibles(camino, catalogo, repetible: true));
    }

    [Fact]
    public void FrenarAntesDeGrabarNoApruebaElHastaAlQueNoLlego()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Imputacion.camino.json", Camino);
        var caso = PruebasUI.Corrida.Caso.Leer(repo.Escribir(@"Casos\x\f1.json", """{ "camino": "Imputacion", "datos": { "hasta": "producto" } }"""));
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        var camino = catalogo.Caminos["Imputacion"];

        var frenado = ServicioDePruebas.ResultadosDeTramos(caso, camino, catalogo, ["pantalla"], "OK", null, "Frenó antes de grabar: da de alta la cabecera", frenoAntesDeGrabar: true);
        Assert.Equal(["pantalla"], frenado.Select(t => t.Hasta));

        var llego = ServicioDePruebas.ResultadosDeTramos(caso, camino, catalogo, ["pantalla", "item"], "OK", null, null);
        Assert.Equal(["pantalla", "item", "producto"], llego.Select(t => t.Hasta));
    }

    [Fact]
    public void PonerUnaMarcaNoCambiaLaHuellaDeLosTramos()
    {
        using var repo = new RepoDePrueba();
        var archivo = repo.Escribir(@"Caminos\Imputacion.camino.json", Camino);
        var con = CatalogoDeCaminos.Cargar(repo.Raiz);
        var item = Versiones.HuellaDelTramo(con.Caminos["Imputacion"], con, "item");

        File.WriteAllText(archivo, Camino.Replace("""{ "graba": "da de alta la cabecera" }, """, ""));
        var sin = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Equal(item, Versiones.HuellaDelTramo(sin.Caminos["Imputacion"], sin, "item"));
    }
}
