using AlgoritmoDevTools.Tools.PruebasUI.Services;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Mcp;

/// <summary>Un back o un front de mentira: corre o no, y cómo termina si se lo levanta.</summary>
internal sealed class PiezaFalsa(bool corriendo, string? motivoAlLevantar = null) : IBackDeLaApp
{
    public int Levantadas { get; private set; }

    public int Consultas { get; private set; }

    public bool ConWatch => true;

    public Task<bool> CorriendoAsync(CancellationToken cancelacion)
    {
        Consultas++;
        return Task.FromResult(corriendo);
    }

    public Task<string?> LevantarAsync(TimeSpan espera, CancellationToken cancelacion)
    {
        Levantadas++;
        return Task.FromResult(motivoAlLevantar);
    }

    public Task<EstadoDelBack> EstadoAsync(CancellationToken cancelacion) =>
        Task.FromResult(new EstadoDelBack(corriendo, 1, corriendo ? 1 : 0, corriendo ? [] : ["Cereales"]));
}

/// <summary>Un back que no termina de contestar si corre: deja la tanda preparando el entorno hasta que se la detenga.</summary>
internal sealed class BackQueNoContesta : IBackDeLaApp
{
    public bool ConWatch => true;

    public async Task<bool> CorriendoAsync(CancellationToken cancelacion)
    {
        await Task.Delay(Timeout.Infinite, cancelacion);
        return true;
    }

    public Task<string?> LevantarAsync(TimeSpan espera, CancellationToken cancelacion) => Task.FromResult<string?>(null);

    public Task<EstadoDelBack> EstadoAsync(CancellationToken cancelacion) => Task.FromResult(new EstadoDelBack(false, 0, 0, []));
}

/// <summary>Antes de una tanda: si back y front corren no se tocan; si no, se levantan, y si no levantan la tanda no corre.</summary>
public sealed class PreparadorDelEntornoTest
{
    [Fact]
    public async Task ConLosDosCorriendoNoLevantaNada()
    {
        var back = new PiezaFalsa(corriendo: true);
        var front = new PiezaFalsa(corriendo: true);
        var informado = new List<string>();

        var motivo = await new PreparadorDelEntorno(back, front).PrepararAsync(informado.Add, CancellationToken.None);

        Assert.Null(motivo);
        Assert.Equal(0, back.Levantadas);
        Assert.Equal(0, front.Levantadas);
        Assert.Empty(informado);
    }

    [Fact]
    public async Task ConElBackCaidoLoLevantaYDespuesMiraElFront()
    {
        var back = new PiezaFalsa(corriendo: false);
        var front = new PiezaFalsa(corriendo: true);
        var informado = new List<string>();

        var motivo = await new PreparadorDelEntorno(back, front).PrepararAsync(informado.Add, CancellationToken.None);

        Assert.Null(motivo);
        Assert.Equal(1, back.Levantadas);
        Assert.Equal(1, front.Consultas);
        Assert.Equal(0, front.Levantadas);
        Assert.Contains(informado, i => i.Contains("back"));
    }

    [Fact]
    public async Task ConElFrontCaidoLoLevanta()
    {
        var front = new PiezaFalsa(corriendo: false);

        var motivo = await new PreparadorDelEntorno(new PiezaFalsa(corriendo: true), front).PrepararAsync(_ => { }, CancellationToken.None);

        Assert.Null(motivo);
        Assert.Equal(1, front.Levantadas);
    }

    [Fact]
    public async Task UnBackQueNoLevantaTerminaEnEntornoNoLevantaSinMirarElFront()
    {
        var back = new PiezaFalsa(corriendo: false, motivoAlLevantar: "El panel de tye no respondió en 10 minutos.");
        var front = new PiezaFalsa(corriendo: false);

        var motivo = await new PreparadorDelEntorno(back, front).PrepararAsync(_ => { }, CancellationToken.None);

        Assert.NotNull(motivo);
        Assert.StartsWith(PreparadorDelEntorno.NoLevanta + ":", motivo);
        Assert.Contains("no respondió en 10 minutos", motivo);
        Assert.Equal(0, front.Consultas);
    }

    [Fact]
    public async Task UnFrontQueNoLevantaTerminaEnEntornoNoLevanta()
    {
        var motivo = await new PreparadorDelEntorno(null, new PiezaFalsa(corriendo: false, motivoAlLevantar: "error CS1002"))
            .PrepararAsync(_ => { }, CancellationToken.None);

        Assert.Equal($"{PreparadorDelEntorno.NoLevanta}: el front no levantó. error CS1002", motivo);
    }
}
