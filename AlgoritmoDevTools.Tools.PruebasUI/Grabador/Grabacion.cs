using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Grabador;

/// <summary>Un paso grabado y lo que el desarrollador decide de él en la revisión.</summary>
public sealed class PasoRevisado
{
    public required JsonObject Paso { get; init; }

    /// <summary>Si entra al camino. Los clics de más, las idas y vueltas y las esperas sobran.</summary>
    public bool Incluir { get; set; } = true;

    /// <summary>El nombre del dato del caso para su valor (null si el paso no tiene valor).</summary>
    public string? Dato { get; set; }

    /// <summary>El valor queda escrito en el camino y no sale como dato del caso.</summary>
    public bool Fijo { get; set; }

    public string Accion => CatalogoDeCaminos.AccionDe(Paso) ?? "paso";

    public string? Valor => Paso.Texto("valor") ?? Paso.Texto("texto");

    public bool TieneValor => Paso.ContainsKey("valor") && Accion is "tipear" or "numero" or "fecha" or "elegir" or "buscar";
}

/// <summary>Qué se guarda de una grabación.</summary>
public enum ModoDeGuardado
{
    CaminoYCaso,
    SoloCaso,
    SoloCamino,
}

/// <summary>
/// Una grabación: los pasos que mandó el script de grabación, guardados en la base de la herramienta hasta que el
/// desarrollador los revisa y los guarda en el repo, o los descarta.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class Grabacion
{
    private static readonly JsonSerializerOptions Formato = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public required string Nombre { get; init; }

    public List<JsonObject> Pasos { get; init; } = [];

    public string Serializar() => new JsonObject
    {
        ["nombre"] = Nombre,
        ["pasos"] = new JsonArray(Pasos.Select(p => (JsonNode)p.DeepClone()).ToArray()),
    }.ToJsonString(Formato);

    public static Grabacion Leer(string contenido)
    {
        var raiz = JsonNode.Parse(contenido)!.AsObject();
        return new Grabacion
        {
            Nombre = raiz.Texto("nombre") ?? "grabacion",
            Pasos = (raiz["pasos"] as JsonArray ?? []).OfType<JsonObject>().Select(p => (JsonObject)p.DeepClone()).ToList(),
        };
    }

    /// <summary>La revisión inicial: todo incluido, y cada valor con un nombre de dato propuesto a partir de su selector.</summary>
    public List<PasoRevisado> Revisar()
    {
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return SinClicsDelDobleClic(Pasos).Select(p =>
        {
            var paso = (JsonObject)p.DeepClone();
            // El grabador marca con _tipo los buscadores; en el lenguaje es su propia acción.
            if (paso.Texto("_tipo") == "buscar" && paso["elegir"] is { } selector)
            {
                paso.Remove("elegir");
                paso.Remove("_tipo");
                var copia = new JsonObject { ["buscar"] = selector.DeepClone() };
                foreach (var (k, v) in paso)
                {
                    copia[k] = v?.DeepClone();
                }
                paso = copia;
            }
            paso.Remove("_tipo");
            var revisado = new PasoRevisado { Paso = paso };
            if (revisado.TieneValor)
            {
                revisado.Dato = NombreUnico(NombreDeDato(paso[revisado.Accion]), usados);
            }
            return revisado;
        }).ToList();
    }

    /// <summary>
    /// Un doble clic llega del browser como dos clics y el doble clic: el grabador marca el doble clic con
    /// <c>_anularClics</c> y acá se sacan los clics de antes sobre el mismo elemento.
    /// </summary>
    private static List<JsonObject> SinClicsDelDobleClic(IEnumerable<JsonObject> pasos)
    {
        var resultado = new List<JsonObject>();
        foreach (var paso in pasos)
        {
            if (paso["dobleClic"] is { } selector && paso.Entero("_anularClics") is { } anular)
            {
                for (var i = 0; i < anular && resultado.Count > 0
                    && resultado[^1]["clic"]?.ToJsonString() == selector.ToJsonString(); i++)
                {
                    resultado.RemoveAt(resultado.Count - 1);
                }
                var limpio = (JsonObject)paso.DeepClone();
                limpio.Remove("_anularClics");
                resultado.Add(limpio);
                continue;
            }
            resultado.Add(paso);
        }
        return resultado;
    }

    /// <summary>"Fecha de entrega" da "fechaDeEntrega": el nombre del dato sale de la etiqueta, el nombre o el placeholder.</summary>
    public static string NombreDeDato(JsonNode? selector)
    {
        var texto = selector.Texto("etiqueta") ?? selector.Texto("nombre") ?? selector.Texto("placeholder") ?? selector.Texto("titulo") ?? "dato";
        var limpio = new string(texto.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        var palabras = limpio.Split([' ', '-', '_', '.', ':', '/', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Select(p => new string(p.Where(char.IsLetterOrDigit).ToArray()))
            .Where(p => p.Length > 0)
            .ToList();
        if (palabras.Count == 0)
        {
            return "dato";
        }
        var nombre = palabras[0].ToLowerInvariant() + string.Concat(palabras.Skip(1).Select(p => char.ToUpperInvariant(p[0]) + p[1..].ToLowerInvariant()));
        return char.IsDigit(nombre[0]) ? "dato" + nombre : nombre;
    }

    private static string NombreUnico(string nombre, HashSet<string> usados)
    {
        var candidato = nombre;
        for (var i = 2; !usados.Add(candidato); i++)
        {
            candidato = nombre + i;
        }
        return candidato;
    }
}

/// <summary>
/// Escribe en el repo de pruebas lo elegido en la revisión: el camino (con su sección <c>datos</c> armada con los valores
/// que salen como dato), el caso, o sólo un caso para un camino que ya existe. Nunca pisa un archivo que ya está.
/// </summary>
public static class GeneradorDeGrabacion
{
    private static readonly JsonSerializerOptions Formato = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public sealed record Resultado(List<string> Archivos, List<string> Avisos);

    public static Resultado Guardar(
        string raizDelRepo,
        IReadOnlyList<PasoRevisado> pasos,
        ModoDeGuardado modo,
        string nombreDelCamino,
        string carpetaDelCamino,
        string nombreDelCaso,
        string carpetaDelCaso,
        CatalogoDeCaminos catalogo,
        DateTime ahora)
    {
        var archivos = new List<string>();
        var avisos = new List<string>();
        var incluidos = pasos.Where(p => p.Incluir).ToList();
        var datos = new JsonObject();
        var definiciones = new JsonObject();
        var pasosDelCamino = new JsonArray();

        foreach (var revisado in incluidos)
        {
            var paso = (JsonObject)revisado.Paso.DeepClone();
            if (revisado.TieneValor && !revisado.Fijo && !string.IsNullOrWhiteSpace(revisado.Dato))
            {
                var valor = paso.Texto("valor") ?? "";
                paso["valor"] = $"{{{revisado.Dato}}}";
                datos[revisado.Dato] = ValorDelDato(revisado.Accion, valor);
                definiciones[revisado.Dato] = new JsonObject
                {
                    ["tipo"] = revisado.Accion switch { "numero" => "numero", "fecha" => "fecha", _ => "texto" },
                    ["obligatorio"] = true,
                    ["ejemplo"] = valor,
                };
            }
            pasosDelCamino.Add(paso);
        }

        if (modo is ModoDeGuardado.CaminoYCaso or ModoDeGuardado.SoloCamino)
        {
            var camino = new JsonObject
            {
                ["motor"] = CatalogoDeCaminos.MotorActual,
                ["camino"] = nombreDelCamino,
                ["descripcion"] = $"Grabado el {ahora:dd/MM/yyyy}. Falta revisar: nombres de pasos, efectos (sin ellos corre solo) y bloques en lugar de pasos repetidos.",
                ["datos"] = definiciones,
                ["pasos"] = pasosDelCamino,
            };
            var ruta = Path.Combine(raizDelRepo, "Caminos", carpetaDelCamino, $"{nombreDelCamino}.camino.json");
            Escribir(ruta, camino.ToJsonString(Formato));
            archivos.Add(ruta);
            try
            {
                catalogo.Validar(Camino.Leer(ruta));
            }
            catch (ErrorDeCamino error)
            {
                avisos.Add($"El camino no valida todavía: {error.Motivo}.");
            }
        }

        if (modo is ModoDeGuardado.CaminoYCaso or ModoDeGuardado.SoloCaso)
        {
            if (modo == ModoDeGuardado.SoloCaso)
            {
                if (!catalogo.Caminos.TryGetValue(nombreDelCamino, out var existente))
                {
                    throw new InvalidOperationException($"El camino \"{nombreDelCamino}\" no existe.");
                }
                foreach (var clave in datos.Select(d => d.Key).ToList().Where(k => !existente.Datos.ContainsKey(k)))
                {
                    avisos.Add($"El dato \"{clave}\" no está en los datos del camino {nombreDelCamino}: no se guardó en el caso.");
                    datos.Remove(clave);
                }
                foreach (var (clave, _) in existente.Datos.Where(d => d.Value.Obligatorio && d.Value.PorDefecto is null && !datos.ContainsKey(d.Key)))
                {
                    avisos.Add($"Falta el dato obligatorio \"{clave}\" del camino {nombreDelCamino}: completalo en el caso.");
                }
            }
            var caso = new JsonObject
            {
                ["camino"] = nombreDelCamino,
                ["descripcion"] = $"Grabado el {ahora:dd/MM/yyyy}. Falta decir qué prueba, de dónde sale cada dato y si graba.",
                ["repetible"] = false,
                ["datos"] = datos,
            };
            var ruta = Path.Combine(raizDelRepo, "Casos", carpetaDelCaso, $"{nombreDelCaso}.json");
            Escribir(ruta, caso.ToJsonString(Formato));
            archivos.Add(ruta);
        }
        return new Resultado(archivos, avisos);
    }

    private static JsonNode ValorDelDato(string accion, string valor) =>
        accion == "numero" && decimal.TryParse(valor, NumberStyles.Number, Plantillas.Cultura, out var numero)
            ? JsonValue.Create(numero)
            : JsonValue.Create(valor)!;

    private static void Escribir(string ruta, string contenido)
    {
        if (File.Exists(ruta))
        {
            throw new InvalidOperationException($"{ruta} ya existe: elegí otro nombre.");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, contenido, new UTF8Encoding(false));
    }
}
