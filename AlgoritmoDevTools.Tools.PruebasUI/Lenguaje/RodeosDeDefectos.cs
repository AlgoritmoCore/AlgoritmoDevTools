using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

/// <summary>
/// Lo que propone «Crear rodeo» para una falla: el paso que falló (<paramref name="Paso"/> y <paramref name="Accion"/>, del
/// registro), dónde está en el camino o en sus bloques (<paramref name="Pasos"/>; más de uno si no se pudo distinguir),
/// los defectos abiertos, el que la falla delata (<paramref name="Defecto"/>, si hay uno) y un rodeo para empezar.
/// </summary>
public sealed record RodeoPropuesto(string? Paso, string? Accion, IReadOnlyList<PasoParaRodeo> Pasos, IReadOnlyList<Defecto> Abiertos, string? Defecto, string Rodeo);

/// <summary>
/// Un paso de un camino o de un bloque donde se puede poner un rodeo. <paramref name="Ruta"/> lleva del objeto raíz del
/// archivo al paso (claves e índices: <c>pasos, 12, pasos, 0</c>); <paramref name="Rodeos"/> son los defectos que ya rodea.
/// </summary>
public sealed record PasoParaRodeo(string Archivo, IReadOnlyList<object> Ruta, string Accion, string Descripcion, IReadOnlyList<string> Rodeos);

/// <summary>
/// Crear el rodeo (<c>siDefecto</c>) de un defecto desde la falla: encuentra en el camino (o en los bloques que usa) el
/// paso que falló, por su nombre, su acción y su selector, y le agrega el rodeo tocando sólo ese pedazo del archivo.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static partial class RodeosDeDefectos
{
    private static readonly JsonSerializerOptions Relajado = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Los pasos del camino que pueden ser el que falló: con esa acción, bajo un <c>paso</c> con ese nombre (el último que
    /// se anunció antes, como lo lleva el intérprete) y, si hay más de uno, con el mismo selector (lo que es plantilla
    /// coincide con cualquier valor). Recorre los dos lados de cada <c>si</c> y entra a los bloques; no entra a los rodeos.
    /// </summary>
    public static List<PasoParaRodeo> Buscar(CatalogoDeCaminos catalogo, string camino, string nombreDelPaso, string accion, JsonNode? selector)
    {
        var encontrados = new List<(PasoParaRodeo Paso, JsonObject Nodo)>();
        if (!catalogo.Caminos.TryGetValue(camino, out var delCaso))
        {
            return [];
        }
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? nombreActual = null;

        void Archivo(string archivo, int profundidad)
        {
            if (profundidad > 10 || !vistos.Add(archivo) || LeerNodo(archivo) is not JsonObject raiz || raiz["pasos"] is not JsonArray pasos)
            {
                return;
            }
            Recorrer(archivo, pasos, ["pasos"], profundidad);
        }

        void Recorrer(string archivo, JsonArray pasos, List<object> ruta, int profundidad)
        {
            for (var i = 0; i < pasos.Count; i++)
            {
                if (pasos[i] is not JsonObject paso)
                {
                    continue;
                }
                List<object> aca = [.. ruta, i];
                if (paso.Texto("paso") is { } nombre)
                {
                    nombreActual = nombre;
                }
                var deEste = CatalogoDeCaminos.AccionDe(paso);
                if (deEste == accion && nombreActual is not null && MismoNombre(nombreActual, nombreDelPaso))
                {
                    var rodeos = paso["siDefecto"] is JsonObject ya ? ya.Select(r => r.Key).ToList() : [];
                    encontrados.Add((new PasoParaRodeo(archivo, aca, accion, Compacto(SinRodeos(paso)), rodeos), paso));
                }
                if (deEste == "usar" && paso.Texto("usar") is { } bloque && catalogo.Bloques.TryGetValue(bloque, out var delBloque))
                {
                    Archivo(delBloque.Archivo, profundidad + 1);
                }
                foreach (var clave in new[] { "pasos", "sino" })
                {
                    if (paso[clave] is JsonArray internos)
                    {
                        Recorrer(archivo, internos, [.. aca, clave], profundidad);
                    }
                }
            }
        }

        Archivo(delCaso.Archivo, 0);
        if (encontrados.Count > 1 && selector is not null)
        {
            var mismoSelector = encontrados.Where(e => Coincide(e.Nodo[accion], selector)).ToList();
            if (mismoSelector.Count > 0)
            {
                encontrados = mismoSelector;
            }
        }
        return encontrados.Select(e => e.Paso).ToList();
    }

    /// <summary>El nombre del paso en el camino: si falló el rodeo mismo, el registro lo nombra «Paso (rodeo de DI-nnn)».</summary>
    public static string NombreDelPaso(string delRegistro) => RodeoEnElNombre().Replace(delRegistro, "");

    /// <summary>
    /// Lo que se propone como rodeo para la acción y la falla: elegir la primera opción si el combo no tiene la pedida,
    /// forzar el clic si otro elemento lo recibe y, si no, saltear el paso (una lista vacía).
    /// </summary>
    public static string Propuesta(string accion, string? motivo) => accion switch
    {
        "elegir" when motivo?.Contains("no tiene la opción") == true => """{ "posicion": 1 }""",
        "clic" or "dobleClic" when motivo?.Contains("otro elemento recibe") == true => """{ "forzar": true }""",
        _ => "[]",
    };

    /// <summary>
    /// Agrega <c>"siDefecto": { "DI-nnn": rodeo }</c> al paso (o el defecto al <c>siDefecto</c> que ya tiene), insertando
    /// el texto antes de la llave que lo cierra: el resto del archivo queda byte por byte como estaba. Devuelve el
    /// contenido de antes, para volver atrás si el camino no valida.
    /// </summary>
    public static byte[] Escribir(PasoParaRodeo paso, string defecto, string rodeo)
    {
        if (!NumeroDeDefecto().IsMatch(defecto))
        {
            throw new InvalidOperationException($"El defecto va como DI-nnn, no «{defecto}».");
        }
        JsonNode? nodo;
        try
        {
            nodo = JsonNode.Parse(rodeo, Camino.Nodos, Camino.Lectura);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"El rodeo no es un JSON válido: {ex.Message}");
        }
        if (nodo is not (JsonObject or JsonArray))
        {
            throw new InvalidOperationException("El rodeo es un objeto con las claves que cambian en el paso ({ \"posicion\": 1 }) o una lista de pasos ([] saltea el paso).");
        }
        if (paso.Rodeos.Contains(defecto, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"El paso ya tiene un rodeo para {defecto}: se cambia a mano en {Path.GetFileName(paso.Archivo)}.");
        }

        var original = File.ReadAllBytes(paso.Archivo);
        var bom = original.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? 3 : 0;
        var json = original.AsSpan(bom);
        var rodeoTexto = Compacto(nodo);
        // Con un siDefecto que ya rodea otro defecto, el nuevo va adentro de ese objeto; si no, el siDefecto entero.
        IReadOnlyList<object> destino = paso.Rodeos.Count > 0 ? paso.Ruta.Append("siDefecto").ToList() : paso.Ruta;
        var texto = paso.Rodeos.Count > 0
            ? $"{Quote(defecto)}: {rodeoTexto}"
            : $"\"siDefecto\": {{ {Quote(defecto)}: {rodeoTexto} }}";
        var cierre = CierreDelObjeto(json, destino)
            ?? throw new InvalidOperationException($"No encontré el paso en {Path.GetFileName(paso.Archivo)}: ¿cambió el archivo después de la corrida?");

        // Justo después del último valor, antes de los espacios y la llave: queda en la misma línea que el resto del paso.
        var despues = cierre;
        while (despues > 0 && json[despues - 1] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            despues--;
        }
        var vacio = despues > 0 && json[despues - 1] == (byte)'{';
        var insertar = Encoding.UTF8.GetBytes(vacio ? $" {texto} " : $", {texto}");
        var nuevo = new byte[original.Length + insertar.Length];
        original.AsSpan(0, bom + despues).CopyTo(nuevo);
        insertar.CopyTo(nuevo.AsSpan(bom + despues));
        original.AsSpan(bom + despues).CopyTo(nuevo.AsSpan(bom + despues + insertar.Length));
        File.WriteAllBytes(paso.Archivo, nuevo);
        return original;
    }

    /// <summary>El JSON en una línea, con espacios como los caminos: <c>{ "posicion": 1 }</c>, <c>[ { "tecla": "Escape" } ]</c>.</summary>
    public static string Compacto(JsonNode? nodo) => nodo switch
    {
        JsonObject { Count: 0 } => "{}",
        JsonObject objeto => $"{{ {string.Join(", ", objeto.Select(p => $"{Quote(p.Key)}: {Compacto(p.Value)}"))} }}",
        JsonArray { Count: 0 } => "[]",
        JsonArray lista => $"[ {string.Join(", ", lista.Select(Compacto))} ]",
        null => "null",
        _ => nodo.ToJsonString(Relajado),
    };

    /// <summary>La posición (en los bytes sin BOM) de la llave que cierra el objeto de <paramref name="ruta"/>, o null.</summary>
    internal static int? CierreDelObjeto(ReadOnlySpan<byte> json, IReadOnlyList<object> ruta)
    {
        var lector = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        // Cada contenedor abierto: el segmento por el que se llegó a él y, si es una lista, el índice del próximo elemento.
        var pila = new List<(object? Segmento, bool EsLista, int Siguiente)>();
        string? propiedad = null;

        object? Segmento()
        {
            if (pila.Count == 0)
            {
                return null;
            }
            var tope = pila[^1];
            if (!tope.EsLista)
            {
                return propiedad;
            }
            pila[^1] = tope with { Siguiente = tope.Siguiente + 1 };
            return tope.Siguiente;
        }

        bool EnLaRuta()
        {
            if (pila.Count - 1 != ruta.Count)
            {
                return false;
            }
            for (var i = 0; i < ruta.Count; i++)
            {
                if (!Equals(pila[i + 1].Segmento, ruta[i]))
                {
                    return false;
                }
            }
            return true;
        }

        while (lector.Read())
        {
            switch (lector.TokenType)
            {
                case JsonTokenType.PropertyName:
                    propiedad = lector.GetString();
                    break;
                case JsonTokenType.StartObject:
                case JsonTokenType.StartArray:
                    pila.Add((Segmento(), lector.TokenType == JsonTokenType.StartArray, 0));
                    break;
                case JsonTokenType.EndObject:
                    if (EnLaRuta())
                    {
                        return (int)lector.TokenStartIndex;
                    }
                    pila.RemoveAt(pila.Count - 1);
                    break;
                case JsonTokenType.EndArray:
                    pila.RemoveAt(pila.Count - 1);
                    break;
                default:
                    Segmento();
                    break;
            }
        }
        return null;
    }

    private static JsonNode? LeerNodo(string archivo)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(archivo), Camino.Nodos, Camino.Lectura);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    private static JsonObject SinRodeos(JsonObject paso)
    {
        var copia = (JsonObject)paso.DeepClone();
        copia.Remove("siDefecto");
        return copia;
    }

    /// <summary>El nombre del camino (que puede tener <c>{dato}</c>) contra el que quedó en el registro, ya resuelto.</summary>
    private static bool MismoNombre(string plantilla, string resuelto) =>
        plantilla.Contains('{')
            ? Regex.IsMatch(resuelto, $"^{string.Join(".*", Llaves().Split(plantilla).Select(Regex.Escape))}$")
            : plantilla.Equals(resuelto, StringComparison.Ordinal);

    /// <summary>El selector del camino contra el del registro: igual, salvo los textos con <c>{dato}</c>, que valen cualquier cosa.</summary>
    private static bool Coincide(JsonNode? plantilla, JsonNode? resuelto) => (plantilla, resuelto) switch
    {
        (JsonObject a, JsonObject b) => a.Count == b.Count && a.All(p => b.ContainsKey(p.Key) && Coincide(p.Value, b[p.Key])),
        (JsonArray a, JsonArray b) => a.Count == b.Count && a.Zip(b).All(x => Coincide(x.First, x.Second)),
        (JsonValue a, _) when a.TryGetValue<string>(out var texto) && texto.Contains('{') => true,
        _ => JsonNode.DeepEquals(plantilla, resuelto),
    };

    private static string Quote(string texto) => JsonSerializer.Serialize(texto, Relajado);

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Llaves();

    [GeneratedRegex(@"^DI-\d+$")]
    private static partial Regex NumeroDeDefecto();

    [GeneratedRegex(@"\s\(rodeo de DI-\d+\)$")]
    private static partial Regex RodeoEnElNombre();
}
