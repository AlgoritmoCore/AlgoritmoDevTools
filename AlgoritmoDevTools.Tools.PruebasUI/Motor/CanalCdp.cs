using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlgoritmoDevTools.Tools.PruebasUI.Motor;

/// <summary>Un evento de CDP: el método, la pestaña que lo mandó (null si es del browser) y sus parámetros.</summary>
public sealed record EventoCdp(string Metodo, string? Sesion, JsonElement Parametros);

/// <summary>El browser respondió un comando con error.</summary>
public sealed class ErrorCdp(string metodo, string mensaje) : Exception($"{metodo}: {mensaje}")
{
    public string Metodo { get; } = metodo;
}

/// <summary>
/// Comandos y eventos de Chrome DevTools Protocol sobre un transporte. Cada comando lleva un id y espera su respuesta;
/// los eventos se reparten a quien esté escuchando. Una pestaña es una sesión: sus comandos llevan su <c>sessionId</c>.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class CanalCdp : IAsyncDisposable
{
    private readonly ITransporteCdp _transporte;
    private readonly ConcurrentDictionary<int, (string Metodo, TaskCompletionSource<JsonElement> Respuesta)> _pendientes = new();
    private int _ultimoId;

    public CanalCdp(ITransporteCdp transporte)
    {
        _transporte = transporte;
        _transporte.Mensaje += Recibir;
        _transporte.Cerrado += AlCerrar;
        _transporte.Iniciar();
    }

    public string Transporte => _transporte.Descripcion;

    public bool Cerrado { get; private set; }

    /// <summary>Todos los métodos que se mandaron, en orden: es lo que permite verificar que el login no escuchó la página.</summary>
    public ConcurrentQueue<string> MetodosEnviados { get; } = new();

    public event Action<EventoCdp>? Evento;

    public event Action<Exception?>? AlCerrarse;

    public async Task<JsonElement> EnviarAsync(string metodo, object? parametros = null, string? sesion = null, CancellationToken cancelacion = default, int timeoutMs = 60000)
    {
        if (Cerrado)
        {
            throw new InvalidOperationException("El browser de pruebas se cerró.");
        }

        var id = Interlocked.Increment(ref _ultimoId);
        var respuesta = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendientes[id] = (metodo, respuesta);

        var mensaje = new JsonObject { ["id"] = id, ["method"] = metodo };
        if (parametros is not null)
        {
            mensaje["params"] = parametros as JsonNode ?? JsonSerializer.SerializeToNode(parametros);
        }
        if (sesion is not null)
        {
            mensaje["sessionId"] = sesion;
        }

        MetodosEnviados.Enqueue(metodo);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelacion);
        limite.CancelAfter(timeoutMs);
        using var registro = limite.Token.Register(() => respuesta.TrySetCanceled(limite.Token));
        try
        {
            await _transporte.EnviarAsync(mensaje.ToJsonString(), limite.Token);
            return await respuesta.Task;
        }
        catch (OperationCanceledException) when (!cancelacion.IsCancellationRequested)
        {
            throw new TimeoutException($"{metodo} no respondió en {timeoutMs / 1000} s.");
        }
        finally
        {
            _pendientes.TryRemove(id, out _);
        }
    }

    /// <summary>Espera el próximo evento que cumpla la condición.</summary>
    public async Task<EventoCdp> EsperarEventoAsync(Func<EventoCdp, bool> condicion, int timeoutMs, CancellationToken cancelacion = default)
    {
        var llegado = new TaskCompletionSource<EventoCdp>(TaskCreationOptions.RunContinuationsAsynchronously);
        void AlLlegar(EventoCdp evento)
        {
            if (condicion(evento))
            {
                llegado.TrySetResult(evento);
            }
        }

        Evento += AlLlegar;
        try
        {
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelacion);
            limite.CancelAfter(timeoutMs);
            using var registro = limite.Token.Register(() => llegado.TrySetCanceled());
            return await llegado.Task;
        }
        catch (OperationCanceledException) when (!cancelacion.IsCancellationRequested)
        {
            throw new TimeoutException($"No llegó el evento esperado en {timeoutMs / 1000} s.");
        }
        finally
        {
            Evento -= AlLlegar;
        }
    }

    private void Recibir(string texto)
    {
        JsonElement raiz;
        try
        {
            using var documento = JsonDocument.Parse(texto);
            raiz = documento.RootElement.Clone();
        }
        catch (JsonException)
        {
            return;
        }

        if (raiz.TryGetProperty("id", out var id) && _pendientes.TryGetValue(id.GetInt32(), out var pendiente))
        {
            if (raiz.TryGetProperty("error", out var error))
            {
                var detalle = error.TryGetProperty("message", out var m) ? m.GetString() : error.ToString();
                pendiente.Respuesta.TrySetException(new ErrorCdp(pendiente.Metodo, detalle ?? "error"));
                return;
            }
            pendiente.Respuesta.TrySetResult(raiz.TryGetProperty("result", out var resultado) ? resultado : default);
            return;
        }

        if (raiz.TryGetProperty("method", out var metodo))
        {
            var sesion = raiz.TryGetProperty("sessionId", out var s) ? s.GetString() : null;
            var parametros = raiz.TryGetProperty("params", out var p) ? p : default;
            try
            {
                Evento?.Invoke(new EventoCdp(metodo.GetString() ?? "", sesion, parametros));
            }
            catch (Exception)
            {
                // Un oyente que falla no puede cortar la lectura del resto de los mensajes.
            }
        }
    }

    private void AlCerrar(Exception? error)
    {
        Cerrado = true;
        foreach (var pendiente in _pendientes.Values)
        {
            pendiente.Respuesta.TrySetException(new InvalidOperationException("El browser de pruebas se cerró.", error));
        }
        AlCerrarse?.Invoke(error);
    }

    public ValueTask DisposeAsync() => _transporte.DisposeAsync();
}
