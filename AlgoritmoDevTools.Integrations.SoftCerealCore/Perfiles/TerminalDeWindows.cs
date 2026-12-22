using System.Text.Json;
using System.Text.RegularExpressions;

using AlgoritmoDevTools.Core.Infrastructure;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

/// <summary>Detecta e instala Windows Terminal, y deja PowerShell 7 como su perfil predeterminado.</summary>
/// <remarks>Referencia: docs/handoff-devtools-consolidacion-sql.md, «Windows Terminal».</remarks>
public static class TerminalDeWindows
{
    /// <summary>El perfil que Windows Terminal genera solo para PowerShell 7. El identificador es fijo.</summary>
    public const string PerfilDePowerShell7 = "{574e775e-4f2a-5b96-ac1e-a2962a402336}";

    private const string GeneradorDePowerShell7 = "Windows.Terminal.PowershellCore";

    private static readonly string[] Paquetes =
        ["Microsoft.WindowsTerminal_8wekyb3d8bbwe", "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe"];

    private static readonly JsonDocumentOptions ConComentarios =
        new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    // Recorre comentarios y textos enteros para no confundir un "defaultProfile" comentado con el de verdad.
    private static readonly Regex Piezas = new(
        """//[^\n]*|/\*.*?\*/|(?<clave>"defaultProfile"\s*:\s*)"(?:[^"\\]|\\.)*"|"(?:[^"\\]|\\.)*"|(?<llave>\{)""",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>Si el usuario tiene Windows Terminal, estable o Preview.</summary>
    public static bool Instalada() => Configuraciones().Any();

    /// <summary>
    /// Si Windows Terminal abre con PowerShell 7. Una configuración que no se puede leer cuenta como que sí: sin saberlo
    /// no se avisa.
    /// </summary>
    public static bool PowerShell7PorDefecto() => Configuraciones().All(ruta =>
    {
        try
        {
            return File.Exists(ruta) && EsPorDefecto(File.ReadAllText(ruta));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return true;
        }
    });

    /// <summary>
    /// Deja PowerShell 7 como predeterminado sin tocar el resto de la configuración, y guarda la anterior al lado, en
    /// <c>settings.json.antes-de-devtools</c>.
    /// </summary>
    public static void DejarPowerShell7PorDefecto()
    {
        foreach (var ruta in Configuraciones())
        {
            if (!File.Exists(ruta))
            {
                // Instalada pero nunca abierta: Windows Terminal completa lo demás al abrirse.
                Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
                File.WriteAllText(ruta, ConPowerShell7PorDefecto("{}"));
                continue;
            }
            var actual = File.ReadAllText(ruta);
            if (EsPorDefecto(actual)) continue;
            var nueva = ConPowerShell7PorDefecto(actual);
            File.Copy(ruta, ruta + ".antes-de-devtools", overwrite: true);
            File.WriteAllText(ruta, nueva);
        }
    }

    /// <summary>Instala Windows Terminal con winget, sin preguntas.</summary>
    public static Task<ProcessRunner.ProcessResult> InstalarAsync(Action<string, bool>? alRecibirLinea) =>
        InstaladorDePowerShell7.InstalarConWingetAsync("Microsoft.WindowsTerminal", alRecibirLinea);

    /// <summary>Si en ese <c>settings.json</c> el perfil predeterminado es uno de PowerShell 7.</summary>
    public static bool EsPorDefecto(string json)
    {
        using var documento = JsonDocument.Parse(json, ConComentarios);
        var raiz = documento.RootElement;
        // Windows Terminal acepta el identificador o el nombre del perfil.
        if (Texto(raiz, "defaultProfile") is not { } elegido) return false;
        if (Igual(elegido, PerfilDePowerShell7)) return true;
        if (!raiz.TryGetProperty("profiles", out var perfiles)) return false;
        var lista = perfiles.ValueKind == JsonValueKind.Object && perfiles.TryGetProperty("list", out var interna) ? interna : perfiles;
        return lista.ValueKind == JsonValueKind.Array && lista.EnumerateArray().Any(perfil =>
            (Igual(Texto(perfil, "guid"), elegido) || Igual(Texto(perfil, "name"), elegido))
            && (Igual(Texto(perfil, "source"), GeneradorDePowerShell7)
                || Texto(perfil, "commandline")?.Contains("pwsh", StringComparison.OrdinalIgnoreCase) == true));
    }

    /// <summary>
    /// El mismo <c>settings.json</c> con PowerShell 7 como predeterminado. Cambia sólo ese valor en el texto: volver a
    /// serializarlo perdería los comentarios y el formato del usuario.
    /// </summary>
    public static string ConPowerShell7PorDefecto(string json)
    {
        var propiedad = $"\"defaultProfile\": \"{PerfilDePowerShell7}\"";
        using (var documento = JsonDocument.Parse(json, ConComentarios))
        {
            if (documento.RootElement.ValueKind == JsonValueKind.Object && !documento.RootElement.EnumerateObject().Any())
            {
                return "{\n    " + propiedad + "\n}\n";
            }
        }
        var piezas = Piezas.Matches(json);
        string nueva;
        if (piezas.FirstOrDefault(pieza => pieza.Groups["clave"].Success) is { } actual)
        {
            nueva = json[..actual.Index] + actual.Groups["clave"].Value + $"\"{PerfilDePowerShell7}\"" + json[(actual.Index + actual.Length)..];
        }
        else if (piezas.FirstOrDefault(pieza => pieza.Groups["llave"].Success) is { } raiz)
        {
            var salto = json.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            nueva = json.Insert(raiz.Index + 1, $"{salto}    {propiedad},");
        }
        else
        {
            nueva = json;
        }
        return EsPorDefecto(nueva)
            ? nueva
            : throw new InvalidOperationException("No se reconoció la configuración de Windows Terminal. Elegí PowerShell como perfil predeterminado desde su Configuración.");
    }

    private static IEnumerable<string> Configuraciones()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var paquete in Paquetes)
        {
            var carpeta = Path.Combine(local, "Packages", paquete);
            if (Directory.Exists(carpeta)) yield return Path.Combine(carpeta, "LocalState", "settings.json");
        }
        // Instalada sin paquete (scoop, zip).
        var sinPaquete = Path.Combine(local, "Microsoft", "Windows Terminal", "settings.json");
        if (File.Exists(sinPaquete)) yield return sinPaquete;
    }

    private static string? Texto(JsonElement objeto, string propiedad) =>
        objeto.ValueKind == JsonValueKind.Object && objeto.TryGetProperty(propiedad, out var valor) && valor.ValueKind == JsonValueKind.String
            ? valor.GetString()
            : null;

    private static bool Igual(string? uno, string otro) => string.Equals(uno, otro, StringComparison.OrdinalIgnoreCase);
}
