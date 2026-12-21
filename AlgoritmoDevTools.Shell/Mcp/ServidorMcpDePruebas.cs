using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using AlgoritmoDevTools.Tools.PruebasUI.Services.Mcp;

namespace AlgoritmoDevTools.Shell.Mcp;

/// <summary>
/// El lado DevTools del pipe: atiende los pedidos del proceso <c>--mcp</c> con <see cref="AtencionDelMcp"/>. Arranca con
/// la ventana principal y se corta al cerrarla. Atiende un cliente a la vez (Claude Code abre un <c>--mcp</c> por sesión;
/// el segundo espera) y sólo el usuario de Windows que abrió DevTools puede conectarse: no hay puerto ni token.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
internal sealed class ServidorMcpDePruebas : IDisposable
{
    private readonly AtencionDelMcp _atencion;
    private readonly CancellationTokenSource _corte = new();

    public ServidorMcpDePruebas(AtencionDelMcp atencion)
    {
        _atencion = atencion;
        _ = Task.Run(() => AtenderAsync(_corte.Token));
    }

    private async Task AtenderAsync(CancellationToken cancelacion)
    {
        var nombre = CanalDelMcp.NombreDelPipeDeEsteDevTools;
        while (!cancelacion.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = Crear(nombre);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Otro DevTools de la misma carpeta ya tiene el pipe (dos copias de Debug): el MCP habla con ése.
                return;
            }
            await using (pipe)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(cancelacion);
                    using var lector = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);
                    await using var escritor = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n", AutoFlush = true };
                    while (await lector.ReadLineAsync(cancelacion) is { } linea)
                    {
                        var respuesta = CanalDelMcp.Leer<PedidoDelMcp>(linea) is { } pedido
                            ? await _atencion.AtenderAsync(pedido, cancelacion)
                            : new RespuestaDelMcp(0, false, Error: CodigosDelMcp.Argumentos, Detalle: "Pedido vacío.");
                        await escritor.WriteLineAsync(CanalDelMcp.Serializar(respuesta).AsMemory(), cancelacion);
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
                {
                    // El --mcp se cerró a mitad de un pedido, o mandó algo que no es JSON: se espera al próximo.
                }
            }
        }
    }

    /// <summary>Un pipe con acceso sólo para el usuario actual y una sola instancia: el segundo cliente espera su turno.</summary>
    private static NamedPipeServerStream Crear(string nombre)
    {
        var seguridad = new PipeSecurity();
        seguridad.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(nombre, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, seguridad);
    }

    public void Dispose()
    {
        _corte.Cancel();
        _corte.Dispose();
    }
}
