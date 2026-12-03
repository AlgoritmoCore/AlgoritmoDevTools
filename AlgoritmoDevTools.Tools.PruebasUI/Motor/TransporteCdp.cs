using System.Net.WebSockets;
using System.Text;

namespace AlgoritmoDevTools.Tools.PruebasUI.Motor;

/// <summary>Por dónde viajan los mensajes de CDP: el pipe heredado o el WebSocket del puerto local.</summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public interface ITransporteCdp : IAsyncDisposable
{
    /// <summary>"pipe" o "puerto 127.0.0.1:NNNN", para el diagnóstico y el historial.</summary>
    string Descripcion { get; }

    event Action<string>? Mensaje;

    event Action<Exception?>? Cerrado;

    void Iniciar();

    Task EnviarAsync(string json, CancellationToken cancelacion);
}

/// <summary>
/// CDP por <c>--remote-debugging-pipe</c>: el browser lee del descriptor 3 y escribe en el 4, y cada mensaje termina en
/// un byte cero. No abre ningún puerto: sólo este proceso tiene los extremos del pipe.
/// </summary>
internal sealed class TransportePipe(Stream escritura, Stream lectura) : ITransporteCdp
{
    private readonly SemaphoreSlim _envio = new(1, 1);
    private readonly CancellationTokenSource _fin = new();

    public string Descripcion => "pipe";

    public event Action<string>? Mensaje;

    public event Action<Exception?>? Cerrado;

    public void Iniciar() => _ = Task.Run(LeerAsync);

    public async Task EnviarAsync(string json, CancellationToken cancelacion)
    {
        var bytes = Encoding.UTF8.GetBytes(json + "\0");
        await _envio.WaitAsync(cancelacion);
        try
        {
            await escritura.WriteAsync(bytes, cancelacion);
            await escritura.FlushAsync(cancelacion);
        }
        finally
        {
            _envio.Release();
        }
    }

    private async Task LeerAsync()
    {
        var buffer = new byte[64 * 1024];
        var pendiente = new MemoryStream();
        Exception? error = null;
        try
        {
            while (!_fin.IsCancellationRequested)
            {
                var leidos = await lectura.ReadAsync(buffer, _fin.Token);
                if (leidos == 0) break;
                var inicio = 0;
                for (var i = 0; i < leidos; i++)
                {
                    if (buffer[i] != 0) continue;
                    pendiente.Write(buffer, inicio, i - inicio);
                    Mensaje?.Invoke(Encoding.UTF8.GetString(pendiente.GetBuffer(), 0, (int)pendiente.Length));
                    pendiente.SetLength(0);
                    inicio = i + 1;
                }
                pendiente.Write(buffer, inicio, leidos - inicio);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            error = ex;
        }
        Cerrado?.Invoke(error);
    }

    public async ValueTask DisposeAsync()
    {
        _fin.Cancel();
        await escritura.DisposeAsync();
        await lectura.DisposeAsync();
    }
}

/// <summary>
/// CDP por el WebSocket de <c>--remote-debugging-port=0</c>: el puerto lo elige el browser y escucha sólo en 127.0.0.1.
/// Es la alternativa cuando el pipe no se puede armar; mientras vive el browser, otro proceso local podría conectarse.
/// </summary>
internal sealed class TransporteWebSocket(ClientWebSocket socket, int puerto) : ITransporteCdp
{
    private readonly SemaphoreSlim _envio = new(1, 1);
    private readonly CancellationTokenSource _fin = new();

    public string Descripcion => $"puerto 127.0.0.1:{puerto}";

    public event Action<string>? Mensaje;

    public event Action<Exception?>? Cerrado;

    public static async Task<TransporteWebSocket> ConectarAsync(int puerto, string ruta, CancellationToken cancelacion)
    {
        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.Zero;
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{puerto}{ruta}"), cancelacion);
        return new TransporteWebSocket(socket, puerto);
    }

    public void Iniciar() => _ = Task.Run(LeerAsync);

    public async Task EnviarAsync(string json, CancellationToken cancelacion)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        await _envio.WaitAsync(cancelacion);
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancelacion);
        }
        finally
        {
            _envio.Release();
        }
    }

    private async Task LeerAsync()
    {
        var buffer = new byte[64 * 1024];
        var mensaje = new MemoryStream();
        Exception? error = null;
        try
        {
            while (socket.State == WebSocketState.Open && !_fin.IsCancellationRequested)
            {
                var resultado = await socket.ReceiveAsync(buffer, _fin.Token);
                if (resultado.MessageType == WebSocketMessageType.Close) break;
                mensaje.Write(buffer, 0, resultado.Count);
                if (!resultado.EndOfMessage) continue;
                Mensaje?.Invoke(Encoding.UTF8.GetString(mensaje.GetBuffer(), 0, (int)mensaje.Length));
                mensaje.SetLength(0);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            error = ex;
        }
        Cerrado?.Invoke(error);
    }

    public ValueTask DisposeAsync()
    {
        _fin.Cancel();
        socket.Dispose();
        return ValueTask.CompletedTask;
    }
}
