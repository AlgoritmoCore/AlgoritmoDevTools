using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// Un archivo de <c>Casos\</c>: qué camino recorre, con qué datos y qué tiene que pasar. Mismo formato que
/// <c>_pruebas-ui</c> (Infra\Caso.cs), para que un caso migre copiando el archivo.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed partial class Caso
{
    public required string Nombre { get; init; }
    public required string Archivo { get; init; }
    public required string Camino { get; init; }
    public string? Descripcion { get; init; }
    public IReadOnlyList<string> Cp { get; init; } = [];

    /// <summary>Se puede volver a correr igual: no graba ni consume pendientes o saldos que otro caso necesite.</summary>
    public bool Repetible { get; init; }

    /// <summary>Cambia datos por fuera del camino: con paralelo corre solo.</summary>
    public bool Exclusivo { get; init; }

    /// <summary>El defecto que el caso reproduce ("DI-002"): cuando pasa, el corredor avisa que se corrigió.</summary>
    public string? DefectoConocido { get; init; }

    public JsonObject Datos { get; init; } = [];
    public JsonObject Esperado { get; init; } = [];

    /// <summary>Los items que pidieron el caso: el de su carpeta (<c>_items\USER200177\</c>) y los de "items".</summary>
    public IReadOnlyList<string> Items { get; init; } = [];

    /// <summary>Los .sql que corre antes de los pasos de un tramo (<c>"sql"</c>); vacía si no trae.</summary>
    public IReadOnlyList<SqlDeTramo> Sql { get; init; } = [];

    public string Carpeta => Path.GetDirectoryName(Archivo)!;

    /// <summary>El tramo hasta el que corre el caso, o null si corre entero (y graba, si el camino graba).</summary>
    public string? Hasta => Datos.Texto("hasta");

    /// <summary>El mismo caso corriendo hasta otro tramo; con null, entero (sin <c>hasta</c>).</summary>
    public Caso ConHasta(string? tramo)
    {
        var datos = (JsonObject)Datos.DeepClone();
        datos.Remove("hasta");
        if (tramo is not null)
        {
            datos["hasta"] = tramo;
        }
        return new Caso
        {
            Nombre = Nombre,
            Archivo = Archivo,
            Camino = Camino,
            Descripcion = Descripcion,
            Cp = Cp,
            Repetible = Repetible,
            Exclusivo = Exclusivo,
            DefectoConocido = DefectoConocido,
            Datos = datos,
            Esperado = Esperado,
            Items = Items,
            Sql = Sql,
        };
    }

    /// <summary>El item de una carpeta (la última que se llama como uno), o null si no está en una.</summary>
    public static string? ItemDe(string ruta) =>
        ruta.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).LastOrDefault(EsItem().IsMatch)?.ToUpperInvariant();

    /// <summary>Los items de un archivo de caso sin armar el caso entero; si el JSON no se lee, sólo el de la carpeta.</summary>
    public static IReadOnlyList<string> ItemsDe(string archivo)
    {
        try
        {
            var raiz = JsonNode.Parse(File.ReadAllText(archivo), Lenguaje.Camino.Nodos, Lenguaje.Camino.Lectura) as JsonObject;
            return ItemsDe(raiz, archivo);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
        {
            return ItemDe(Path.GetDirectoryName(archivo)!) is { } item ? [item] : [];
        }
    }

    // "USER#200177" y "user200177" quedan como USER200177, que es como se piden al correr.
    private static List<string> ItemsDe(JsonObject? raiz, string archivo)
    {
        var items = new List<string>();
        if (ItemDe(Path.GetDirectoryName(archivo)!) is { } deLaCarpeta)
        {
            items.Add(deLaCarpeta);
        }
        if (raiz?["items"] is JsonArray lista)
        {
            foreach (var item in lista.Select(i => i?.GetValue<string>()?.Replace("#", "").Trim().ToUpperInvariant()))
            {
                if (item is { Length: > 0 } && !items.Contains(item))
                {
                    items.Add(item);
                }
            }
        }
        return items;
    }

    public static Caso Leer(string archivo)
    {
        JsonObject raiz;
        try
        {
            raiz = JsonNode.Parse(File.ReadAllText(archivo), Lenguaje.Camino.Nodos, Lenguaje.Camino.Lectura) as JsonObject
                ?? throw new ErrorDeCamino(archivo, 1, "no es un objeto JSON");
        }
        catch (JsonException ex)
        {
            throw new ErrorDeCamino(archivo, ex.LineNumber + 1, ex.Message);
        }

        return new Caso
        {
            Nombre = Path.GetFileNameWithoutExtension(archivo),
            Archivo = archivo,
            Camino = raiz.Texto("camino") ?? "",
            Descripcion = raiz.Texto("descripcion"),
            Cp = raiz["cp"] is JsonArray cp ? cp.Select(c => c?.GetValue<string>() ?? "").ToList() : [],
            Repetible = raiz.Booleano("repetible"),
            Exclusivo = raiz.Booleano("exclusivo"),
            DefectoConocido = raiz.Texto("defectoConocido"),
            Items = ItemsDe(raiz, archivo),
            Sql = SqlDeTramo.Leer(raiz["sql"]),
            Datos = raiz["datos"] as JsonObject is { } datos ? (JsonObject)datos.DeepClone() : [],
            Esperado = raiz["esperado"] as JsonObject is { } esperado ? (JsonObject)esperado.DeepClone() : [],
        };
    }

    /// <summary>El ámbito raíz del caso: sus datos, <c>esperado</c>, la fecha y la marca de la corrida.</summary>
    public Ambito Ambito(string corrida, Camino? camino = null)
    {
        var ambito = new Ambito { Corrida = corrida };
        if (camino is not null)
        {
            foreach (var (clave, definicion) in camino.Datos.Where(d => d.Value.PorDefecto is not null))
            {
                ambito.Definir(clave, definicion.PorDefecto!.DeepClone());
            }
        }
        foreach (var (clave, valor) in Datos)
        {
            ambito.Definir(clave, valor?.DeepClone());
        }
        ambito.Definir("esperado", Esperado.DeepClone());
        return ambito;
    }

    [GeneratedRegex(@"^(USER|BUG)\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex EsItem();
}
