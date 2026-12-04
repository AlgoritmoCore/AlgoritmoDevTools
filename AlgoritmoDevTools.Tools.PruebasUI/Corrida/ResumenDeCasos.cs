namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// Lo que dice la fila de un grupo en la grilla de casos (una US, una fase): cuántos casos tiene, cómo terminó la última
/// corrida de cada uno y cuántos graban. «Otros» son los que terminaron cortados o con un defecto conocido.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed record ResumenDeCasos(int Total, int Ok, int Fallo, int SinCorrer, int Otros, int Graban)
{
    /// <param name="casos">El último resultado de cada caso (null si nunca corrió) y si graba.</param>
    public static ResumenDeCasos De(IEnumerable<(string? Resultado, bool Graba)> casos)
    {
        int total = 0, ok = 0, fallo = 0, sinCorrer = 0, otros = 0, graban = 0;
        foreach (var (resultado, graba) in casos)
        {
            total++;
            graban += graba ? 1 : 0;
            switch (resultado)
            {
                case null:
                    sinCorrer++;
                    break;
                case "OK":
                    ok++;
                    break;
                case "FALLO":
                    fallo++;
                    break;
                default:
                    otros++;
                    break;
            }
        }
        return new(total, ok, fallo, sinCorrer, otros, graban);
    }

    /// <summary>«5 casos · 3 OK · 1 falló · 1 sin correr · 2 graban», sin los ceros.</summary>
    public override string ToString()
    {
        var partes = new List<string> { Total == 1 ? "1 caso" : $"{Total} casos" };
        if (Ok > 0)
        {
            partes.Add($"{Ok} OK");
        }
        if (Fallo > 0)
        {
            partes.Add(Fallo == 1 ? "1 falló" : $"{Fallo} fallaron");
        }
        if (Otros > 0)
        {
            partes.Add(Otros == 1 ? "1 cortado o con defecto" : $"{Otros} cortados o con defecto");
        }
        if (SinCorrer > 0)
        {
            partes.Add($"{SinCorrer} sin correr");
        }
        if (Graban > 0)
        {
            partes.Add(Graban == 1 ? "1 graba" : $"{Graban} graban");
        }
        return string.Join(" · ", partes);
    }
}
