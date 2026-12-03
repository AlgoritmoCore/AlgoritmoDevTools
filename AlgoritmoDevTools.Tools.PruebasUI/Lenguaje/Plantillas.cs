using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

/// <summary>
/// Las variables visibles en un paso: los datos del caso, <c>esperado</c>, la variable de cada <c>repetir</c> y los
/// parámetros de un bloque. Un ámbito hijo ve las del padre.
/// </summary>
public sealed class Ambito(Ambito? padre = null)
{
    private readonly Dictionary<string, JsonNode?> _variables = new(StringComparer.OrdinalIgnoreCase);

    public string Corrida { get; init; } = padre?.Corrida ?? "";

    public DateTime Hoy { get; init; } = padre?.Hoy ?? DateTime.Today;

    public void Definir(string nombre, JsonNode? valor) => _variables[nombre] = valor;

    public bool Tiene(string nombre) => _variables.ContainsKey(nombre) || (padre?.Tiene(nombre) ?? false);

    /// <summary>El valor de "clave" o "objeto.campo.subcampo"; null si no existe.</summary>
    public JsonNode? Buscar(string ruta, out bool existe)
    {
        var partes = ruta.Split('.');
        if (!TryVariable(partes[0], out var actual))
        {
            existe = false;
            return null;
        }
        foreach (var parte in partes.Skip(1))
        {
            if (actual is JsonObject objeto && objeto.TryGetPropertyValue(parte, out var siguiente))
            {
                actual = siguiente;
                continue;
            }
            existe = false;
            return null;
        }
        existe = true;
        return actual;
    }

    private bool TryVariable(string nombre, out JsonNode? valor)
    {
        if (_variables.TryGetValue(nombre, out valor))
        {
            return true;
        }
        if (padre is not null)
        {
            return padre.TryVariable(nombre, out valor);
        }
        valor = null;
        return false;
    }
}

/// <summary>
/// Reemplaza <c>{dato}</c>, <c>{item.campo}</c>, <c>{esperado.clave}</c>, <c>{hoy}</c>, <c>{hoy+3}</c> y
/// <c>{corrida}</c> en los pasos. Un texto que es sólo "{dato}" toma el valor tal cual (un número, una lista, un sí/no):
/// así funcionan <c>si</c> y <c>repetir</c>.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static partial class Plantillas
{
    public static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-AR");

    /// <summary>Las variables que el motor define solo: no hace falta declararlas en <c>datos</c>.</summary>
    public static bool EsIncorporada(string ruta) => ruta == "corrida" || Hoy().IsMatch(ruta) || ruta.StartsWith("esperado.", StringComparison.OrdinalIgnoreCase) || ruta == "esperado";

    /// <summary>Las rutas de variable que aparecen en un nodo (sin las incorporadas), para validar el camino.</summary>
    public static IEnumerable<string> Referencias(JsonNode? nodo)
    {
        switch (nodo)
        {
            case JsonValue valor when valor.TryGetValue<string>(out var texto):
                foreach (Match m in Marcador().Matches(texto))
                {
                    if (!EsIncorporada(m.Groups[1].Value))
                    {
                        yield return m.Groups[1].Value;
                    }
                }
                break;
            case JsonObject objeto:
                foreach (var (_, hijo) in objeto)
                {
                    foreach (var r in Referencias(hijo))
                    {
                        yield return r;
                    }
                }
                break;
            case JsonArray lista:
                foreach (var hijo in lista)
                {
                    foreach (var r in Referencias(hijo))
                    {
                        yield return r;
                    }
                }
                break;
        }
    }

    /// <summary>Una copia del nodo con todas las variables reemplazadas. Una variable que no existe es error.</summary>
    public static JsonNode? Resolver(JsonNode? nodo, Ambito ambito)
    {
        switch (nodo)
        {
            case JsonValue valor when valor.TryGetValue<string>(out var texto):
                var sola = Marcador().Match(texto);
                if (sola.Success && sola.Length == texto.Length && !EsIncorporada(sola.Groups[1].Value))
                {
                    return Valor(sola.Groups[1].Value, ambito)?.DeepClone();
                }
                return JsonValue.Create(Texto(texto, ambito));
            case JsonObject objeto:
                var copia = new JsonObject();
                foreach (var (clave, hijo) in objeto)
                {
                    copia[clave] = Resolver(hijo, ambito);
                }
                return copia;
            case JsonArray lista:
                return new JsonArray(lista.Select(h => Resolver(h, ambito)).ToArray());
            default:
                return nodo?.DeepClone();
        }
    }

    /// <summary>Un texto con sus variables reemplazadas por su forma de texto.</summary>
    public static string Texto(string texto, Ambito ambito) => Marcador().Replace(texto, m =>
    {
        var ruta = m.Groups[1].Value;
        if (ruta == "corrida")
        {
            return ambito.Corrida;
        }
        if (Hoy().Match(ruta) is { Success: true } hoy)
        {
            var dias = hoy.Groups[1].Success ? int.Parse(hoy.Groups[1].Value) : 0;
            return ambito.Hoy.AddDays(dias).ToString("dd/MM/yyyy", Cultura);
        }
        return ComoTexto(Valor(ruta, ambito));
    });

    /// <summary>Un valor como se tipea en pantalla: los números con coma decimal y sin separador de miles.</summary>
    public static string ComoTexto(JsonNode? valor) => valor switch
    {
        null => "",
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v when v.TryGetValue<decimal>(out var d) => d.ToString("0.##########", Cultura),
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? "true" : "false",
        _ => valor.ToJsonString(),
    };

    /// <summary>Verdadero para true, "true", "sí", un número distinto de cero, un texto o una lista no vacíos.</summary>
    public static bool EsVerdadero(JsonNode? valor) => valor switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<decimal>(out var d) => d != 0,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0 && !s.Equals("false", StringComparison.OrdinalIgnoreCase) && s != "0" && !s.Equals("no", StringComparison.OrdinalIgnoreCase),
        JsonArray a => a.Count > 0,
        _ => true,
    };

    private static JsonNode? Valor(string ruta, Ambito ambito)
    {
        var valor = ambito.Buscar(ruta, out var existe);
        if (!existe)
        {
            // Lo esperado es opcional: un caso que no espera algo no lo declara ({esperado.mensaje} queda vacío).
            if (ruta.StartsWith("esperado.", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            throw new DatoFaltante(ruta);
        }
        return valor is JsonValue v && v.TryGetValue<string>(out var s) && Marcador().IsMatch(s)
            ? JsonValue.Create(Texto(s, ambito))
            : valor;
    }

    [GeneratedRegex(@"\{([A-Za-z_][\w]*(?:\.[A-Za-z_][\w]*)*(?:[+-]\d+)?)\}")]
    private static partial Regex Marcador();

    [GeneratedRegex(@"^hoy(?:([+-]\d+))?$")]
    private static partial Regex Hoy();
}

/// <summary>El caso no trae un dato que el paso necesita.</summary>
public sealed class DatoFaltante(string ruta) : Exception($"Falta el dato \"{ruta}\".")
{
    public string Ruta { get; } = ruta;
}

public static class JsonNodeExtensiones
{
    public static string? Texto(this JsonNode? nodo, string propiedad) =>
        nodo is JsonObject o && o.TryGetPropertyValue(propiedad, out var v) && v is JsonValue jv
            ? (jv.TryGetValue<string>(out var s) ? s : jv.ToJsonString())
            : null;

    public static bool Booleano(this JsonNode? nodo, string propiedad) =>
        nodo is JsonObject o && o.TryGetPropertyValue(propiedad, out var v) && v is JsonValue jv && jv.TryGetValue<bool>(out var b) && b;

    public static int? Entero(this JsonNode? nodo, string propiedad) =>
        nodo is JsonObject o && o.TryGetPropertyValue(propiedad, out var v) && v is JsonValue jv && jv.TryGetValue<int>(out var i) ? i : null;

    public static JsonElement Elemento(this JsonNode nodo) => JsonSerializer.SerializeToElement(nodo);
}
