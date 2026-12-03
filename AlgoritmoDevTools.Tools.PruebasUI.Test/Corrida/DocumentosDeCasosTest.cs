using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;

/// <summary>La breve que se muestra al lado del nombre del caso, sacada de su descripción en Markdown.</summary>
public class DocumentosDeCasosTest
{
    [Fact]
    public void LaBreveEsElPrimerParrafoSinMarcas()
    {
        const string descripcion = "USER1 F2-4: la **misma clave** de `f2-3b`, que el front frena (no graba).\n\n## Qué prueba\n\nDetalle.";

        Assert.Equal("USER1 F2-4: la misma clave de f2-3b, que el front frena (no graba).", DocumentosDeCasos.Breve(descripcion));
        Assert.True(DocumentosDeCasos.HayMasQueLaBreve(descripcion));
    }

    [Fact]
    public void UnaDescripcionDeUnSoloParrafoCortoNoTieneMas()
    {
        Assert.False(DocumentosDeCasos.HayMasQueLaBreve("Abre la pantalla y controla el `título`."));
    }

    [Fact]
    public void UnPrimerParrafoLargoSeCortaEnLaPrimeraOracion()
    {
        var descripcion = "Primera oración corta. " + new string('x', 300);

        Assert.Equal("Primera oración corta.", DocumentosDeCasos.Breve(descripcion));
        Assert.True(DocumentosDeCasos.HayMasQueLaBreve(descripcion));
    }

    [Fact]
    public void ElMarkdownSaleComoHtmlSinElHtmlCrudo()
    {
        var html = DocumentosDeCasos.AHtml("| Dato | Valor |\n|---|---|\n| a | b |\n\n<script>alert(1)</script>");

        Assert.Contains("<table>", html);
        Assert.DoesNotContain("<script>", html);
    }
}
