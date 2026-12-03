using System.Text;
using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;

/// <summary>«Crear rodeo» desde la falla: encontrar el paso que falló en el camino o sus bloques y agregarle el siDefecto sin tocar el resto.</summary>
public sealed class RodeosDeDefectosTest
{
    // Como ServicioFleteACobrarProducto: el paso con nombre en la misma línea, uno anunciado antes por un "paso" solo, un
    // nombre con dato y dos clics con el mismo nombre que sólo distingue el selector.
    private const string Camino = """
        {
          "camino": "Flete",
          "datos": { "tipoFlete": { "tipo": "texto" }, "servicio": { "tipo": "texto" } },
          // comentario: el lector los saltea
          "pasos": [
            { "navegar": "/flete" },
            { "si": "{tipoFlete}",
              "pasos": [
                { "paso": "Elegir el Tipo Flete", "elegir": { "css": ".e-ddl", "conTexto": "Tipo Flete" }, "valor": "{tipoFlete}" },
                { "esperar": "quieto" }
              ]
            },
            { "paso": "Aceptar el ítem" },
            { "clic": { "rol": "button", "nombre": "Aceptar" } },
            { "clic": { "rol": "button", "nombre": "Cerrar" } },
            { "paso": "Elegir el servicio {servicio}", "usar": "Comun/ElegirServicio", "con": { "servicio": "{servicio}" } }
          ]
        }
        """;

    private const string Bloque = """
        { "bloque": "Comun/ElegirServicio", "datos": { "servicio": { "tipo": "texto", "obligatorio": true } },
          "pasos": [ { "elegir": { "css": ".servicio" }, "valor": "{servicio}" } ] }
        """;

    private static (RepoDePrueba Repo, string Camino, string Bloque, CatalogoDeCaminos Catalogo) Armar()
    {
        var repo = new RepoDePrueba();
        var camino = repo.Escribir(@"Caminos\OC\Flete\Flete.camino.json", Camino);
        var bloque = repo.Escribir(@"Bloques\Comun\ElegirServicio.bloque.json", Bloque);
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Empty(catalogo.Errores);
        return (repo, camino, bloque, catalogo);
    }

    [Fact]
    public void EncuentraElPasoQueFallóPorNombreAccionYSelector()
    {
        var (repo, camino, bloque, catalogo) = Armar();
        using var _ = repo;

        var tipo = Assert.Single(RodeosDeDefectos.Buscar(catalogo, "Flete", "Elegir el Tipo Flete", "elegir", null));
        Assert.Equal(camino, tipo.Archivo);
        Assert.Equal(new object[] { "pasos", 1, "pasos", 0 }, tipo.Ruta);

        // Dos clics bajo "Aceptar el ítem": el selector del registro (ya resuelto) dice cuál.
        Assert.Equal(2, RodeosDeDefectos.Buscar(catalogo, "Flete", "Aceptar el ítem", "clic", null).Count);
        var cerrar = Assert.Single(RodeosDeDefectos.Buscar(catalogo, "Flete", "Aceptar el ítem", "clic", JsonNode.Parse("""{ "rol": "button", "nombre": "Cerrar" }""")));
        Assert.Equal(new object[] { "pasos", 4 }, cerrar.Ruta);

        // El nombre con dato y el paso dentro del bloque que usa.
        var servicio = Assert.Single(RodeosDeDefectos.Buscar(catalogo, "Flete", "Elegir el servicio Flete Corto", "elegir", null));
        Assert.Equal(bloque, servicio.Archivo);
        Assert.Equal(new object[] { "pasos", 0 }, servicio.Ruta);

        Assert.Empty(RodeosDeDefectos.Buscar(catalogo, "Flete", "Otro paso", "elegir", null));
        Assert.Empty(RodeosDeDefectos.Buscar(catalogo, "NoExiste", "Elegir el Tipo Flete", "elegir", null));
    }

    [Fact]
    public void AgregaElRodeoSinTocarElRestoDelArchivoYElCaminoValida()
    {
        var (repo, camino, _, catalogo) = Armar();
        using var _r = repo;
        var antes = File.ReadAllText(camino);
        var paso = Assert.Single(RodeosDeDefectos.Buscar(catalogo, "Flete", "Elegir el Tipo Flete", "elegir", null));

        var original = RodeosDeDefectos.Escribir(paso, "DI-020", """{"posicion":1}""");

        Assert.Equal(antes, Encoding.UTF8.GetString(original));
        var despues = File.ReadAllText(camino);
        const string linea = """{ "paso": "Elegir el Tipo Flete", "elegir": { "css": ".e-ddl", "conTexto": "Tipo Flete" }, "valor": "{tipoFlete}", "siDefecto": { "DI-020": { "posicion": 1 } } },""";
        Assert.Contains(linea, despues);
        Assert.Equal(antes, despues.Replace(""", "siDefecto": { "DI-020": { "posicion": 1 } }""", ""));
        Assert.Contains("// comentario", despues);

        var recargado = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Empty(recargado.Errores);
        var conRodeo = Assert.Single(RodeosDeDefectos.Buscar(recargado, "Flete", "Elegir el Tipo Flete", "elegir", null));
        Assert.Equal(new[] { "DI-020" }, conRodeo.Rodeos);

        // Un segundo defecto va adentro del mismo siDefecto; el mismo defecto otra vez, no.
        RodeosDeDefectos.Escribir(conRodeo, "DI-021", "[]");
        Assert.Contains("""siDefecto": { "DI-020": { "posicion": 1 }, "DI-021": [] } }""", File.ReadAllText(camino));
        Assert.Empty(CatalogoDeCaminos.Cargar(repo.Raiz).Errores);
        Assert.Throws<InvalidOperationException>(() => RodeosDeDefectos.Escribir(conRodeo, "DI-020", "[]"));
    }

    [Fact]
    public void ConservaElBomYRechazaUnRodeoQueNoEsObjetoNiLista()
    {
        var (repo, camino, _, catalogo) = Armar();
        using var _r = repo;
        File.WriteAllBytes(camino, [0xEF, 0xBB, 0xBF, .. File.ReadAllBytes(camino)]);
        var paso = Assert.Single(RodeosDeDefectos.Buscar(catalogo, "Flete", "Aceptar el ítem", "clic", JsonNode.Parse("""{ "rol": "button", "nombre": "Aceptar" }""")));

        Assert.Throws<InvalidOperationException>(() => RodeosDeDefectos.Escribir(paso, "DI-020", "1"));
        Assert.Throws<InvalidOperationException>(() => RodeosDeDefectos.Escribir(paso, "DI-020", "{ no es json"));
        Assert.Throws<InvalidOperationException>(() => RodeosDeDefectos.Escribir(paso, "020", "[]"));

        RodeosDeDefectos.Escribir(paso, "DI-020", """{ "forzar": true }""");
        var bytes = File.ReadAllBytes(camino);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Contains("""{ "clic": { "rol": "button", "nombre": "Aceptar" }, "siDefecto": { "DI-020": { "forzar": true } } },""", Encoding.UTF8.GetString(bytes));
        Assert.Empty(CatalogoDeCaminos.Cargar(repo.Raiz).Errores);
    }

    [Theory]
    [InlineData("elegir", "El combo {…} no tiene la opción «<Todos>». Muestra: …", """{ "posicion": 1 }""")]
    [InlineData("clic", "El elemento … otro elemento recibe el clic: <aside>", """{ "forzar": true }""")]
    [InlineData("clic", "no apareció", "[]")]
    [InlineData("verificar", null, "[]")]
    public void ProponeUnRodeoSegunLaAccionYLaFalla(string accion, string? motivo, string rodeo) =>
        Assert.Equal(rodeo, RodeosDeDefectos.Propuesta(accion, motivo));

    [Theory]
    [InlineData("Elegir el Tipo Flete (rodeo de DI-020)", "Elegir el Tipo Flete")]
    [InlineData("Elegir el Tipo Flete", "Elegir el Tipo Flete")]
    [InlineData("Ver (rodeo de DI-020) y seguir", "Ver (rodeo de DI-020) y seguir")]
    public void SiFallóElRodeoMismoBuscaElPasoDeAntes(string delRegistro, string delCamino) =>
        Assert.Equal(delCamino, RodeosDeDefectos.NombreDelPaso(delRegistro));

    [Fact]
    public void ElJsonCompactoTieneLaFormaDeLosCaminos() =>
        Assert.Equal("""[ { "tecla": "Escape" }, { "clic": { "texto": "Seguir «ya»" }, "forzar": true }, [] ]""",
            RodeosDeDefectos.Compacto(JsonNode.Parse("""[{"tecla":"Escape"},{"clic":{"texto":"Seguir «ya»"},"forzar":true},[]]""")));
}
