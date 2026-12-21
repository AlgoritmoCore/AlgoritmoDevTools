using System.Reflection;
using System.Text;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>Lo que hizo el preparador: qué creó y si alguna skill instalada difiere de la que trae DevTools.</summary>
public sealed record PreparacionDelRepo(IReadOnlyList<string> Creados, bool SkillDesactualizada);

/// <summary>
/// Deja lista la carpeta de pruebas (<c>&lt;repos&gt;\.pruebas-ui</c>) con su estructura (Caminos, Bloques, Casos, Defectos,
/// esquemas, pruebas.json, README) y las skills <c>/caso-prueba</c> y <c>/ejecutar-prueba</c> en
/// <c>&lt;repos&gt;\.claude\skills\&lt;skill&gt;\</c>, que es donde las ve Claude Code abierto en la carpeta de repos. Crea sólo
/// lo que falta: <b>nunca pisa un archivo que ya está</b>. Las plantillas viajan dentro del ensamblado (carpeta <c>Plantilla\</c>).
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static class PreparadorDelRepoDePruebas
{
    public const string NombreDeLaCarpeta = ".pruebas-ui";

    private const string PrefijoDePlantilla = "PruebasUI.Plantilla.";

    /// <summary>Las skills que instala, por nombre: el recurso es <c>PruebasUI.Plantilla.&lt;nombre&gt;.SKILL.md</c>.</summary>
    public static readonly string[] Skills = ["caso-prueba", "ejecutar-prueba"];

    private static readonly string[] Carpetas = ["Caminos", "Bloques", "Casos", Path.Combine("Casos", "_items"), "Defectos", "esquemas"];

    /// <summary>Una skill instalada en la carpeta de repos (sin nombre, <c>caso-prueba</c>).</summary>
    public static string RutaDeLaSkill(string carpetaDeRepos, string skill = "caso-prueba") => Path.Combine(carpetaDeRepos, ".claude", "skills", skill, "SKILL.md");

    /// <summary>Crea lo que falte de la carpeta de pruebas y las skills. Devuelve qué creó.</summary>
    public static PreparacionDelRepo Preparar(string raiz, string carpetaDeRepos)
    {
        var creados = new List<string>();
        foreach (var carpeta in Carpetas.Select(c => Path.Combine(raiz, c)).Prepend(raiz))
        {
            if (!Directory.Exists(carpeta))
            {
                Directory.CreateDirectory(carpeta);
                creados.Add(carpeta);
            }
        }

        // Los recursos se llaman "PruebasUI.Plantilla.<ruta con puntos>": la tabla dice dónde va cada uno.
        foreach (var (recurso, relativo) in Plantillas())
        {
            if (Escribir(recurso, Path.Combine(raiz, relativo)) is { } creado)
            {
                creados.Add(creado);
            }
        }

        foreach (var skill in Skills)
        {
            if (Escribir(RecursoDe(skill), RutaDeLaSkill(carpetaDeRepos, skill)) is { } skillCreada)
            {
                creados.Add(skillCreada);
            }
        }
        return new PreparacionDelRepo(creados, SkillDesactualizada(carpetaDeRepos));
    }

    /// <summary>Alguna skill instalada existe y no es la que trae este DevTools.</summary>
    public static bool SkillDesactualizada(string carpetaDeRepos) => Skills.Any(s => SkillDesactualizada(carpetaDeRepos, s));

    /// <summary>Esa skill instalada existe y no es la que trae este DevTools (una editada a mano también cuenta).</summary>
    public static bool SkillDesactualizada(string carpetaDeRepos, string skill)
    {
        var ruta = RutaDeLaSkill(carpetaDeRepos, skill);
        return File.Exists(ruta) && Normalizar(File.ReadAllText(ruta)) != Normalizar(Leer(RecursoDe(skill)));
    }

    /// <summary>
    /// Reemplaza por las que trae este DevTools las skills instaladas que difieren o faltan (lo pide el desarrollador en
    /// Instalación: es lo único que pisa una skill).
    /// </summary>
    public static void ActualizarSkill(string carpetaDeRepos)
    {
        foreach (var skill in Skills)
        {
            var ruta = RutaDeLaSkill(carpetaDeRepos, skill);
            Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
            File.WriteAllText(ruta, Leer(RecursoDe(skill)), new UTF8Encoding(false));
        }
    }

    private static string RecursoDe(string skill) => $"{PrefijoDePlantilla}{skill}.SKILL.md";

    private static IEnumerable<(string Recurso, string Relativo)> Plantillas() =>
    [
        ("PruebasUI.Plantilla.pruebas.json", "pruebas.json"),
        ("PruebasUI.Plantilla.README.md", "README.md"),
        ("PruebasUI.Plantilla.Defectos.README.md", Path.Combine("Defectos", "README.md")),
        ("PruebasUI.Plantilla.esquemas.camino.schema.json", Path.Combine("esquemas", "camino.schema.json")),
        ("PruebasUI.Plantilla.esquemas.caso.schema.json", Path.Combine("esquemas", "caso.schema.json")),
        ("PruebasUI.Plantilla.esquemas.selector.schema.json", Path.Combine("esquemas", "selector.schema.json")),
        ("PruebasUI.Plantilla.vscode.settings.json", Path.Combine(".vscode", "settings.json")),
    ];

    private static string? Escribir(string recurso, string destino)
    {
        if (File.Exists(destino))
        {
            return null;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        File.WriteAllText(destino, Leer(recurso), new UTF8Encoding(false));
        return destino;
    }

    private static string Leer(string recurso)
    {
        using var flujo = Assembly.GetExecutingAssembly().GetManifestResourceStream(recurso)
            ?? throw new InvalidOperationException($"Falta la plantilla {recurso.Replace(PrefijoDePlantilla, "")}.");
        using var lector = new StreamReader(flujo);
        return lector.ReadToEnd();
    }

    private static string Normalizar(string texto) => texto.Replace("\r\n", "\n").TrimEnd();
}
