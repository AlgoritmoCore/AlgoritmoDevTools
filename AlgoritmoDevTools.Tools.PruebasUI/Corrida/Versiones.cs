using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// Con qué código se corre: de cada repo (UI, back y el de pruebas) la rama, el commit y, si hay cambios sin commitear,
/// cuántos y una huella del diff. Del camino y del caso, una huella del contenido. Portado de <c>_pruebas-ui</c>
/// (Infra\Versiones.cs).
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static class Versiones
{
    /// <summary>"rama@commit", o "rama@commit +3 sin commitear (huella)"; "?" si el repo no está o git falla.</summary>
    public static string DelRepo(string repo)
    {
        if (!Directory.Exists(repo))
        {
            return "?";
        }
        var rama = Git(repo, "rev-parse --abbrev-ref HEAD");
        var commit = Git(repo, "rev-parse --short=9 HEAD");
        if (rama is null || commit is null)
        {
            return "?";
        }

        var estado = Git(repo, "status --porcelain") ?? "";
        var cambios = estado.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (cambios.Length == 0)
        {
            return $"{rama}@{commit}";
        }
        // git diff no ve los archivos nuevos: de esos entra la fecha de modificación.
        var nuevos = cambios.Where(c => c.StartsWith("??")).Select(c => Archivo(repo, c)).Where(File.Exists)
            .Select(f => $"{f}|{File.GetLastWriteTimeUtc(f).Ticks}");
        return $"{rama}@{commit} +{cambios.Length} sin commitear ({Huella(Git(repo, "diff HEAD") ?? "", estado, string.Join('\n', nuevos))})";
    }

    public static Dictionary<string, string> DeLosRepos(ConfiguracionDePruebas configuracion)
    {
        var repos = configuracion.Repos.ToDictionary(r => r.Key, r => DelRepo(Path.GetFullPath(Path.Combine(configuracion.Raiz, r.Value))));
        repos["pruebas"] = DelRepo(configuracion.Raiz);
        return repos;
    }

    public static string Huella(params string[] contenidos) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', contenidos))))[..8].ToLowerInvariant();

    /// <summary>El camino más los bloques que usa (y los que usan esos): si cambia cualquiera, cambia la huella.</summary>
    public static string HuellaDelCamino(Camino camino, CatalogoDeCaminos catalogo)
    {
        var archivos = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { camino.Archivo };
        void Juntar(JsonNode? nodo)
        {
            switch (nodo)
            {
                case JsonObject objeto:
                    if (objeto.Texto("usar") is { } nombre && catalogo.Bloques.TryGetValue(nombre, out var bloque) && archivos.Add(bloque.Archivo))
                    {
                        Juntar(bloque.Pasos);
                    }
                    foreach (var (_, hijo) in objeto)
                    {
                        Juntar(hijo);
                    }
                    break;
                case JsonArray lista:
                    foreach (var hijo in lista)
                    {
                        Juntar(hijo);
                    }
                    break;
            }
        }
        Juntar(camino.Pasos);
        return Huella([.. archivos.Select(File.ReadAllText)]);
    }

    /// <summary>
    /// Lo que corre un caso que llega hasta <paramref name="tramo"/>: los pasos de arriba del camino hasta el que tiene esa
    /// marca, más los bloques que usan. Corregir un paso de un tramo posterior no cambia la huella de los anteriores, así
    /// que su aprobación sigue valiendo. Sin tramo, o si la marca no está arriba del todo (dentro de un si o de un bloque),
    /// es la huella del camino entero.
    /// </summary>
    public static string HuellaDelTramo(Camino camino, CatalogoDeCaminos catalogo, string? tramo)
    {
        if (tramo is null)
        {
            return HuellaDelCamino(camino, catalogo);
        }
        var fin = -1;
        for (var i = 0; i < camino.Pasos.Count; i++)
        {
            if (camino.Pasos[i] is JsonObject paso && string.Equals(paso.Texto("hasta"), tramo, StringComparison.OrdinalIgnoreCase))
            {
                fin = i;
                break;
            }
        }
        if (fin < 0)
        {
            return HuellaDelCamino(camino, catalogo);
        }
        // Sin las marcas "graba" ni los rodeos ("siDefecto"): ponerlos no cambia lo que corre cuando la app anda, así que
        // no desaprueban los tramos ya aprobados.
        var prefijo = SinMarcasNiRodeos(new JsonArray([.. camino.Pasos.Take(fin + 1).Select(p => p?.DeepClone())]));
        var bloques = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        void Juntar(JsonNode? nodo)
        {
            switch (nodo)
            {
                case JsonObject objeto:
                    if (objeto.Texto("usar") is { } nombre && catalogo.Bloques.TryGetValue(nombre, out var bloque) && bloques.Add(bloque.Archivo))
                    {
                        Juntar(bloque.Pasos);
                    }
                    foreach (var (_, hijo) in objeto)
                    {
                        Juntar(hijo);
                    }
                    break;
                case JsonArray lista:
                    foreach (var hijo in lista)
                    {
                        Juntar(hijo);
                    }
                    break;
            }
        }
        Juntar(prefijo);
        return Huella([prefijo.ToJsonString(), .. bloques.Select(File.ReadAllText)]);
    }

    /// <summary>
    /// Los pasos sin las marcas <c>graba</c> ni los rodeos <c>siDefecto</c>, también los de adentro de un <c>si</c>, un
    /// <c>sino</c> o un <c>repetir</c>.
    /// </summary>
    private static JsonArray SinMarcasNiRodeos(JsonArray pasos)
    {
        for (var i = pasos.Count - 1; i >= 0; i--)
        {
            if (pasos[i] is not JsonObject paso)
            {
                continue;
            }
            if (CatalogoDeCaminos.AccionDe(paso) == "graba")
            {
                pasos.RemoveAt(i);
                continue;
            }
            paso.Remove("siDefecto");
            foreach (var clave in new[] { "pasos", "sino" })
            {
                if (paso[clave] is JsonArray internos)
                {
                    SinMarcasNiRodeos(internos);
                }
            }
        }
        return pasos;
    }

    public static string HuellaDelCaso(Caso caso) => Huella(File.ReadAllText(caso.Archivo));

    /// <summary>
    /// Avisa si la UI que atiende <c>urlBase</c> puede no tener el código del repo "ui": hay archivos que difieren del
    /// commit de cuando arrancó y que se tocaron después (checkout, pull, edición). Null si no hay nada que avisar.
    /// </summary>
    public static string? AvisoDeLaUI(ConfiguracionDePruebas configuracion)
    {
        if (!configuracion.Repos.TryGetValue("ui", out var relativo))
        {
            return null;
        }
        var repo = Path.GetFullPath(Path.Combine(configuracion.Raiz, relativo));
        if (ArranqueDelProceso(new Uri(configuracion.UrlBase).Port) is not { } arranque || !Directory.Exists(repo))
        {
            return null;
        }

        var alArrancar = Git(repo, $"rev-parse --verify --quiet \"HEAD@{{{arranque:yyyy-MM-dd HH:mm:ss}}}\"") ?? "HEAD";
        var distintos = (Git(repo, $"diff --name-only {alArrancar}") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(f => Path.Combine(repo, f.Trim('"')))
            .Concat((Git(repo, "status --porcelain") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(c => c.StartsWith("??")).Select(c => Archivo(repo, c)));
        var tocados = distintos.Distinct().Count(f => File.Exists(f) && File.GetLastWriteTime(f) > arranque);
        return tocados == 0 ? null
            : $"la UI arrancó el {arranque:dd/MM HH:mm} y después cambiaron {tocados} archivos del repo (checkout, pull o edición): puede no tener ese código";
    }

    /// <summary>Cuándo arrancó el proceso que escucha en el puerto de la UI; null si no hay ninguno.</summary>
    public static DateTime? ArranqueDelProceso(int puerto)
    {
        if (ProcesoQueEscucha(puerto) is not { } pid)
        {
            return null;
        }
        try
        {
            return Process.GetProcessById(pid).StartTime;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>El proceso que escucha en el puerto (netstat), o null si no hay ninguno.</summary>
    public static int? ProcesoQueEscucha(int puerto)
    {
        var netstat = Ejecutar("netstat", "-ano -p tcp");
        var linea = netstat?.Split('\n').FirstOrDefault(l => l.Contains("LISTENING") && l.Contains($":{puerto} "));
        return linea is not null && int.TryParse(linea.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1], out var pid) ? pid : null;
    }

    private static string Archivo(string repo, string linea) => Path.Combine(repo, linea[3..].Split(" -> ")[^1].Trim('"'));

    private static string? Git(string repo, string argumentos) => Ejecutar("git", $"-C \"{repo}\" {argumentos}");

    private static string? Ejecutar(string programa, string argumentos)
    {
        try
        {
            using var proceso = Process.Start(new ProcessStartInfo(programa, argumentos)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            });
            if (proceso is null)
            {
                return null;
            }
            var salida = proceso.StandardOutput.ReadToEndAsync();
            _ = proceso.StandardError.ReadToEndAsync();
            if (!proceso.WaitForExit(30000))
            {
                proceso.Kill();
                return null;
            }
            // Sin Trim adelante: la primera línea de "status --porcelain" empieza con espacio (" M ruta").
            return proceso.ExitCode == 0 ? salida.Result.TrimEnd() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
