using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;

/// <summary>
/// La carpeta de pruebas al lado de AlgoritmoDevTools (.pruebas-ui): sus caminos y bloques cargan sin errores
/// y cada caso valida contra los datos de su camino. Si el repo no está clonado, la prueba no tiene qué revisar.
/// </summary>
public sealed class RepoDePruebasRealTest
{
    private static string? Raiz()
    {
        for (var carpeta = new DirectoryInfo(AppContext.BaseDirectory); carpeta is not null; carpeta = carpeta.Parent)
        {
            var candidato = Path.Combine(carpeta.FullName, ".pruebas-ui");
            if (Directory.Exists(Path.Combine(candidato, "Caminos")))
            {
                return candidato;
            }
        }
        return null;
    }

    [Fact]
    public void CaminosBloquesYCasosValidan()
    {
        if (Raiz() is not { } raiz)
        {
            return;
        }
        var catalogo = CatalogoDeCaminos.Cargar(raiz);
        Assert.True(catalogo.Errores.Count == 0, string.Join(Environment.NewLine, catalogo.Errores.Select(e => e.Message)));

        var problemas = BuscadorDeCasos.Todos(Path.Combine(raiz, "Casos"))
            .Select(a => (Caso: Path.GetFileName(a), Problemas: ValidadorDeCaso.Validar(Caso.Leer(a), catalogo)))
            .Where(c => c.Problemas.Count > 0)
            .Select(c => $"{c.Caso}: {string.Join("; ", c.Problemas)}")
            .ToList();
        Assert.True(problemas.Count == 0, string.Join(Environment.NewLine, problemas));
        Assert.Empty(BuscadorDeCasos.Repetidos(Path.Combine(raiz, "Casos")));
    }

    [Fact]
    public void ElPlanDeBaseCorreTodoEnUnaOlaPorqueNoGraba()
    {
        if (Raiz() is not { } raiz)
        {
            return;
        }
        var casos = BuscadorDeCasos.Buscar(Path.Combine(raiz, "Casos"), ["Base"]);
        var plan = Plan.Armar(casos, CatalogoDeCaminos.Cargar(raiz));
        Assert.Equal(8, plan.Pasos.Count);
        Assert.All(plan.Pasos, p => Assert.Null(p.Problema));
    }
}
