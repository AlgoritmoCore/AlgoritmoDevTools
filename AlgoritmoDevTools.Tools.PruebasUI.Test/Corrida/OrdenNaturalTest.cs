using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;

/// <summary>El orden del árbol y de la grilla de casos: los números como números, sin distinguir mayúsculas.</summary>
public sealed class OrdenNaturalTest
{
    [Fact]
    public void LasFasesVanPorNumero()
    {
        string[] carpetas = [@"_items\USER1\Fase10", @"_items\USER1\Fase2", @"_items\USER1\Fase1"];

        Assert.Equal(new[] { @"_items\USER1\Fase1", @"_items\USER1\Fase2", @"_items\USER1\Fase10" }, carpetas.Order(OrdenNatural.Instancia));
    }

    [Fact]
    public void ConElMismoNumeroDecideElTexto()
    {
        Assert.True(OrdenNatural.Instancia.Compare("f2-3a-imputacion", "f2-3b-imputacion") < 0);
        Assert.True(OrdenNatural.Instancia.Compare("f2-3b", "f2-4") < 0);
        Assert.True(OrdenNatural.Instancia.Compare("f2", "f2-1") < 0);
    }

    [Fact]
    public void NoDistingueMayusculasNiCerosALaIzquierdaSalvoParaDesempatar()
    {
        Assert.True(OrdenNatural.Instancia.Compare("fase2", "Fase10") < 0);
        Assert.True(OrdenNatural.Instancia.Compare("Fase02", "Fase10") < 0);
        Assert.NotEqual(0, OrdenNatural.Instancia.Compare("Fase2", "fase2"));
        Assert.NotEqual(0, OrdenNatural.Instancia.Compare("Fase02", "Fase2"));
    }

    [Fact]
    public void IgualesYNulos()
    {
        Assert.Equal(0, OrdenNatural.Instancia.Compare("Fase1", "Fase1"));
        Assert.Equal(0, OrdenNatural.Instancia.Compare(null, null));
        Assert.True(OrdenNatural.Instancia.Compare(null, "a") < 0);
        Assert.True(OrdenNatural.Instancia.Compare("a", null) > 0);
    }
}
