using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Services;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;

/// <summary>La carpeta .pruebas-ui y las skills /caso-prueba y /ejecutar-prueba se crean si faltan, sin pisar lo que ya está.</summary>
public sealed class PreparadorDelRepoDePruebasTest : IDisposable
{
    private readonly string _repos = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pruebasui-repos", Guid.NewGuid().ToString("N"))).FullName;

    private string Raiz => Path.Combine(_repos, PreparadorDelRepoDePruebas.NombreDeLaCarpeta);

    [Fact]
    public void CreaLaEstructuraYLaSkillSiNoExisten()
    {
        var preparacion = PreparadorDelRepoDePruebas.Preparar(Raiz, _repos);

        foreach (var carpeta in new[] { "Caminos", "Bloques", "Casos", @"Casos\_items", "Defectos", "esquemas" })
        {
            Assert.True(Directory.Exists(Path.Combine(Raiz, carpeta)), carpeta);
        }
        foreach (var archivo in new[] { "pruebas.json", "README.md", @"Defectos\README.md", @"esquemas\camino.schema.json", @"esquemas\caso.schema.json", @"esquemas\selector.schema.json", @".vscode\settings.json" })
        {
            Assert.True(File.Exists(Path.Combine(Raiz, archivo)), archivo);
        }
        Assert.Contains("name: caso-prueba", File.ReadAllText(PreparadorDelRepoDePruebas.RutaDeLaSkill(_repos)));
        Assert.Contains("name: ejecutar-prueba", File.ReadAllText(PreparadorDelRepoDePruebas.RutaDeLaSkill(_repos, "ejecutar-prueba")));
        Assert.False(preparacion.SkillDesactualizada);
        Assert.Empty(CatalogoDeCaminos.Cargar(Raiz).Errores);
        Assert.Equal("https://localhost:5590", PruebasUI.Corrida.ConfiguracionDePruebas.Cargar(Raiz).UrlBase);
    }

    [Fact]
    public void NoPisaLoQueYaEstaYAvisaSiLaSkillEsOtra()
    {
        Directory.CreateDirectory(Raiz);
        File.WriteAllText(Path.Combine(Raiz, "pruebas.json"), "{ \"urlBase\": \"http://localhost:9999\" }");
        Directory.CreateDirectory(Path.GetDirectoryName(PreparadorDelRepoDePruebas.RutaDeLaSkill(_repos))!);
        File.WriteAllText(PreparadorDelRepoDePruebas.RutaDeLaSkill(_repos), "---\nname: caso-prueba\n---\nuna versión vieja");

        var preparacion = PreparadorDelRepoDePruebas.Preparar(Raiz, _repos);

        Assert.Contains("9999", File.ReadAllText(Path.Combine(Raiz, "pruebas.json")));
        Assert.True(preparacion.SkillDesactualizada);
        Assert.DoesNotContain(preparacion.Creados, c => c.EndsWith("SKILL.md"));

        PreparadorDelRepoDePruebas.ActualizarSkill(_repos);
        Assert.False(PreparadorDelRepoDePruebas.SkillDesactualizada(_repos));
        Assert.True(File.Exists(PreparadorDelRepoDePruebas.RutaDeLaSkill(_repos, "ejecutar-prueba")));
        Assert.Empty(PreparadorDelRepoDePruebas.Preparar(Raiz, _repos).Creados);
    }

    [Fact]
    public void NoPisaUnaEjecutarPruebaEditadaAManoYLaMarcaDesactualizada()
    {
        var ejecutar = PreparadorDelRepoDePruebas.RutaDeLaSkill(_repos, "ejecutar-prueba");
        Directory.CreateDirectory(Path.GetDirectoryName(ejecutar)!);
        File.WriteAllText(ejecutar, "---\nname: ejecutar-prueba\n---\ncon un cambio mío");

        var preparacion = PreparadorDelRepoDePruebas.Preparar(Raiz, _repos);

        Assert.Contains("con un cambio mío", File.ReadAllText(ejecutar));
        Assert.True(preparacion.SkillDesactualizada);
        Assert.True(PreparadorDelRepoDePruebas.SkillDesactualizada(_repos, "ejecutar-prueba"));
        Assert.False(PreparadorDelRepoDePruebas.SkillDesactualizada(_repos, "caso-prueba"));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_repos, true);
        }
        catch (IOException)
        {
        }
    }
}
