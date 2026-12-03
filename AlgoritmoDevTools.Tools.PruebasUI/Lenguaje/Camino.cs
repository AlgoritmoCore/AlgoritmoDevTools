using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

/// <summary>Un dato que el camino (o el bloque) lee del caso: su tipo, si es obligatorio y cómo buscar valores reales.</summary>
public sealed class DefinicionDeDato
{
    public string Tipo { get; init; } = "texto";
    public bool Obligatorio { get; init; }
    public JsonNode? PorDefecto { get; init; }
    public string? RequiereSi { get; init; }
    public string? Descripcion { get; init; }
    public JsonNode? Ejemplo { get; init; }

    /// <summary>Un .sql, relativo a la carpeta del camino, que devuelve valores reales y vigentes para este dato.</summary>
    public string? Buscar { get; init; }

    public IReadOnlyList<string> Valores { get; init; } = [];

    /// <summary>Para <c>lista</c>: los campos de cada elemento.</summary>
    public IReadOnlyDictionary<string, DefinicionDeDato> De { get; init; } = new Dictionary<string, DefinicionDeDato>();

    /// <summary>Para <c>objeto</c>: sus campos.</summary>
    public IReadOnlyDictionary<string, DefinicionDeDato> Campos { get; init; } = new Dictionary<string, DefinicionDeDato>();

    public static readonly string[] Tipos = ["texto", "numero", "fecha", "siNo", "opcion", "lista", "objeto"];
}

/// <summary>
/// Un camino (<c>.camino.json</c>) o un bloque (<c>.bloque.json</c>): cómo se recorre una pantalla, como datos. Los pasos
/// se guardan como JSON y los interpreta <see cref="Interprete"/>.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class Camino
{
    public required string Nombre { get; init; }
    public required string Archivo { get; init; }
    public bool EsBloque { get; init; }
    public int Motor { get; init; } = 1;
    public string? Descripcion { get; init; }

    /// <summary>Armado desde el código (skill caso-prueba) y todavía no corrido por tramos.</summary>
    public bool Borrador { get; init; }

    public IReadOnlyList<string> Lee { get; init; } = [];
    public IReadOnlyList<string> Escribe { get; init; } = [];

    /// <summary>Un camino que no declara efectos corre solo.</summary>
    public bool DeclaraEfectos { get; init; }

    public IReadOnlyList<string> TramosQueNoGraban { get; init; } = [];
    public IReadOnlyDictionary<string, DefinicionDeDato> Datos { get; init; } = new Dictionary<string, DefinicionDeDato>();
    public required JsonArray Pasos { get; init; }

    public string Carpeta => Path.GetDirectoryName(Archivo)!;

    /// <summary>Los nombres de tramo (<c>hasta</c>) que aparecen en los pasos, incluidos los de sus bloques.</summary>
    public HashSet<string> Tramos { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Los mismos tramos en el orden en que aparecen: el orden en que se corren por tramos desde DevTools.</summary>
    public List<string> TramosEnOrden { get; } = [];

    internal void AgregarTramo(string tramo)
    {
        if (Tramos.Add(tramo))
        {
            TramosEnOrden.Add(tramo);
        }
    }

    internal static readonly JsonDocumentOptions Lectura = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    internal static readonly JsonNodeOptions Nodos = new() { PropertyNameCaseInsensitive = false };

    /// <summary>Lee un camino o un bloque. Un JSON mal formado tira <see cref="ErrorDeCamino"/> con archivo y línea.</summary>
    public static Camino Leer(string archivo)
    {
        JsonNode raiz;
        try
        {
            raiz = JsonNode.Parse(File.ReadAllText(archivo), Nodos, Lectura)
                ?? throw new ErrorDeCamino(archivo, null, "está vacío");
        }
        catch (JsonException ex)
        {
            throw new ErrorDeCamino(archivo, ex.LineNumber + 1, ex.Message);
        }

        if (raiz is not JsonObject objeto)
        {
            throw new ErrorDeCamino(archivo, 1, "no es un objeto JSON");
        }

        var esBloque = objeto.ContainsKey("bloque");
        var nombre = (esBloque ? objeto["bloque"] : objeto["camino"])?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(nombre))
        {
            throw new ErrorDeCamino(archivo, null, esBloque ? "falta \"bloque\"" : "falta \"camino\"");
        }
        if (objeto["pasos"] is not JsonArray pasos)
        {
            throw new ErrorDeCamino(archivo, null, "falta la lista \"pasos\"");
        }

        var efectos = objeto["efectos"] as JsonObject;
        return new Camino
        {
            Nombre = nombre,
            Archivo = archivo,
            EsBloque = esBloque,
            Motor = objeto["motor"]?.GetValue<int>() ?? 1,
            Descripcion = objeto["descripcion"]?.GetValue<string>(),
            Borrador = objeto["borrador"]?.GetValue<bool>() ?? false,
            DeclaraEfectos = efectos is not null,
            Lee = Textos(efectos?["lee"]),
            Escribe = Textos(efectos?["escribe"]),
            TramosQueNoGraban = Textos(objeto["tramosQueNoGraban"]),
            Datos = LeerDatos(objeto["datos"] as JsonObject, archivo, ""),
            Pasos = pasos,
        };
    }

    private static List<string> Textos(JsonNode? nodo) =>
        nodo is JsonArray lista ? lista.Select(n => n?.GetValue<string>() ?? "").Where(t => t.Length > 0).ToList() : [];

    private static Dictionary<string, DefinicionDeDato> LeerDatos(JsonObject? datos, string archivo, string prefijo)
    {
        var resultado = new Dictionary<string, DefinicionDeDato>();
        if (datos is null)
        {
            return resultado;
        }
        foreach (var (clave, valor) in datos)
        {
            if (valor is not JsonObject d)
            {
                throw new ErrorDeCamino(archivo, null, $"el dato \"{prefijo}{clave}\" tiene que ser un objeto con su \"tipo\"");
            }
            var tipo = d["tipo"]?.GetValue<string>() ?? "texto";
            if (!DefinicionDeDato.Tipos.Contains(tipo))
            {
                throw new ErrorDeCamino(archivo, null, $"el dato \"{prefijo}{clave}\" tiene tipo \"{tipo}\"; se acepta {string.Join(", ", DefinicionDeDato.Tipos)}");
            }
            resultado[clave] = new DefinicionDeDato
            {
                Tipo = tipo,
                Obligatorio = d["obligatorio"]?.GetValue<bool>() ?? false,
                PorDefecto = d["porDefecto"]?.DeepClone(),
                RequiereSi = d["requiereSi"]?.GetValue<string>(),
                Descripcion = d["descripcion"]?.GetValue<string>(),
                Ejemplo = d["ejemplo"]?.DeepClone(),
                Buscar = d["buscar"]?.GetValue<string>(),
                Valores = Textos(d["valores"]),
                De = LeerDatos(d["de"] as JsonObject, archivo, $"{prefijo}{clave}."),
                Campos = LeerDatos(d["campos"] as JsonObject, archivo, $"{prefijo}{clave}."),
            };
        }
        return resultado;
    }
}

/// <summary>Un camino o bloque que no se puede usar: archivo, línea (si se sabe) y por qué.</summary>
public sealed class ErrorDeCamino(string archivo, long? linea, string motivo)
    : Exception($"{Path.GetFileName(archivo)}{(linea is null ? "" : $" (línea {linea})")}: {motivo}")
{
    public string Archivo { get; } = archivo;
    public long? Linea { get; } = linea;
    public string Motivo { get; } = motivo;
}
