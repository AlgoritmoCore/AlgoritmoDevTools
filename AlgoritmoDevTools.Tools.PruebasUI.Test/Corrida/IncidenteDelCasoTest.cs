using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;

/// <summary>De qué carpetas de .planes salen los .sql de un caso: la de su carpeta _items\NRO, o las de sus items.</summary>
public sealed class IncidenteDelCasoTest : IDisposable
{
    private readonly string _raiz = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pruebasui-incidente", Guid.NewGuid().ToString("N"))).FullName;

    private string Planes => Path.Combine(_raiz, ".planes");

    private string Plan(string nombre) => Directory.CreateDirectory(Path.Combine(Planes, nombre)).FullName;

    private Caso CasoEn(string carpeta, params string[] items) => new()
    {
        Nombre = "caso",
        Archivo = Path.Combine(_raiz, ".pruebas-ui", "Casos", carpeta, "caso.json"),
        Camino = "Dominio/Pantalla",
        Items = items,
    };

    [Fact]
    public void ElCasoDeLaCarpetaDelItemUsaEseIncidente()
    {
        var plan = Plan("USER1 - Una US");
        Plan("USER10 - Otra US");
        Plan("BUG2 - Un bug");

        var carpetas = IncidenteDelCaso.Carpetas(CasoEn(@"_items\USER1", "USER1", "BUG2"), Planes);

        Assert.Equal([plan], carpetas);
    }

    [Fact]
    public void FueraDeItemsUsaLosItemsDelCaso()
    {
        var us = Plan("USER1 - Una US");
        var bug = Plan("BUG2 - Un bug");

        var carpetas = IncidenteDelCaso.Carpetas(CasoEn("Regresion", "BUG2", "USER1"), Planes);

        Assert.Equal([bug, us], carpetas);
    }

    [Fact]
    public void UnNumeroSinCarpetaNoDevuelveNada()
    {
        Plan("USER10 - Otra US");

        Assert.Empty(IncidenteDelCaso.Carpetas(CasoEn(@"_items\USER1"), Planes));
        Assert.Empty(IncidenteDelCaso.Carpetas(CasoEn("Regresion"), Planes));
        Assert.Empty(IncidenteDelCaso.Carpetas(CasoEn(@"_items\USER1"), Path.Combine(_raiz, "no-existe")));
    }

    [Fact]
    public void UnNumeroConDosCarpetasDevuelveLasDos()
    {
        var primera = Plan("BUG3 - Empresa de transporte");
        var segunda = Plan("BUG3 - Habilitar campos");

        var carpetas = IncidenteDelCaso.Carpetas(CasoEn(@"_items\BUG3"), Planes);

        Assert.Equal([primera, segunda], carpetas);
    }

    [Fact]
    public void LosPlanesSonRelativosAlRepoDePruebasYSalenDePruebasJson()
    {
        var repo = Directory.CreateDirectory(Path.Combine(_raiz, ".pruebas-ui")).FullName;

        Assert.Equal(Path.Combine(_raiz, ".planes"), ConfiguracionDePruebas.Cargar(repo).CarpetaDePlanes);

        File.WriteAllText(Path.Combine(repo, "pruebas.json"), "{ \"planes\": \"..\\\\otros-planes\" }");
        Assert.Equal(Path.Combine(_raiz, "otros-planes"), ConfiguracionDePruebas.Cargar(repo).CarpetaDePlanes);
    }

    public void Dispose()
    {
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { }
    }
}
