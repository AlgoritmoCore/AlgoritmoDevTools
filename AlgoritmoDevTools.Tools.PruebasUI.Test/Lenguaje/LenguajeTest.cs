using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;

/// <summary>Un repo de pruebas de mentira en una carpeta temporal, con los archivos que pida cada prueba.</summary>
internal sealed class RepoDePrueba : IDisposable
{
    public string Raiz { get; } = Path.Combine(Path.GetTempPath(), "pruebasui-repo", Guid.NewGuid().ToString("N"));

    public string Escribir(string relativo, string contenido)
    {
        var ruta = Path.Combine(Raiz, relativo);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, contenido);
        return ruta;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Raiz, true);
        }
        catch (IOException)
        {
        }
    }
}

public sealed class PlantillasTest
{
    [Fact]
    public void ReemplazaDatosCamposFechasYCorrida()
    {
        var ambito = new Ambito { Corrida = "c1", Hoy = new DateTime(2026, 12, 1) };
        ambito.Definir("cuenta", "El Tejar");
        ambito.Definir("item", JsonNode.Parse("""{ "producto": "Glifosato", "cantidad": 12.5 }"""));

        Assert.Equal("El Tejar · Glifosato · 12,5 · 04/12/2026 · 30/11/2026 · UI c1",
            Plantillas.Texto("{cuenta} · {item.producto} · {item.cantidad} · {hoy+3} · {hoy-1} · UI {corrida}", ambito));
    }

    [Fact]
    public void UnTextoQueEsSoloLaVariableTomaElValorTalCual()
    {
        var ambito = new Ambito();
        ambito.Definir("items", JsonNode.Parse("""[1, 2]"""));
        ambito.Definir("desdeTramite", true);

        Assert.IsType<JsonArray>(Plantillas.Resolver(JsonValue.Create("{items}"), ambito));
        Assert.True(Plantillas.EsVerdadero(Plantillas.Resolver(JsonValue.Create("{desdeTramite}"), ambito)));
    }

    [Fact]
    public void UnDatoQueFaltaEsError()
    {
        var error = Assert.Throws<DatoFaltante>(() => Plantillas.Texto("{cuetna}", new Ambito()));
        Assert.Equal("cuetna", error.Ruta);
    }

    [Fact]
    public void LasReferenciasNoIncluyenLasIncorporadas()
    {
        var nodo = JsonNode.Parse("""{ "a": "{cuenta} {hoy+2} {corrida} {esperado.x}", "b": ["{item.producto}"] }""");
        Assert.Equal(["cuenta", "item.producto"], Plantillas.Referencias(nodo).ToArray());
    }
}

public sealed class CatalogoYValidadorTest
{
    private const string CaminoCvt = """
        {
          // Comentarios y coma final permitidos.
          "motor": 1,
          "camino": "OperacionCVT",
          "efectos": { "lee": ["cvt"], "escribe": ["cvt"] },
          "datos": {
            "cuenta": { "tipo": "texto", "obligatorio": true },
            "desdeTramite": { "tipo": "siNo", "porDefecto": false },
            "pendiente": { "tipo": "texto", "requiereSi": "desdeTramite" },
            "items": { "tipo": "lista", "de": { "producto": { "tipo": "texto", "obligatorio": true }, "cantidad": { "tipo": "numero" } } },
            "hasta": { "tipo": "opcion", "valores": ["cabecera", "items"] },
          },
          "pasos": [
            { "usar": "CVT/ElegirCuenta", "con": { "cuenta": "{cuenta}" } },
            { "hasta": "cabecera" },
            { "si": "{desdeTramite}", "pasos": [ { "tipear": { "etiqueta": "Pendiente" }, "valor": "{pendiente}" } ] },
            { "repetir": "{items}", "como": "item", "pasos": [ { "elegir": { "etiqueta": "Producto" }, "valor": "{item.producto}" } ] },
            { "hasta": "items" },
          ],
        }
        """;

    private const string BloqueCuenta = """
        { "bloque": "CVT/ElegirCuenta", "datos": { "cuenta": { "tipo": "texto", "obligatorio": true } },
          "pasos": [ { "buscar": { "etiqueta": "Cuenta" }, "valor": "{cuenta}" } ] }
        """;

    private static (CatalogoDeCaminos Catalogo, RepoDePrueba Repo) Cargar(params (string Ruta, string Contenido)[] archivos)
    {
        var repo = new RepoDePrueba();
        foreach (var (ruta, contenido) in archivos)
        {
            repo.Escribir(ruta, contenido);
        }
        return (CatalogoDeCaminos.Cargar(repo.Raiz), repo);
    }

    private static Caso Caso(RepoDePrueba repo, string json) => PruebasUI.Corrida.Caso.Leer(repo.Escribir(@"Casos\x\c1-caso.json", json));

    [Fact]
    public void CargaCaminoYBloqueYJuntaLosTramos()
    {
        var (catalogo, repo) = Cargar((@"Caminos\OC\CVT\OperacionCVT.camino.json", CaminoCvt), (@"Bloques\CVT\ElegirCuenta.bloque.json", BloqueCuenta));
        using (repo)
        {
            Assert.Empty(catalogo.Errores);
            Assert.Equal(["cabecera", "items"], catalogo.Caminos["OperacionCVT"].Tramos.Order());
        }
    }

    [Fact]
    public void UnCaminoQueUsaUnDatoSinDeclararloNoCarga()
    {
        var (catalogo, repo) = Cargar((@"Caminos\X.camino.json", """{ "camino": "X", "pasos": [ { "clic": { "texto": "{boton}" } } ] }"""));
        using (repo)
        {
            Assert.False(catalogo.Caminos.ContainsKey("X"));
            Assert.Contains("no declara \"boton\"", Assert.Single(catalogo.Errores).Message);
        }
    }

    [Fact]
    public void UnCampoDeLaListaSinDeclararNoCarga()
    {
        var camino = CaminoCvt.Replace("{item.producto}", "{item.prodcto}");
        var (catalogo, repo) = Cargar((@"Caminos\OC\CVT\OperacionCVT.camino.json", camino), (@"Bloques\CVT\ElegirCuenta.bloque.json", BloqueCuenta));
        using (repo)
        {
            Assert.Contains("no declara el campo \"prodcto\"", Assert.Single(catalogo.Errores).Message);
        }
    }

    [Fact]
    public void ElNombreTieneQueSerElDelArchivo()
    {
        var (catalogo, repo) = Cargar(
            (@"Caminos\OC\Remito.camino.json", """{ "camino": "OtroNombre", "pasos": [] }"""),
            (@"Bloques\CVT\Cuenta.bloque.json", """{ "bloque": "CVT/ElegirCuenta", "pasos": [] }"""));
        using (repo)
        {
            Assert.Equal(2, catalogo.Errores.Count);
            Assert.Contains(catalogo.Errores, e => e.Message.Contains("tendría que llamarse \"Remito\""));
            Assert.Contains(catalogo.Errores, e => e.Message.Contains("tendría que llamarse \"CVT/Cuenta\""));
        }
    }

    [Fact]
    public void UnJsonMalFormadoDiceArchivoYLinea()
    {
        var (catalogo, repo) = Cargar((@"Caminos\Roto.camino.json", "{\n  \"camino\": \"Roto\",\n  \"pasos\": [ { \"clic\" } ]\n}"));
        using (repo)
        {
            var error = Assert.Single(catalogo.Errores);
            Assert.Equal(3, error.Linea);
            Assert.Contains("Roto.camino.json (línea 3)", error.Message);
        }
    }

    [Fact]
    public void UnCasoValidoNoTieneProblemas()
    {
        var (catalogo, repo) = Cargar((@"Caminos\OC\CVT\OperacionCVT.camino.json", CaminoCvt), (@"Bloques\CVT\ElegirCuenta.bloque.json", BloqueCuenta));
        using (repo)
        {
            var caso = Caso(repo, """{ "camino": "OperacionCVT", "datos": { "cuenta": "El Tejar", "items": [ { "producto": "Glifosato", "cantidad": 10 } ], "hasta": "items" } }""");
            Assert.Empty(ValidadorDeCaso.Validar(caso, catalogo));
        }
    }

    [Theory]
    [InlineData("""{ "camino": "OperacionCVT", "datos": { } }""", "falta el dato obligatorio \"cuenta\"")]
    [InlineData("""{ "camino": "OperacionCVT", "datos": { "cuenta": "x", "cuetna": "y" } }""", "trae el dato \"cuetna\"")]
    [InlineData("""{ "camino": "OperacionCVT", "datos": { "cuenta": "x", "hasta": "cabezera" } }""", "vale \"cabezera\"")]
    [InlineData("""{ "camino": "OperacionCVT", "datos": { "cuenta": "x", "desdeTramite": true } }""", "falta el dato obligatorio \"pendiente\"")]
    [InlineData("""{ "camino": "OperacionCVT", "datos": { "cuenta": "x", "items": [ { "cantidad": "diez" } ] } }""", "falta el dato obligatorio \"items[0].producto\"")]
    [InlineData("""{ "camino": "Otro", "datos": { } }""", "el camino \"Otro\" no existe")]
    public void UnCasoInvalidoNombraElProblema(string json, string esperado)
    {
        var (catalogo, repo) = Cargar((@"Caminos\OC\CVT\OperacionCVT.camino.json", CaminoCvt), (@"Bloques\CVT\ElegirCuenta.bloque.json", BloqueCuenta));
        using (repo)
        {
            Assert.Contains(ValidadorDeCaso.Validar(Caso(repo, json), catalogo), p => p.Contains(esperado));
        }
    }

    [Fact]
    public void UnCaminoDeUnMotorMasNuevoNoCorre()
    {
        var (catalogo, repo) = Cargar((@"Caminos\Nuevo.camino.json", """{ "motor": 2, "camino": "Nuevo", "pasos": [] }"""));
        using (repo)
        {
            var problema = Assert.Single(ValidadorDeCaso.Validar(Caso(repo, """{ "camino": "Nuevo" }"""), catalogo));
            Assert.Contains("motor 2", problema);
        }
    }

    [Fact]
    public void UnHastaQueElCaminoNoTieneFalla()
    {
        var sinOpcion = CaminoCvt.Replace("\"hasta\": { \"tipo\": \"opcion\", \"valores\": [\"cabecera\", \"items\"] },", "\"hasta\": { \"tipo\": \"texto\" },");
        var (catalogo, repo) = Cargar((@"Caminos\OC\CVT\OperacionCVT.camino.json", sinOpcion), (@"Bloques\CVT\ElegirCuenta.bloque.json", BloqueCuenta));
        using (repo)
        {
            Assert.Contains(ValidadorDeCaso.Validar(Caso(repo, """{ "camino": "OperacionCVT", "datos": { "cuenta": "x", "hasta": "grabar" } }"""), catalogo),
                p => p.Contains("no tiene ese tramo"));
        }
    }
}
