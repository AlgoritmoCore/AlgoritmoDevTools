using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// Un defecto por registrar desde una falla. <paramref name="Carpeta"/> es relativa a <c>Defectos\</c>
/// (<c>Frontend\OperacionesComerciales\ServiciosFleteACobrarProducto</c>); <paramref name="SeDetectaPor"/> es el texto
/// que lo delata en el motivo o la consola (vacío para un defecto de comportamiento, que no se detecta solo).
/// </summary>
public sealed record DefectoNuevo(
    string Titulo,
    string Carpeta,
    string Estado,
    string? SeDetectaPor,
    string Sintoma,
    string ComoSeReproduce,
    string EncontradoEn);

/// <summary>
/// Arma y escribe la entrada de <c>Defectos\</c> a partir de una falla (de la tanda en vivo o del historial), con la
/// plantilla de <c>Defectos\README.md</c>: lo que sale de la corrida viene cargado y el resto queda para completar.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static partial class RegistroDeDefectos
{
    public static readonly string[] Estados = ["sospecha", "reproducido", "avisado", "corregido"];

    /// <summary>
    /// Lo que se propone para una falla: la carpeta sale del camino (<c>Caminos\&lt;Dominio&gt;\&lt;UF&gt;</c> →
    /// <c>Frontend\&lt;Dominio&gt;\&lt;UF&gt;</c>), el texto que lo delata del motivo y el resto de la corrida.
    /// </summary>
    public static DefectoNuevo Proponer(ConfiguracionDePruebas configuracion, string? archivoDelCamino, string caso, string carpetaDelCaso,
        string? item, string? paso, string? motivo, string corrida, DateTime fecha)
    {
        var dia = fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var donde = archivoDelCamino is not null && Path.GetDirectoryName(Path.GetRelativePath(Path.Combine(configuracion.Raiz, "Caminos"), archivoDelCamino)) is { Length: > 0 } uf && !uf.StartsWith("..")
            ? Path.Combine("Frontend", uf)
            : Path.Combine("Frontend", "Infraestructura");
        var reproduce = new StringBuilder($"caso `{caso}`");
        if (carpetaDelCaso.Length > 0)
        {
            reproduce.Append($" (`Casos\\{carpetaDelCaso}`)");
        }
        if (paso is not null)
        {
            reproduce.Append($", paso «{paso}»");
        }
        reproduce.Append($", corrida {corrida}.");
        return new DefectoNuevo(
            Titulo: "",
            Carpeta: donde,
            Estado: $"reproducido · el {dia} en la corrida {corrida}, caso {caso}",
            SeDetectaPor: TextoQueLoDelata(motivo),
            Sintoma: UnaLinea(motivo ?? ""),
            ComoSeReproduce: reproduce.ToString(),
            EncontradoEn: $"{(item is null ? "" : $"{item}, ")}{dia}.");
    }

    /// <summary>
    /// El pedazo del motivo que lo delata sin lo que cambia de una corrida a otra: la primera oración sin los selectores
    /// (<c>{...}</c>), el fragmento más largo que queda. Es un texto seguido del motivo, así que lo detecta.
    /// "El combo {…} no tiene la opción «&lt;Todos&gt;». Muestra: …" da "no tiene la opción «&lt;Todos&gt;»".
    /// </summary>
    public static string? TextoQueLoDelata(string? motivo)
    {
        if (string.IsNullOrWhiteSpace(motivo))
        {
            return null;
        }
        var oracion = SinSelectores(UnaLinea(motivo));
        var fin = FinDeOracion().Match(oracion);
        if (fin.Success)
        {
            oracion = oracion[..fin.Index];
        }
        var texto = oracion.Split('\u0001')
            .Select(f => f.Trim().TrimEnd('.', ':', ',', ';').Trim())
            .Where(f => f.Length >= 8)
            .MaxBy(f => f.Length);
        return texto?.Replace("`", "");
    }

    /// <summary>Escribe <c>Defectos\&lt;carpeta&gt;\DI-nnn-tema.md</c> con el próximo número libre y devuelve el defecto como lo lee el registro.</summary>
    public static Defecto Escribir(ConfiguracionDePruebas configuracion, DefectoNuevo nuevo)
    {
        if (string.IsNullOrWhiteSpace(nuevo.Titulo))
        {
            throw new InvalidOperationException("El defecto necesita un título.");
        }
        if (nuevo.SeDetectaPor?.Contains('`') == true)
        {
            throw new InvalidOperationException("El texto que lo delata no puede tener comillas invertidas (`).");
        }
        var carpeta = Path.GetFullPath(Path.Combine(configuracion.Defectos, nuevo.Carpeta.Trim().Trim('\\', '/')));
        var raiz = Path.GetFullPath(configuracion.Defectos);
        if (!carpeta.StartsWith(raiz, StringComparison.OrdinalIgnoreCase)
            || Path.GetRelativePath(raiz, carpeta).Split(Path.DirectorySeparatorChar)[0] is not ("Frontend" or "Backend"))
        {
            throw new InvalidOperationException($"La carpeta tiene que estar dentro de Defectos\\Frontend o Defectos\\Backend: {nuevo.Carpeta}.");
        }

        var numero = Alertas.ProximoNumero(Alertas.Registro(configuracion));
        Directory.CreateDirectory(carpeta);
        var archivo = Path.Combine(carpeta, $"{numero}-{Tema(nuevo.Titulo)}.md");
        var titulo = UnaLinea(nuevo.Titulo);
        var contenido = new StringBuilder()
            .AppendLine($"# {numero} · {titulo}")
            .AppendLine()
            .AppendLine($"- **Estado:** {UnaLinea(nuevo.Estado)}");
        if (!string.IsNullOrWhiteSpace(nuevo.SeDetectaPor))
        {
            contenido.AppendLine($"- **Se detecta por:** `{UnaLinea(nuevo.SeDetectaPor)}`");
        }
        contenido
            .AppendLine($"- **Síntoma:** {UnaLinea(nuevo.Sintoma)}")
            .AppendLine($"- **Cómo se reproduce:** {UnaLinea(nuevo.ComoSeReproduce)}")
            .AppendLine("- **Origen:** ")
            .AppendLine("- **Alcance:** ")
            .AppendLine("- **Propuesta:** ")
            .AppendLine($"- **Encontrado en:** {UnaLinea(nuevo.EncontradoEn)}")
            .AppendLine("- **Texto para Facundo Piriz:** ")
            .AppendLine("- **Texto para el TP:** ");
        // CreateNew: si otro lo escribió recién con el mismo número, no se pisa.
        using (var escritor = new StreamWriter(new FileStream(archivo, FileMode.CreateNew), new UTF8Encoding(false)))
        {
            escritor.Write(contenido.ToString());
        }
        return new Defecto(numero, titulo, UnaLinea(nuevo.Estado),
            string.IsNullOrWhiteSpace(nuevo.SeDetectaPor) ? [] : [UnaLinea(nuevo.SeDetectaPor)],
            Path.GetRelativePath(configuracion.Raiz, archivo));
    }

    /// <summary>El tema del nombre del archivo: el título en minúsculas, sin acentos ni signos, con guiones y corto.</summary>
    public static string Tema(string titulo)
    {
        var sinAcentos = new string(titulo.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        var palabras = NoAlfanumerico().Split(sinAcentos.ToLowerInvariant()).Where(p => p.Length > 0);
        var tema = new StringBuilder();
        foreach (var palabra in palabras)
        {
            if (tema.Length > 0 && tema.Length + 1 + palabra.Length > 45)
            {
                break;
            }
            tema.Append(tema.Length > 0 ? "-" : "").Append(palabra);
        }
        return tema.Length > 0 ? tema.ToString() : "defecto";
    }

    private static string UnaLinea(string texto) => Espacios().Replace(texto, " ").Trim();

    /// <summary>Cambia cada <c>{...}</c> (con llaves anidadas) por un corte, para no tomar nada de un selector.</summary>
    private static string SinSelectores(string texto)
    {
        var salida = new StringBuilder();
        var profundidad = 0;
        foreach (var c in texto)
        {
            if (c == '{')
            {
                if (profundidad++ == 0)
                {
                    salida.Append('\u0001');
                }
            }
            else if (c == '}' && profundidad > 0)
            {
                profundidad--;
            }
            else if (profundidad == 0)
            {
                salida.Append(c);
            }
        }
        return salida.ToString();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NoAlfanumerico();

    // Fin de la primera oración: un punto seguido de espacio y mayúscula (no el de "1.5" ni el de una clave A.B).
    [GeneratedRegex(@"\.\s+(?=[A-ZÁÉÍÓÚÑ¿¡])")]
    private static partial Regex FinDeOracion();
}
