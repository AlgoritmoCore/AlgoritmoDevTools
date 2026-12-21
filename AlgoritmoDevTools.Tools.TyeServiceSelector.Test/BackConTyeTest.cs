using System.Diagnostics;
using AlgoritmoDevTools.Tools.TyeServiceSelector.Services.Entorno;
using AlgoritmoDevTools.UI.Servicios;

namespace AlgoritmoDevTools.Tools.TyeServiceSelector.Test;

/// <summary>
/// El back de Pruebas de pantalla sobre tye, sin tye: el panel es un proveedor de mentira que va devolviendo los estados de una lista.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
public sealed class BackConTyeTest
{
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(5);

    private static ServicioDelEntorno Servicio(string nombre, string estado) =>
        new(nombre, estado, 100, [5000], 0, $@"C:\x\{nombre}.csproj", "project", EntornoCompleto.PuertoPrincipal);

    private static EntornoCompleto Entorno(params ServicioDelEntorno[] servicios) =>
        new([new EstadoDelEntorno(EntornoCompleto.PuertoPrincipal, servicios)]);

    private static BackConTye Back(PanelFalso panel, bool hayTye = false, Func<Process?>? levantar = null) =>
        new(panel, () => hayTye, levantar ?? (() => Process.GetCurrentProcess()), TimeSpan.FromMilliseconds(10));

    [Fact]
    public async Task CorreSiElPanelResponde()
    {
        Assert.True(await Back(new PanelFalso(Entorno(Servicio("cereales", "ready")))).CorriendoAsync(CancellationToken.None));
        Assert.False(await Back(new PanelFalso(EntornoCompleto.Vacio)).CorriendoAsync(CancellationToken.None));
    }

    [Fact]
    public async Task LoLevantaYEsperaQueTodosEstenListos()
    {
        var panel = new PanelFalso(
            EntornoCompleto.Vacio,
            Entorno(Servicio("cereales", "starting"), Servicio("stock", "ready")),
            Entorno(Servicio("cereales", "ready"), Servicio("stock", "ready")));
        var levantadas = 0;

        var motivo = await Back(panel, levantar: () => { levantadas++; return Process.GetCurrentProcess(); }).LevantarAsync(Espera, CancellationToken.None);

        Assert.Null(motivo);
        Assert.Equal(1, levantadas);
        Assert.Equal(3, panel.Consultas);
    }

    [Fact]
    public async Task ConUnTyeArrancandoNoLanzaOtro()
    {
        var levantadas = 0;

        var motivo = await Back(new PanelFalso(Entorno(Servicio("cereales", "ready"))), hayTye: true, levantar: () => { levantadas++; return null; })
            .LevantarAsync(Espera, CancellationToken.None);

        Assert.Null(motivo);
        Assert.Equal(0, levantadas);
    }

    [Fact]
    public async Task SiNoQuedanListosDiceCuales()
    {
        var panel = new PanelFalso(Entorno(Servicio("cereales", "ready"), Servicio("stock", "starting"), Servicio("lab", "")));

        var motivo = await Back(panel).LevantarAsync(TimeSpan.FromMilliseconds(200), CancellationToken.None);

        Assert.NotNull(motivo);
        Assert.Contains("stock (starting)", motivo);
        Assert.Contains("lab", motivo);
        Assert.DoesNotContain("cereales", motivo);
    }

    [Fact]
    public async Task SiElPanelNuncaContestaLoDiceYMandaALaConsolaDeDevPs1()
    {
        var motivo = await Back(new PanelFalso(EntornoCompleto.Vacio)).LevantarAsync(TimeSpan.FromMilliseconds(200), CancellationToken.None);

        Assert.NotNull(motivo);
        Assert.Contains("no respondió", motivo);
        Assert.Contains("dev.ps1", motivo);
    }

    [Fact]
    public async Task SiDevPs1NoAbreDevuelveElMotivoSinConsultarElPanel()
    {
        var panel = new PanelFalso(EntornoCompleto.Vacio);

        var motivo = await Back(panel, levantar: () => null).LevantarAsync(Espera, CancellationToken.None);

        Assert.NotNull(motivo);
        Assert.Contains("dev.ps1 run", motivo);
        Assert.Equal(0, panel.Consultas);
    }

    [Fact]
    public async Task ElEstadoCuentaLosListosYNombraLosQueNo()
    {
        var estado = await Back(new PanelFalso(Entorno(Servicio("cereales", "ready"), Servicio("stock", "stopped")))).EstadoAsync(CancellationToken.None);

        Assert.True(estado.Responde);
        Assert.Equal(2, estado.Servicios);
        Assert.Equal(1, estado.Listos);
        Assert.Equal(["stock (stopped)"], estado.NoListos);
    }

    /// <summary>Devuelve los estados en orden y repite el último. Lo demás del proveedor no se usa.</summary>
    private sealed class PanelFalso(params EntornoCompleto[] estados) : IProveedorDeEntorno
    {
        public int Consultas { get; private set; }

        public Task<EntornoCompleto> ObtenerEstadoAsync(CancellationToken cancelacion = default) =>
            Task.FromResult(estados[Math.Min(Consultas++, estados.Length - 1)]);

        public Task FrenarAsync(CancellationToken cancelacion = default) => throw new NotImplementedException();

        public Task<bool> ReiniciarServicioAsync(string nombre, CancellationToken cancelacion = default) => throw new NotImplementedException();

        public Task ReiniciarTodoAsync(CancellationToken cancelacion = default) => throw new NotImplementedException();

        public Task<bool> BajarServicioAsync(string nombre, CancellationToken cancelacion = default) => throw new NotImplementedException();

        public Task<bool> SumarServicioAsync(string nombre, CancellationToken cancelacion = default) => throw new NotImplementedException();

        public Task<bool> SacarServicioAsync(string nombre, CancellationToken cancelacion = default) => throw new NotImplementedException();
    }
}
