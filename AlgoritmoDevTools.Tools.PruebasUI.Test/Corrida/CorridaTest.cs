using System.Text;
using System.Text.Json;
using AlgoritmoDevTools.Core.Abstractions;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;
using Microsoft.Data.Sqlite;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;

internal sealed class AlmacenamientoTemporal : IToolStorage, IDisposable
{
    public string ToolId => "PruebasUI";
    public string DataFolder { get; } = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pruebasui-db", Guid.NewGuid().ToString("N"))).FullName;
    public string DatabasePath => Path.Combine(DataFolder, "data.db");

    public SqliteConnection OpenConnection()
    {
        var conexion = new SqliteConnection($"Data Source={DatabasePath};Pooling=False");
        conexion.Open();
        return conexion;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(DataFolder, true);
        }
        catch (IOException)
        {
        }
    }
}

public sealed class PlanYBuscadorTest
{
    private const string Camino = """
        { "camino": "OperacionCVT",
          "efectos": { "lee": ["producto:{items.producto}"], "escribe": ["cvt", "producto:{items.producto}"] },
          "datos": { "items": { "tipo": "lista", "de": { "producto": { "tipo": "texto" } } }, "hasta": { "tipo": "texto" } },
          "pasos": [ { "hasta": "cabecera" } ] }
        """;

    private const string SoloLee = """
        { "camino": "Consulta", "efectos": { "lee": ["producto:{producto}"] }, "datos": { "producto": { "tipo": "texto" } }, "pasos": [] }
        """;

    [Fact]
    public void LosEfectosDeUnaListaDanUnaClavePorElemento()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\OperacionCVT.camino.json", Camino);
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        var caso = Caso.Leer(repo.Escribir(@"Casos\a.json", """{ "camino": "OperacionCVT", "datos": { "items": [ { "producto": "Glifosato" }, { "producto": "Urea" } ] } }"""));

        var efectos = Efectos.De(caso, catalogo.Caminos["OperacionCVT"]);

        Assert.Contains("producto:Glifosato", efectos.Lee);
        Assert.Contains("producto:Urea", efectos.Lee);
        Assert.Equal(["cvt", "producto:Glifosato", "producto:Urea"], efectos.Escribe);
    }

    [Fact]
    public void ElPlanPoneEnOlasLoQueChocaYJuntoLoQueNo()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\OperacionCVT.camino.json", Camino);
        repo.Escribir(@"Caminos\Consulta.camino.json", SoloLee);
        var a = repo.Escribir(@"Casos\X\a1-graba.json", """{ "camino": "OperacionCVT", "datos": { "items": [ { "producto": "Glifosato" } ] } }""");
        var b = repo.Escribir(@"Casos\X\a2-consulta-urea.json", """{ "camino": "Consulta", "datos": { "producto": "Urea" } }""");
        var c = repo.Escribir(@"Casos\X\a3-consulta-glifosato.json", """{ "camino": "Consulta", "datos": { "producto": "Glifosato" } }""");
        var d = repo.Escribir(@"Casos\X\a4-roto.json", """{ "camino": "NoExiste" }""");

        var plan = Plan.Armar([a, b, c, d], CatalogoDeCaminos.Cargar(repo.Raiz));

        Assert.Equal(1, plan.Pasos[0].Ola);
        Assert.Equal(1, plan.Pasos[1].Ola);
        Assert.Equal(2, plan.Pasos[2].Ola);
        Assert.Equal("producto:Glifosato", plan.Pasos[2].Detras!.Value.Motivo);
        Assert.NotNull(plan.Pasos[3].Problema);
        Assert.True(plan.Pasos[3].Efectos.EsExclusivo);
    }

    [Fact]
    public void BuscaPorItemCarpetaNombreYTodosSinLasDeGuionBajo()
    {
        using var repo = new RepoDePrueba();
        var casos = Path.Combine(repo.Raiz, "Casos");
        var regresion = repo.Escribir(@"Casos\OC\LogisticaDeInsumos\Flete\b1-flete.json", """{ "items": ["USER#200177"] }""");
        var delItem = repo.Escribir(@"Casos\_items\USER200177\a1-cabecera.json", "{}");
        var otro = repo.Escribir(@"Casos\OC\OperacionesCVT\Base\v1-pvi.json", "{}");
        repo.Escribir(@"Casos\_plantilla.json", "{}");

        Assert.Equal([delItem, regresion], BuscadorDeCasos.Buscar(casos, ["USER200177"]));
        Assert.Equal([otro], BuscadorDeCasos.Buscar(casos, ["Base"]));
        Assert.Equal([regresion, otro], BuscadorDeCasos.Buscar(casos, ["todos"]));
        Assert.Equal([otro], BuscadorDeCasos.Buscar(casos, ["pvi"]));
    }
}

public sealed class RepositorioYSesionTest
{
    [Fact]
    public void ElHistorialDiceQueCambioDesdeElUltimoOkYExportaJsonl()
    {
        using var almacenamiento = new AlmacenamientoTemporal();
        var repositorio = new RepositorioDePruebas(almacenamiento);
        repositorio.EmpezarCorrida(new CorridaGuardada("c1", DateTime.Now.AddHours(-1), null, "Base", "master@aaa", "master@bbb", "master@ccc", "Edg/158"));
        repositorio.Anotar(new ResultadoDeCaso("c1", "v1-pvi", @"OC\Base", null, "OperacionCVT", "CP-01", "OK", null, null, 12, null, "h1", "k1", Fecha: DateTime.UtcNow.AddHours(-1)));
        repositorio.EmpezarCorrida(new CorridaGuardada("c2", DateTime.Now, null, "Base", "BUG1@ddd", "master@bbb", "master@ccc", "Edg/158"));
        var falla = new ResultadoDeCaso("c2", "v1-pvi", @"OC\Base", null, "OperacionCVT", "CP-01", "FALLO", "Elegir cuenta", "no apareció", 30, null, "h2", "k1");
        repositorio.Anotar(falla);

        var cambios = repositorio.DesdeElUltimoOk(falla);
        Assert.Contains("ui (master@aaa → BUG1@ddd)", cambios);
        Assert.Contains("el camino o sus bloques", cambios);
        Assert.DoesNotContain("el caso", cambios);
        Assert.Equal("FALLO", repositorio.UltimosResultados()["v1-pvi"].Resultado);

        var archivo = Path.Combine(almacenamiento.DataFolder, "historial.jsonl");
        Assert.Equal(2, repositorio.ExportarJsonl(archivo));
        using var linea = JsonDocument.Parse(File.ReadAllLines(archivo)[1]);
        Assert.Equal("FALLÓ", linea.RootElement.GetProperty("resultado").GetString());
        Assert.Equal("devtools", linea.RootElement.GetProperty("herramienta").GetString());
        Assert.Equal("BUG1@ddd", linea.RootElement.GetProperty("codigo").GetProperty("ui").GetString());
    }

    [Fact]
    public void LaSesionQuedaCifradaYSeLeeDeVuelta()
    {
        using var almacenamiento = new AlmacenamientoTemporal();
        var repositorio = new RepositorioDePruebas(almacenamiento);
        var sesion = new SesionDePruebas(repositorio);
        var cookies = JsonDocument.Parse("""[ { "name": "__Host-SoftCereal", "value": "secreto", "domain": "localhost", "path": "/", "secure": true, "expires": -1 } ]""").RootElement;

        sesion.Guardar("http://localhost:5190", cookies, [["empresa", "1"]], DateTime.UtcNow.AddHours(2));

        var crudo = repositorio.Sesion("http://localhost:5190")!.Value.Cifrado;
        Assert.DoesNotContain("__Host-SoftCereal", Encoding.UTF8.GetString(crudo));
        Assert.DoesNotContain("secreto", Encoding.UTF8.GetString(crudo));
        var leida = sesion.Leer("http://localhost:5190")!;
        Assert.Equal("secreto", leida.Cookies[0].GetProperty("value").GetString());
        Assert.Equal("1", leida.LocalStorage[0][1]);
        Assert.Equal("http://localhost:5190", leida.Origen);
        Assert.Null(sesion.Leer("http://localhost:9999"));
    }

    [Fact]
    public void ElLocalStorageSeReponeEnElOrigenDondeQuedoLaAppYNoEnElDeUrlBase()
    {
        using var almacenamiento = new AlmacenamientoTemporal();
        var sesion = new SesionDePruebas(new RepositorioDePruebas(almacenamiento));
        var cookies = JsonDocument.Parse("[]").RootElement;

        // El front redirige http://localhost:5190 a https://localhost:5590: el localStorage se leyó allá.
        sesion.Guardar("http://localhost:5190", cookies, [["empresa", "1"]], DateTime.UtcNow.AddHours(2), "https://localhost:5590");

        var leida = sesion.Leer("http://localhost:5190")!;
        Assert.Equal("https://localhost:5590", SesionDePruebas.OrigenDeLaApp("http://localhost:5190", leida));
        var script = SesionDePruebas.ScriptDeLocalStorage("http://localhost:5190", leida);
        Assert.Contains("\"https://localhost:5590\"", script);
        Assert.DoesNotContain("\"http://localhost:5190\"", script);
    }

    [Fact]
    public void LasCredencialesQuedanCifradasYUnFalloCortaLosReintentos()
    {
        using var almacenamiento = new AlmacenamientoTemporal();
        var repositorio = new RepositorioDePruebas(almacenamiento);
        var sesion = new SesionDePruebas(repositorio);
        const string url = "http://localhost:5190";

        sesion.GuardarCredenciales(url, new Credenciales("usuario.prueba", "clave-secreta-123", "Grupo 1"));

        var crudo = System.Text.Encoding.UTF8.GetString(repositorio.Credenciales(url)!.Value.Cifrado);
        Assert.DoesNotContain("clave-secreta-123", crudo);
        Assert.DoesNotContain("usuario.prueba", crudo);
        Assert.Equal("clave-secreta-123", sesion.LeerCredenciales(url)!.Clave);
        Assert.True(sesion.PuedeEntrarSolo(url));

        // Un intento fallido corta los automáticos: el login bloquea el usuario después de varios.
        sesion.MarcarCredencialesFallidas(url);
        Assert.False(sesion.PuedeEntrarSolo(url));
        Assert.True(sesion.CredencialesFallaron(url));

        // Guardarlas de nuevo habilita otro intento.
        sesion.GuardarCredenciales(url, new Credenciales("usuario.prueba", "otra-clave", "Grupo 1"));
        Assert.True(sesion.PuedeEntrarSolo(url));
        Assert.Null(sesion.LeerCredenciales("http://localhost:9999"));
    }

    [Fact]
    public void UnaSesionVencidaSeBorra()
    {
        using var almacenamiento = new AlmacenamientoTemporal();
        var repositorio = new RepositorioDePruebas(almacenamiento);
        var sesion = new SesionDePruebas(repositorio);
        sesion.Guardar("http://localhost:5190", JsonDocument.Parse("[]").RootElement, [], DateTime.UtcNow.AddMinutes(-1));

        Assert.Null(sesion.Leer("http://localhost:5190"));
        Assert.Null(repositorio.Sesion("http://localhost:5190"));
    }
}
