using System.Diagnostics;
using System.Text;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services.Mcp;

/// <summary>
/// Si el MCP está registrado en Claude Code con este DevTools; <c>Registrado</c> null si no se pudo saber. <c>HayRegistro</c> es
/// que exista un <c>devtools</c> en Claude Code, con este ejecutable o con otro: es lo que se puede desinstalar.
/// </summary>
public sealed record EstadoDelRegistro(bool? Registrado, bool ClaudeEncontrado, string Detalle, bool HayRegistro = false);

/// <summary>
/// El registro del MCP en Claude Code, con el CLI <c>claude</c>: <c>claude mcp get devtools</c> para saber si está y con qué
/// ejecutable, y <c>claude mcp add --scope user devtools -- "&lt;DevTools.exe&gt;" --mcp</c> para registrarlo. Va por
/// <c>cmd</c> para que encuentre el <c>claude.cmd</c> que instala npm igual que un <c>claude.exe</c>.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
public static class RegistroEnClaudeCode
{
    public const string NombreDelServidor = "devtools";

    /// <summary>El verbo con que Claude Code lanza el servidor: <c>DevTools.exe --mcp</c>.</summary>
    public const string Verbo = "--mcp";

    // cmd devuelve 9009 cuando no encuentra el comando.
    private const int ComandoNoEncontrado = 9009;

    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(60);

    /// <summary>El ejecutable que se registra: el de este DevTools.</summary>
    public static string Ejecutable => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "DevTools.exe");

    public static async Task<EstadoDelRegistro> EstadoAsync(CancellationToken cancelacion = default)
    {
        var (codigo, salida) = await ClaudeAsync($"mcp get {NombreDelServidor}", cancelacion);
        if (codigo == ComandoNoEncontrado)
        {
            return new(null, false, "Claude Code no encontrado: «claude» no está en el PATH de DevTools.");
        }
        if (codigo != 0)
        {
            return new(false, true, $"No está registrado. «Registrar en Claude Code» lo deja como {NombreDelServidor} (--scope user) con {Ejecutable}.");
        }
        return salida.Contains(Ejecutable, StringComparison.OrdinalIgnoreCase)
            ? new(true, true, $"Registrado como {NombreDelServidor} con {Ejecutable}. En Claude Code, /mcp lo muestra.", HayRegistro: true)
            : new(false, true, $"Registrado como {NombreDelServidor} con otro ejecutable. «Registrar en Claude Code» lo cambia por {Ejecutable}.", HayRegistro: true);
    }

    /// <summary>
    /// Lo saca de Claude Code (<c>claude mcp remove devtools --scope user</c>), apunte a este ejecutable o a otro. Las sesiones
    /// de Claude Code ya abiertas lo siguen teniendo hasta que se cierran. Devuelve el estado que queda.
    /// </summary>
    public static async Task<EstadoDelRegistro> DesinstalarAsync(CancellationToken cancelacion = default)
    {
        var antes = await EstadoAsync(cancelacion);
        if (!antes.HayRegistro)
        {
            return antes;
        }
        var (codigo, salida) = await ClaudeAsync($"mcp remove {NombreDelServidor} --scope user", cancelacion);
        if (codigo != 0)
        {
            return antes with { Detalle = $"claude mcp remove falló: {salida.Trim()}" };
        }
        return await EstadoAsync(cancelacion);
    }

    /// <summary>Lo registra con este DevTools; si ya estaba con otro ejecutable, primero lo saca. Devuelve el estado que queda.</summary>
    public static async Task<EstadoDelRegistro> RegistrarAsync(CancellationToken cancelacion = default)
    {
        var antes = await EstadoAsync(cancelacion);
        if (!antes.ClaudeEncontrado || antes.Registrado == true)
        {
            return antes;
        }
        // Si estaba con otro ejecutable, add falla por nombre repetido: se saca antes. Si no estaba, remove falla y no importa.
        await ClaudeAsync($"mcp remove {NombreDelServidor} --scope user", cancelacion);
        var (codigo, salida) = await ClaudeAsync($"mcp add --scope user {NombreDelServidor} -- \"{Ejecutable}\" {Verbo}", cancelacion);
        if (codigo != 0)
        {
            return new(false, true, $"claude mcp add falló: {salida.Trim()}");
        }
        return await EstadoAsync(cancelacion);
    }

    private static async Task<(int Codigo, string Salida)> ClaudeAsync(string argumentos, CancellationToken cancelacion)
    {
        var inicio = new ProcessStartInfo("cmd.exe", $"/d /s /c \"claude {argumentos}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var proceso = Process.Start(inicio) ?? throw new InvalidOperationException("No arrancó cmd.exe.");
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelacion);
        limite.CancelAfter(Espera);
        var salida = proceso.StandardOutput.ReadToEndAsync(limite.Token);
        var error = proceso.StandardError.ReadToEndAsync(limite.Token);
        try
        {
            await proceso.WaitForExitAsync(limite.Token);
        }
        catch (OperationCanceledException) when (!cancelacion.IsCancellationRequested)
        {
            proceso.Kill(entireProcessTree: true);
            return (-1, $"claude {argumentos} no terminó en {Espera.TotalSeconds:0} s.");
        }
        return (proceso.ExitCode, await salida + await error);
    }
}
