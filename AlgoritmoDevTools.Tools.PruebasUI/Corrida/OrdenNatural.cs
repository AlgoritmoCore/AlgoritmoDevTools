namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// Compara textos con los números como números: <c>Fase2</c> antes que <c>Fase10</c>. El resto, sin distinguir mayúsculas.
/// Sólo para mostrar el árbol y la grilla de casos: la corrida sigue ordenada por nombre de archivo (<see cref="BuscadorDeCasos.Todos"/>).
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class OrdenNatural : IComparer<string?>
{
    public static readonly OrdenNatural Instancia = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }
        if (x is null)
        {
            return -1;
        }
        if (y is null)
        {
            return 1;
        }

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var numeroX = Numero(x, ref i);
                var numeroY = Numero(y, ref j);
                // Sin ceros a la izquierda, el número más largo es el mayor; con el mismo largo, decide el texto.
                var porNumero = numeroX.Length != numeroY.Length
                    ? numeroX.Length.CompareTo(numeroY.Length)
                    : string.CompareOrdinal(numeroX, numeroY);
                if (porNumero != 0)
                {
                    return porNumero;
                }
                continue;
            }

            var porLetra = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
            if (porLetra != 0)
            {
                return porLetra;
            }
            i++;
            j++;
        }

        var porLargo = (x.Length - i).CompareTo(y.Length - j);
        // Iguales salvo ceros a la izquierda o mayúsculas: un orden fijo igual, para que el resultado no dependa de la entrada.
        return porLargo != 0 ? porLargo : StringComparer.Ordinal.Compare(x, y);
    }

    private static string Numero(string texto, ref int indice)
    {
        var inicio = indice;
        while (indice < texto.Length && char.IsAsciiDigit(texto[indice]))
        {
            indice++;
        }
        return texto[inicio..indice].TrimStart('0');
    }
}
