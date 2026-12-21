using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services.Mcp;

/// <summary>Un pedido del proceso <c>--mcp</c> al DevTools abierto: una herramienta y sus argumentos.</summary>
public sealed record PedidoDelMcp(int Id, string Herramienta, JsonObject? Argumentos);

/// <summary>La respuesta: <c>Ok</c> con su <c>Resultado</c>, o un <c>Error</c> con código estable y un <c>Detalle</c> en español.</summary>
public sealed record RespuestaDelMcp(int Id, bool Ok, JsonNode? Resultado = null, string? Error = null, string? Detalle = null);

/// <summary>Un error de una herramienta con su código estable (<see cref="CodigosDelMcp"/>).</summary>
public sealed class ErrorDelMcp(string codigo, string detalle) : Exception(detalle)
{
    public string Codigo { get; } = codigo;
}

/// <summary>Los códigos de error que el MCP devuelve. Son estables: la skill <c>ejecutar-prueba</c> decide con ellos.</summary>
public static class CodigosDelMcp
{
    public const string Ocupado = "ocupado";
    public const string Rechazado = "rechazado";
    public const string NoValida = "no_valida";
    public const string FrontAjeno = "front_ajeno";
    public const string DevToolsNoResponde = "devtools_no_responde";
    public const string EntornoNoLevanta = PreparadorDelEntorno.NoLevanta;
    public const string NoEncontrado = "no_encontrado";
    public const string Argumentos = "argumentos";
    public const string Interno = "interno";
}

/// <summary>
/// El canal entre <c>DevTools.exe --mcp</c> y el DevTools abierto: un named pipe con una línea JSON por mensaje. El
/// nombre lleva un hash de la carpeta del ejecutable, así el <c>--mcp</c> del DevTools instalado habla con el instalado y
/// el de una compilación de Debug con esa compilación, aunque estén los dos abiertos.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
public static class CanalDelMcp
{
    public const string Prefijo = "AlgoritmoDevTools.Mcp.";

    /// <summary>Camel case y sin escapar tildes: lo lee Claude, no un navegador.</summary>
    public static readonly JsonSerializerOptions Formato = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// <c>AlgoritmoDevTools.Mcp.&lt;hash&gt;</c>: los primeros 8 caracteres hex, en minúsculas, del SHA-256 de la carpeta
    /// en minúsculas y sin la barra final (la misma carpeta escrita de dos formas da el mismo nombre).
    /// </summary>
    public static string NombreDelPipe(string carpetaDelEjecutable)
    {
        var normalizada = Path.GetFullPath(carpetaDelEjecutable).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        return Prefijo + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalizada)))[..8];
    }

    /// <summary>El pipe de este DevTools: el que abre la ventana y al que se conecta su <c>--mcp</c>.</summary>
    public static string NombreDelPipeDeEsteDevTools => NombreDelPipe(AppContext.BaseDirectory);

    public static string Serializar<T>(T mensaje) => JsonSerializer.Serialize(mensaje, Formato);

    public static T? Leer<T>(string linea) => JsonSerializer.Deserialize<T>(linea, Formato);
}
