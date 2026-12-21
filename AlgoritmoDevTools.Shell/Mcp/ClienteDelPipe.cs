using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Services.Mcp;
using ModelContextProtocol;

namespace AlgoritmoDevTools.Shell.Mcp;

/// <summary>
/// El lado <c>--mcp</c> del pipe: manda cada pedido al DevTools abierto y espera su respuesta, de a uno. Se conecta en el
/// primer pedido (no al arrancar: Claude Code lanza el proceso también para revisar la conexión, y eso no tiene que abrir
/// DevTools). Si DevTools está cerrado, lo abre y reintenta cada medio segundo durante un minuto.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
internal sealed class ClienteDelPipe : IAsyncDisposable
{
    private static readonly TimeSpan EsperaDeDevTools = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan EntreIntentos = TimeSpan.FromMilliseconds(500);
    private static readonly System.Text.Json.JsonSerializerOptions Indentado = new(CanalDelMcp.Formato) { WriteIndented = true };

    private readonly SemaphoreSlim _deAUno = new(1, 1);
    private NamedPipeClientStream? _pipe;
    private StreamReader? _lector;
    private StreamWriter? _escritor;
    private int _ultimoId;

    /// <summary>Manda el pedido y devuelve el resultado como JSON indentado; un error lanza <see cref="McpException"/> con su código adelante.</summary>
    public async Task<string> PedirAsync(string herramienta, JsonObject? argumentos, CancellationToken cancelacion)
    {
        await _deAUno.WaitAsync(cancelacion);
        try
        {
            var respuesta = await IntercambiarAsync(new PedidoDelMcp(++_ultimoId, herramienta, argumentos), cancelacion);
            if (!respuesta.Ok)
            {
                throw new McpException($"{respuesta.Error}: {respuesta.Detalle}");
            }
            return respuesta.Resultado?.ToJsonString(Indentado) ?? "{}";
        }
        finally
        {
            _deAUno.Release();
        }
    }

    private async Task<RespuestaDelMcp> IntercambiarAsync(PedidoDelMcp pedido, CancellationToken cancelacion)
    {
        // Un segundo intento sólo si el pipe se cortó (DevTools se cerró y se volvió a abrir entre dos pedidos).
        for (var intento = 1; ; intento++)
        {
            await ConectarAsync(cancelacion);
            try
            {
                await _escritor!.WriteLineAsync(CanalDelMcp.Serializar(pedido).AsMemory(), cancelacion);
                await _escritor.FlushAsync(cancelacion);
                while (true)
                {
                    var linea = await _lector!.ReadLineAsync(cancelacion) ?? throw new IOException("DevTools cerró el pipe.");
                    // Una respuesta de un pedido anterior que se canceló: se descarta.
                    if (CanalDelMcp.Leer<RespuestaDelMcp>(linea) is { } respuesta && respuesta.Id == pedido.Id)
                    {
                        return respuesta;
                    }
                }
            }
            catch (IOException ex)
            {
                Cerrar();
                if (intento > 1)
                {
                    throw new McpException($"{CodigosDelMcp.DevToolsNoResponde}: se cortó el pipe con DevTools: {ex.Message}");
                }
            }
            catch (OperationCanceledException)
            {
                // La respuesta puede llegar igual: se cierra para no leerla como la del pedido siguiente.
                Cerrar();
                throw;
            }
        }
    }

    private async Task ConectarAsync(CancellationToken cancelacion)
    {
        if (_pipe is { IsConnected: true })
        {
            return;
        }
        Cerrar();
        var nombre = CanalDelMcp.NombreDelPipeDeEsteDevTools;
        var limite = DateTime.UtcNow + EsperaDeDevTools;
        var abierto = false;
        while (true)
        {
            // CurrentUserOnly: sólo se conecta a un pipe creado por este mismo usuario de Windows.
            var pipe = new NamedPipeClientStream(".", nombre, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.ConnectAsync((int)EntreIntentos.TotalMilliseconds * 2, cancelacion);
                _pipe = pipe;
                _lector = new StreamReader(pipe, new UTF8Encoding(false));
                _escritor = new StreamWriter(pipe, new UTF8Encoding(false)) { NewLine = "\n" };
                return;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                await pipe.DisposeAsync();
            }
            // Si el pipe existe, DevTools está abierto y atiende a otra sesión de Claude Code: se espera el turno sin abrir otro.
            if (!abierto && !File.Exists($@"\\.\pipe\{nombre}"))
            {
                AbrirDevTools();
                abierto = true;
            }
            if (DateTime.UtcNow > limite)
            {
                throw new McpException($"{CodigosDelMcp.DevToolsNoResponde}: DevTools no contestó en {EsperaDeDevTools.TotalSeconds:0} s por el pipe {nombre}. Abrilo a mano; si ya está abierto, puede estar atendiendo a otra sesión de Claude Code, o ser una versión sin el servidor MCP o de otra carpeta.");
            }
            await Task.Delay(EntreIntentos, cancelacion);
        }
    }

    /// <summary>
    /// Abre DevTools sin argumentos, con ShellExecute: así no hereda la entrada y la salida estándar de este proceso (que
    /// son las de Claude Code) y no queda colgado de él. Si ya hay una ventana abierta, VentanaUnica la trae al frente.
    /// </summary>
    private static void AbrirDevTools()
    {
        try
        {
            Process.Start(new ProcessStartInfo(RegistroEnClaudeCode.Ejecutable) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory })?.Dispose();
        }
        catch (Exception)
        {
            // Si no se puede abrir, el reintento termina en devtools_no_responde con el motivo.
        }
    }

    private void Cerrar()
    {
        try
        {
            // El escritor vacía su buffer al cerrarse: con el pipe cortado eso lanza, y no hay nada que salvar.
            _escritor?.Dispose();
        }
        catch (IOException)
        {
        }
        _lector?.Dispose();
        _pipe?.Dispose();
        _lector = null;
        _escritor = null;
        _pipe = null;
    }

    public ValueTask DisposeAsync()
    {
        Cerrar();
        return ValueTask.CompletedTask;
    }
}
