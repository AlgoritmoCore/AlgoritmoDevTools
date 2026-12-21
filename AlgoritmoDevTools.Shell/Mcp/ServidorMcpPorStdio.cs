using System.ComponentModel;
using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Services.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Server;

namespace AlgoritmoDevTools.Shell.Mcp;

/// <summary>
/// <c>DevTools.exe --mcp</c>: el servidor MCP que lanza Claude Code, por stdio, con el SDK oficial. No corre pruebas: cada
/// herramienta se reenvía al DevTools abierto por el named pipe (<see cref="ClienteDelPipe"/>), que es el que tiene el
/// browser de pruebas, la sesión y la tanda. No abre ventana y no escribe nada en la salida estándar fuera del protocolo.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
internal static class ServidorMcpPorStdio
{
    public static void Ejecutar() => EjecutarAsync().GetAwaiter().GetResult();

    private static async Task EjecutarAsync()
    {
        // Vacío y no CreateApplicationBuilder: el de siempre suma el log por consola, que escribiría en la salida estándar
        // y rompería el protocolo.
        var constructor = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        constructor.Services.AddLogging();
        constructor.Services.AddSingleton<ClienteDelPipe>();
        constructor.Services
            .AddMcpServer(opciones => opciones.ServerInfo = new() { Name = RegistroEnClaudeCode.NombreDelServidor, Version = Application.ProductVersion })
            .WithStdioServerTransport()
            .WithTools<HerramientasDeDevTools>();
        await constructor.Build().RunAsync();
    }
}

/// <summary>
/// Las herramientas que ve Claude Code. Cada una arma sus argumentos y se los pasa tal cual al DevTools abierto; la
/// lógica vive en <see cref="AtencionDelMcp"/>. Un error vuelve como error de la herramienta, con su código estable
/// adelante (<c>ocupado: …</c>).
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
[McpServerToolType]
internal sealed class HerramientasDeDevTools(ClienteDelPipe cliente)
{
    [McpServerTool(Name = "ping", ReadOnly = true), Description("Comprueba que DevTools está abierto y contesta (lo abre si está cerrado). Devuelve el ejecutable y el pipe.")]
    public Task<string> Ping(CancellationToken cancelacion) => cliente.PedirAsync("ping", null, cancelacion);

    [McpServerTool(Name = "listar_casos", ReadOnly = true), Description("Lista los casos de prueba de pantalla del repo .pruebas-ui: pedido (el nombre con que se corre), carpeta, archivo, camino, si graba, sus tramos (marcas hasta) y el último resultado.")]
    public Task<string> ListarCasos(
        [Description("Un pedazo del nombre o de la ruta del caso, como el filtro del árbol de la pantalla. Vacío: todos.")] string? filtro = null,
        CancellationToken cancelacion = default) =>
        cliente.PedirAsync("listar_casos", Argumentos(("filtro", filtro)), cancelacion);

    [McpServerTool(Name = "validar", ReadOnly = true), Description("Valida casos y caminos sin correr nada: errores de esquema y de datos por archivo, con la ruta absoluta y el mensaje.")]
    public Task<string> Validar(
        [Description("Qué validar: un caso, una carpeta, un item (USER200177) o «todos». Vacío: todo el repo.")] string? pedido = null,
        CancellationToken cancelacion = default) =>
        cliente.PedirAsync("validar", Argumentos(("pedido", pedido)), cancelacion);

    [McpServerTool(Name = "correr"), Description("Arranca una tanda en DevTools y devuelve enseguida el id de la corrida; seguila con «estado». Antes de correr, DevTools levanta el back y el front si no corren (puede tardar más de 10 minutos). Lo que graba en la base pide confirmación en DevTools. Errores: ocupado, rechazado, no_valida, no_encontrado.")]
    public Task<string> Correr(
        [Description("Qué correr: el nombre de un caso, una carpeta de Casos, un item (USER200177) o «todos».")] string pedido,
        [Description("Marca hasta desde la que se sigue, en la pestaña que dejó parada el tramo anterior. Opcional.")] string? desde = null,
        [Description("Marca hasta en la que se frena. Opcional: sin ella, el hasta de cada caso.")] string? hasta = null,
        [Description("Modo lento: más pausa entre pasos.")] bool lento = false,
        [Description("Cada caso en su propio contexto del browser.")] bool aislado = false,
        CancellationToken cancelacion = default) =>
        cliente.PedirAsync("correr", Argumentos(("pedido", pedido), ("desde", desde), ("hasta", hasta), ("lento", lento), ("aislado", aislado)), cancelacion);

    [McpServerTool(Name = "estado", ReadOnly = true), Description("Cómo va la tanda en curso o una corrida anterior: actividad (PreparandoElEntorno, Arrancando, Corriendo, EsperandoLogin...), caso y paso en curso, resultado de cada caso y avisos. Con esperar_seg espera hasta ese tiempo y vuelve antes si la tanda termina.")]
    public Task<string> Estado(
        [Description("El id de la corrida que devolvió «correr». Vacío: la tanda en curso o la última.")] string? corrida = null,
        [Description("Segundos a esperar que la tanda termine, de 0 a 60.")] int? esperar_seg = null,
        CancellationToken cancelacion = default) =>
        cliente.PedirAsync("estado", Argumentos(("corrida", corrida), ("esperar_seg", esperar_seg)), cancelacion);

    [McpServerTool(Name = "detener"), Description("Detiene la tanda en curso.")]
    public Task<string> Detener(CancellationToken cancelacion) => cliente.PedirAsync("detener", null, cancelacion);

    [McpServerTool(Name = "leer_falla", ReadOnly = true), Description("Por qué falló un caso de una corrida: el paso, su tipo, selector, motivo e intentos, la consola y la red del paso, errores.txt, notificaciones.txt, qué cambió desde el último OK, los defectos que coinciden y las rutas absolutas de las capturas (PNG) del paso.")]
    public Task<string> LeerFalla(
        [Description("El id de la corrida.")] string corrida,
        [Description("El nombre del caso, como aparece en «estado».")] string caso,
        CancellationToken cancelacion = default) =>
        cliente.PedirAsync("leer_falla", Argumentos(("corrida", corrida), ("caso", caso)), cancelacion);

    [McpServerTool(Name = "estado_del_entorno", ReadOnly = true), Description("El entorno de la app: back (tye responde, servicios listos o no, con o sin watch), front (estado y si la app responde), si la sesión de pruebas está vigente, y el catálogo y los permisos de Seguridad.")]
    public Task<string> EstadoDelEntorno(CancellationToken cancelacion) => cliente.PedirAsync("estado_del_entorno", null, cancelacion);

    [McpServerTool(Name = "reiniciar_front"), Description("Reinicia el front de la app compilando, para tomar un cambio del front. No espera a que responda. Si el front lo levantó otro, devuelve front_ajeno.")]
    public Task<string> ReiniciarFront(CancellationToken cancelacion) => cliente.PedirAsync("reiniciar_front", null, cancelacion);

    private static JsonObject Argumentos(params (string Nombre, object? Valor)[] valores)
    {
        var argumentos = new JsonObject();
        foreach (var (nombre, valor) in valores)
        {
            argumentos[nombre] = valor switch
            {
                null => null,
                string texto when string.IsNullOrWhiteSpace(texto) => null,
                string texto => texto,
                bool si => si,
                int numero => numero,
                _ => valor.ToString(),
            };
        }
        return argumentos;
    }
}
