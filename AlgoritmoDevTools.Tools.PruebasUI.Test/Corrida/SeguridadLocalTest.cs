using System.Text;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;

/// <summary>El catálogo de Seguridad del código contra el que trae incrustado el build que corre en Tye.</summary>
public sealed class SeguridadLocalTest : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "pruebasui-seguridad", Guid.NewGuid().ToString("N"));

    public SeguridadLocalTest() => Directory.CreateDirectory(_carpeta);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_carpeta, true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void LeeUnRecursoIncrustadoSinCargarLaDll()
    {
        var dll = File.ReadAllBytes(typeof(SeguridadLocal).Assembly.Location);
        using var flujo = typeof(SeguridadLocal).Assembly.GetManifestResourceStream("PruebasUI.motor.js")!;
        using var esperado = new MemoryStream();
        flujo.CopyTo(esperado);

        Assert.Equal(esperado.ToArray(), SeguridadLocal.RecursoIncrustado(dll, "PruebasUI.motor.js"));
        Assert.Null(SeguridadLocal.RecursoIncrustado(dll, "Autorizacion.Catalogo.json"));
        Assert.Null(SeguridadLocal.RecursoIncrustado(Encoding.UTF8.GetBytes("no es una dll"), "PruebasUI.motor.js"));
    }

    [Fact]
    public void AvisaSiElCatalogoDelCodigoNoEsElDelBuild()
    {
        var codigo = Path.Combine(_carpeta, "CatalogoAutorizacion.json");
        File.WriteAllText(codigo, """{ "funciones": [ "nueva" ] }""");
        var build = new DateTime(2026, 12, 2, 11, 24, 0);

        var motivo = SeguridadLocal.CatalogoSinCompilar(Encoding.UTF8.GetBytes("""{ "funciones": [] }"""), codigo, build);

        Assert.NotNull(motivo);
        Assert.Contains("CatalogoAutorizacion.json", motivo);
        Assert.Contains("build del 02/12 11:24", motivo);
        Assert.Contains("Compilá Algoritmo.Seguridad.API", motivo);
    }

    [Fact]
    public void NoAvisaSiEsElMismoONoSePuedeComparar()
    {
        var codigo = Path.Combine(_carpeta, "CatalogoAutorizacion.json");
        File.WriteAllBytes(codigo, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("{ }\r\n")]);
        var build = DateTime.Now;

        Assert.Null(SeguridadLocal.CatalogoSinCompilar(File.ReadAllBytes(codigo), codigo, build));
        // Un build anterior sin el recurso, o el repo sin el archivo: no hay con qué comparar.
        Assert.Null(SeguridadLocal.CatalogoSinCompilar(null, codigo, build));
        Assert.Null(SeguridadLocal.CatalogoSinCompilar([1, 2, 3], Path.Combine(_carpeta, "no-esta.json"), build));
        // El build lo incrusta byte por byte: otro fin de línea ya es otro catálogo (y otra huella).
        Assert.NotNull(SeguridadLocal.CatalogoSinCompilar([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("{ }\n")], codigo, build));
    }

    [Fact]
    public void ElCatalogoDelCodigoEstaDondeLoIncrustaElBuild() =>
        Assert.Equal(
            Path.Combine(@"C:\repos\AlgoritmoCore", "Microservicios", "Seguridad", "Algoritmo.Seguridad.Infrastructure", "DataBases", "Seeding", "Autorizacion", "CatalogoAutorizacion.json"),
            SeguridadLocal.CatalogoDelCodigo(@"C:\repos\AlgoritmoCore"));
}
