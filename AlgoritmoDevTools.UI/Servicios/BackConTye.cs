using System.Diagnostics;
using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.Tools.TyeServiceSelector.Services.Entorno;

namespace AlgoritmoDevTools.UI.Servicios;

/// <summary>
/// El back de la app para Pruebas de pantalla, sobre tye: corre si el panel de tye responde; si no, lo levanta con
/// <c>dev.ps1 run</c> compilando (aunque el Selector tenga tildado «Levantar sin compilar») y con o sin <c>--watch</c> según
/// la casilla del Selector, y espera a que todos los servicios estén <c>ready</c>.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
public sealed class BackConTye : IBackDeLaApp
{
    private readonly IProveedorDeEntorno _proveedor;
    private readonly Func<bool> _hayTyeCorriendo;
    private readonly Func<Process?> _levantar;
    private readonly TimeSpan _entreConsultas;

    /// <summary>El de DevTools: el panel de tye y <see cref="LanzadorDeTye"/>.</summary>
    public BackConTye(IProveedorDeEntorno proveedor)
        : this(proveedor, LanzadorDeTye.HayTyeCorriendo, () => new LanzadorDeTye().Levantar(sinCompilar: false), TimeSpan.FromSeconds(5))
    {
    }

    /// <summary>Con las piezas reemplazables, para probarlo sin tye.</summary>
    public BackConTye(IProveedorDeEntorno proveedor, Func<bool> hayTyeCorriendo, Func<Process?> levantar, TimeSpan entreConsultas)
    {
        _proveedor = proveedor;
        _hayTyeCorriendo = hayTyeCorriendo;
        _levantar = levantar;
        _entreConsultas = entreConsultas;
    }

    public bool ConWatch => LanzadorDeTye.ConWatch;

    public async Task<bool> CorriendoAsync(CancellationToken cancelacion) => (await _proveedor.ObtenerEstadoAsync(cancelacion)).Vivo;

    public async Task<string?> LevantarAsync(TimeSpan espera, CancellationToken cancelacion)
    {
        // Un tye que está arrancando (el panel todavía no contesta) no se lanza dos veces: se lo espera.
        if (!_hayTyeCorriendo() && _levantar() is null)
        {
            return "No se pudo abrir dev.ps1 run: el checkout de AlgoritmoCore no tiene el modelo de perfiles o PowerShell no arrancó.";
        }
        var limite = DateTime.UtcNow + espera;
        var ultimo = EntornoCompleto.Vacio;
        while (DateTime.UtcNow < limite)
        {
            await Task.Delay(_entreConsultas, cancelacion);
            ultimo = await _proveedor.ObtenerEstadoAsync(cancelacion);
            if (ultimo.Vivo && ultimo.Servicios.Count > 0 && ultimo.Servicios.All(s => s.Arriba))
            {
                return null;
            }
        }
        // La salida de dev.ps1 queda en su consola (no la captura DevTools): ahí está el error si el build falló.
        return !ultimo.Vivo
            ? $"El panel de tye no respondió en {espera.TotalMinutes:0} minutos. Si el build falló, el error está en la consola de dev.ps1."
            : $"En {espera.TotalMinutes:0} minutos no quedaron listos: {string.Join(", ", NoListos(ultimo))}. Mirá la consola de tye o Seq.";
    }

    public async Task<EstadoDelBack> EstadoAsync(CancellationToken cancelacion)
    {
        var entorno = await _proveedor.ObtenerEstadoAsync(cancelacion);
        return new EstadoDelBack(entorno.Vivo, entorno.Servicios.Count, entorno.Listos, NoListos(entorno));
    }

    private static List<string> NoListos(EntornoCompleto entorno) =>
        entorno.Servicios.Where(s => !s.Arriba).Select(s => string.IsNullOrEmpty(s.Estado) ? s.Nombre : $"{s.Nombre} ({s.Estado})").ToList();
}
