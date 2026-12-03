using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlgoritmoDevTools.Tools.PruebasUI.Motor;

/// <summary>Un paso del registro: qué se hizo, sobre qué, cuánto tardó, cuántas veces se reintentó y qué pasó.</summary>
public sealed class EntradaDeRegistro
{
    public int N { get; init; }
    public required string Paso { get; init; }
    public required string Tipo { get; init; }
    public JsonNode? Selector { get; init; }
    public DateTime Inicio { get; init; }
    public long Ms { get; set; }
    public int Intentos { get; set; }
    public List<string> Esperando { get; } = [];
    public PuntoDeAccion? Punto { get; set; }
    public string Resultado { get; set; } = "ok";
    public string? Motivo { get; set; }
    public List<string> Consola { get; } = [];
    public List<string> Red { get; } = [];
    public List<string> Capturas { get; } = [];
}

/// <summary>
/// El registro de pasos de un caso, con la forma de la traza de Playwright: por cada paso, captura antes, en el momento
/// de la acción (con el elemento marcado) y después, cuántos intentos llevó, y la consola y la red de ese tramo. Queda en
/// <c>registro.json</c> en la carpeta del caso; la pantalla lo muestra como línea de tiempo.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class RegistroDePasos(string carpeta)
{
    private static readonly JsonSerializerOptions Formato = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        // Las listas de la entrada son de sólo lectura: al leer el registro se llenan en lugar de reemplazarse.
        PreferredObjectCreationHandling = System.Text.Json.Serialization.JsonObjectCreationHandling.Populate,
    };

    private readonly List<EntradaDeRegistro> _entradas = [];
    private EntradaDeRegistro? _actual;

    public string Carpeta => carpeta;

    public IReadOnlyList<EntradaDeRegistro> Entradas => _entradas;

    public EntradaDeRegistro? Actual => _actual;

    public async Task<EntradaDeRegistro> EmpezarAsync(Pestania? pestania, string paso, string tipo, JsonNode? selector, CancellationToken cancelacion)
    {
        Directory.CreateDirectory(carpeta);
        _actual = new EntradaDeRegistro { N = _entradas.Count + 1, Paso = paso, Tipo = tipo, Selector = selector?.DeepClone(), Inicio = DateTime.UtcNow };
        _entradas.Add(_actual);
        pestania?.VaciarConsola();
        if (pestania is not null && EsAccion(tipo))
        {
            await GuardarCapturaAsync(pestania, "antes", cancelacion);
        }
        return _actual;
    }

    public void Intento(string estado)
    {
        if (_actual is null)
        {
            return;
        }
        _actual.Intentos++;
        if (estado != "ok" && !_actual.Esperando.Contains(estado))
        {
            _actual.Esperando.Add(estado);
        }
    }

    public async Task CapturarAccionAsync(Pestania pestania, PuntoDeAccion punto, CancellationToken cancelacion)
    {
        if (_actual is null)
        {
            return;
        }
        _actual.Punto = punto;
        await GuardarCapturaAsync(pestania, "accion", cancelacion);
    }

    public async Task TerminarAsync(Pestania? pestania, Exception? falla, CancellationToken cancelacion)
    {
        if (_actual is null)
        {
            return;
        }
        _actual.Ms = (long)(DateTime.UtcNow - _actual.Inicio).TotalMilliseconds;
        if (falla is not null)
        {
            _actual.Resultado = "falla";
            _actual.Motivo = falla.Message;
        }
        if (pestania is not null)
        {
            _actual.Consola.AddRange(pestania.Consola.Select(l => $"{l.Tipo}: {l.Texto}"));
            _actual.Red.AddRange(pestania.Red.Select(l => $"{l.Tipo} {l.Texto}"));
            if (EsAccion(_actual.Tipo) || falla is not null)
            {
                await GuardarCapturaAsync(pestania, "despues", CancellationToken.None);
            }
        }
        await GuardarAsync();
        _actual = null;
    }

    public Task GuardarAsync() =>
        File.WriteAllTextAsync(Path.Combine(carpeta, "registro.json"), JsonSerializer.Serialize(_entradas, Formato));

    public static IReadOnlyList<EntradaDeRegistro> Leer(string carpeta)
    {
        var archivo = Path.Combine(carpeta, "registro.json");
        return File.Exists(archivo)
            ? JsonSerializer.Deserialize<List<EntradaDeRegistro>>(File.ReadAllText(archivo), Formato) ?? []
            : [];
    }

    private static bool EsAccion(string tipo) => tipo is "clic" or "dobleClic" or "pasar" or "tipear" or "numero" or "fecha" or "elegir" or "buscar" or "tecla" or "navegar";

    private async Task GuardarCapturaAsync(Pestania pestania, string momento, CancellationToken cancelacion)
    {
        try
        {
            var nombre = $"{_actual!.N:00}-{momento}.png";
            await File.WriteAllBytesAsync(Path.Combine(carpeta, nombre), await pestania.CapturarAsync(cancelacion), cancelacion);
            _actual.Capturas.Add(nombre);
        }
        catch (Exception) when (!cancelacion.IsCancellationRequested)
        {
            // Una captura que no sale no puede tapar la falla verdadera del paso.
        }
    }
}
