using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;

/// <summary>Correr por tramos: el orden, la huella de cada tramo, el hasta pedido, si graba y qué tramo se habilita.</summary>
public sealed class TramosTest
{
    private const string Camino = """
        { "camino": "Imputacion",
          "tramosQueNoGraban": ["pantalla", "jerarquia"],
          "datos": { "hasta": { "tipo": "opcion", "valores": ["pantalla", "jerarquia", "item", "producto"] } },
          "pasos": [
            { "navegar": "/imputacion" },
            { "hasta": "pantalla" },
            { "clic": { "texto": "Nuevo" } },
            { "hasta": "jerarquia" },
            { "clic": { "texto": "Item" } },
            { "hasta": "item" },
            { "clic": { "texto": "Producto" } },
            { "hasta": "producto" },
            { "clic": { "texto": "Aceptar" } } ] }
        """;

    private const string CasoF1 = """{ "camino": "Imputacion", "repetible": true, "datos": { "hasta": "pantalla" } }""";

    [Fact]
    public void LosTramosQuedanEnElOrdenDelCamino()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Imputacion.camino.json", Camino);
        var camino = CatalogoDeCaminos.Cargar(repo.Raiz).Caminos["Imputacion"];
        Assert.Equal(["pantalla", "jerarquia", "item", "producto"], camino.TramosEnOrden);
    }

    [Fact]
    public void CorregirUnPasoPosteriorNoCambiaLaHuellaDeLosTramosAnteriores()
    {
        using var repo = new RepoDePrueba();
        var archivo = repo.Escribir(@"Caminos\Imputacion.camino.json", Camino);
        var antes = CatalogoDeCaminos.Cargar(repo.Raiz);
        var pantalla = Versiones.HuellaDelTramo(antes.Caminos["Imputacion"], antes, "pantalla");
        var item = Versiones.HuellaDelTramo(antes.Caminos["Imputacion"], antes, "item");

        File.WriteAllText(archivo, Camino.Replace("\"Producto\"", "\"Producto de la rama\""));
        var despues = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Equal(pantalla, Versiones.HuellaDelTramo(despues.Caminos["Imputacion"], despues, "pantalla"));
        Assert.Equal(item, Versiones.HuellaDelTramo(despues.Caminos["Imputacion"], despues, "item"));

        File.WriteAllText(archivo, Camino.Replace("\"Nuevo\"", "\"Nueva\""));
        var otra = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Equal(pantalla, Versiones.HuellaDelTramo(otra.Caminos["Imputacion"], otra, "pantalla"));
        Assert.NotEqual(item, Versiones.HuellaDelTramo(otra.Caminos["Imputacion"], otra, "item"));
    }

    [Fact]
    public void ElTramoPedidoReemplazaElHastaDelArchivoYDiceSiGraba()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Imputacion.camino.json", Camino);
        var caso = repo.Escribir(@"Casos\x\f1.json", CasoF1);
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);

        var tal = Plan.Armar([caso], catalogo).Pasos[0];
        var jerarquia = Plan.Armar([caso], catalogo, new TramoPedido("jerarquia")).Pasos[0];
        var item = Plan.Armar([caso], catalogo, new TramoPedido("item")).Pasos[0];
        var entero = Plan.Armar([caso], catalogo, new TramoPedido(null)).Pasos[0];

        Assert.Equal("pantalla", tal.Caso!.Hasta);
        Assert.False(tal.Graba);
        Assert.Equal("jerarquia", jerarquia.Caso!.Hasta);
        Assert.False(jerarquia.Graba);
        Assert.Equal("item", item.Caso!.Hasta);
        Assert.True(item.Graba);
        Assert.Null(entero.Caso!.Hasta);
        Assert.True(entero.Graba);
        Assert.Contains("\"pantalla\"", File.ReadAllText(caso));
    }

    [Fact]
    public void UnTramoSeHabilitaCuandoElAnteriorPasaYCambiarSusPasosLoDesaprueba()
    {
        using var repo = new RepoDePrueba();
        var archivoCamino = repo.Escribir(@"Caminos\Imputacion.camino.json", Camino);
        var caso = repo.Escribir(@"Casos\x\f1.json", CasoF1);
        using var almacenamiento = new AlmacenamientoTemporal();
        var repositorio = new RepositorioDePruebas(almacenamiento);
        var servicio = new ServicioDePruebas(repositorio) { CarpetaDelRepo = repo.Raiz };
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        var camino = catalogo.Caminos["Imputacion"];

        void Anotar(string corrida, string? hasta, string resultado, DateTime fecha) => repositorio.AnotarTramos(corrida, "f1",
            [new ResultadoDeTramo(hasta, resultado, Versiones.HuellaDelTramo(camino, catalogo, hasta), fecha, null, null, corrida)]);

        var tramos = servicio.TramosDelCaso(caso);
        Assert.Equal([1, 2, 3, 4, 5], tramos.Select(t => t.Numero));
        Assert.Equal(["pantalla", "jerarquia", "item", "producto", null], tramos.Select(t => t.Hasta));
        Assert.Equal([true, false, false, false, false], tramos.Select(t => t.Habilitado));
        Assert.Equal([false, false, true, true, true], tramos.Select(t => t.Graba));

        Anotar("c1", "pantalla", "OK", new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc));
        Anotar("c2", "jerarquia", "FALLO", new DateTime(2026, 12, 2, 10, 5, 0, DateTimeKind.Utc));
        tramos = servicio.TramosDelCaso(caso);
        Assert.Equal(EstadoDelTramo.Aprobado, tramos[0].Estado);
        Assert.Equal(EstadoDelTramo.Fallo, tramos[1].Estado);
        Assert.Equal([true, true, false, false, false], tramos.Select(t => t.Habilitado));

        Anotar("c3", "jerarquia", "OK", new DateTime(2026, 12, 2, 10, 10, 0, DateTimeKind.Utc));
        Assert.Equal([true, true, true, false, false], servicio.TramosDelCaso(caso).Select(t => t.Habilitado));

        // Corregir un paso de la jerarquía desaprueba ese tramo pero no la pantalla.
        File.WriteAllText(archivoCamino, Camino.Replace("\"Nuevo\"", "\"Nueva\""));
        tramos = servicio.TramosDelCaso(caso);
        Assert.Equal(EstadoDelTramo.Aprobado, tramos[0].Estado);
        Assert.Equal(EstadoDelTramo.Cambio, tramos[1].Estado);
        Assert.Equal([true, true, false, false, false], tramos.Select(t => t.Habilitado));
    }

    [Fact]
    public void UnaFallaPosteriorNoLeSacaLaAprobacionAlTramo()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Imputacion.camino.json", Camino);
        var caso = repo.Escribir(@"Casos\x\f1.json", CasoF1);
        using var almacenamiento = new AlmacenamientoTemporal();
        var repositorio = new RepositorioDePruebas(almacenamiento);
        var servicio = new ServicioDePruebas(repositorio) { CarpetaDelRepo = repo.Raiz };
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        var camino = catalogo.Caminos["Imputacion"];
        void Anotar(string corrida, string resultado, int minuto) => repositorio.AnotarTramos(corrida, "f1",
            [new ResultadoDeTramo("pantalla", resultado, Versiones.HuellaDelTramo(camino, catalogo, "pantalla"), new DateTime(2026, 12, 2, 10, minuto, 0, DateTimeKind.Utc), "Esperar el espacio de trabajo", "la app no arrancó", corrida)]);

        Anotar("c1", "OK", 0);
        Anotar("c2", "FALLO", 5);

        var pantalla = servicio.TramosDelCaso(caso)[0];
        Assert.Equal(EstadoDelTramo.Aprobado, pantalla.Estado);
        Assert.True(pantalla.FalloDespues);
        Assert.Equal("c1", pantalla.Aprobacion!.Corrida);
        Assert.Equal("c2", pantalla.Ultimo!.Corrida);
        Assert.True(servicio.TramosDelCaso(caso)[1].Habilitado);

        Anotar("c3", "OK", 10);
        Assert.False(servicio.TramosDelCaso(caso)[0].FalloDespues);
    }

    [Fact]
    public void UnaPasadaApruebaCadaMarcaQuePasoYLaFallaQuedaEnElTramoSiguiente()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Imputacion.camino.json", Camino);
        var caso = PruebasUI.Corrida.Caso.Leer(repo.Escribir(@"Casos\x\f1.json", CasoF1)).ConHasta(null);
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        var camino = catalogo.Caminos["Imputacion"];

        var ok = ServicioDePruebas.ResultadosDeTramos(caso, camino, catalogo, ["pantalla", "jerarquia", "item", "producto"], "OK", null, null);
        Assert.Equal(["pantalla", "jerarquia", "item", "producto", null], ok.Select(t => t.Hasta));
        Assert.All(ok, t => Assert.Equal("OK", t.Resultado));

        var falla = ServicioDePruebas.ResultadosDeTramos(caso, camino, catalogo, ["pantalla", "jerarquia"], "FALLO", "Elegir el ítem", "no apareció");
        Assert.Equal(["pantalla", "jerarquia", "item", null], falla.Select(t => t.Hasta));
        Assert.Equal(["OK", "OK", "FALLO", "FALLO"], falla.Select(t => t.Resultado));
        Assert.Equal("Elegir el ítem", falla[2].Paso);

        // Corriendo hasta "item" y fallando antes de la jerarquía: la falla queda en la jerarquía y en el propio "item".
        var hastaItem = ServicioDePruebas.ResultadosDeTramos(caso.ConHasta("item"), camino, catalogo, ["pantalla"], "FALLO", "x", "y");
        Assert.Equal(["pantalla", "jerarquia", "item"], hastaItem.Select(t => t.Hasta));
        Assert.Equal(["OK", "FALLO", "FALLO"], hastaItem.Select(t => t.Resultado));
    }

    [Fact]
    public void SeSigueDesdeUnaMarcaSoloSiSeLlegaSinMirarLaPantalla()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Bloques\Abrir.bloque.json", """{ "bloque": "Abrir", "pasos": [ { "navegar": "/x" }, { "hasta": "abierta" } ] }""");
        repo.Escribir(@"Caminos\Mixto.camino.json", """
            { "camino": "Mixto",
              "datos": { "hasta": { "tipo": "opcion", "valores": ["abierta", "arriba", "adentro"] } },
              "pasos": [
                { "usar": "Abrir" },
                { "hasta": "arriba" },
                { "si": { "visible": { "texto": "Nuevo" } }, "pasos": [ { "hasta": "adentro" } ] } ] }
            """);
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Empty(catalogo.Errores);
        var camino = catalogo.Caminos["Mixto"];
        Assert.True(Interprete.SePuedeSeguirDesde(camino, catalogo, "abierta"));
        Assert.True(Interprete.SePuedeSeguirDesde(camino, catalogo, "arriba"));
        Assert.False(Interprete.SePuedeSeguirDesde(camino, catalogo, "adentro"));
    }

    [Fact]
    public void UnCaminoSinTramosNoTieneLista()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Simple.camino.json", """{ "camino": "Simple", "pasos": [ { "navegar": "/x" } ] }""");
        var caso = repo.Escribir(@"Casos\x\s1.json", """{ "camino": "Simple" }""");
        using var almacenamiento = new AlmacenamientoTemporal();
        var servicio = new ServicioDePruebas(new RepositorioDePruebas(almacenamiento)) { CarpetaDelRepo = repo.Raiz };
        Assert.Empty(servicio.TramosDelCaso(caso));
    }
}
