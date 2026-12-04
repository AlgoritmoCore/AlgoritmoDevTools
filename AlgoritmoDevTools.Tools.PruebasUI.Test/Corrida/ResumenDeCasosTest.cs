using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;

/// <summary>El resumen de la fila de un grupo en la grilla de casos.</summary>
public sealed class ResumenDeCasosTest
{
    [Fact]
    public void UnGrupoVacioSoloDiceCeroCasos()
    {
        var resumen = ResumenDeCasos.De([]);

        Assert.Equal(new ResumenDeCasos(0, 0, 0, 0, 0, 0), resumen);
        Assert.Equal("0 casos", resumen.ToString());
    }

    [Fact]
    public void TodosOkNoNombraLoQueEsCero()
    {
        var resumen = ResumenDeCasos.De([("OK", false), ("OK", false)]);

        Assert.Equal("2 casos · 2 OK", resumen.ToString());
    }

    [Fact]
    public void UnaMezclaCuentaCadaResultadoYLosQueGraban()
    {
        var resumen = ResumenDeCasos.De([("OK", true), ("OK", false), ("OK", false), ("FALLO", false), (null, true), ("CORTADO", false), ("DEFECTO", false)]);

        Assert.Equal(new ResumenDeCasos(7, 3, 1, 1, 2, 2), resumen);
        Assert.Equal("7 casos · 3 OK · 1 falló · 2 cortados o con defecto · 1 sin correr · 2 graban", resumen.ToString());
    }

    [Fact]
    public void UnSoloCasoVaEnSingular()
    {
        Assert.Equal("1 caso · 1 sin correr · 1 graba", ResumenDeCasos.De([(null, true)]).ToString());
        Assert.Equal("2 casos · 2 fallaron", ResumenDeCasos.De([("FALLO", false), ("FALLO", false)]).ToString());
    }
}
