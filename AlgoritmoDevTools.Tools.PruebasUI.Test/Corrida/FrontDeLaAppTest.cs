using System.Net;
using System.Net.Sockets;
using AlgoritmoDevTools.Tools.PruebasUI.Services;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;

/// <summary>El ciclo del front (levantar, reiniciar, detener, fallar, reconocerlo como propio) con un front de mentira.</summary>
public sealed class FrontDeLaAppTest : IDisposable
{
    private readonly string _carpeta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pruebasui-front", Guid.NewGuid().ToString("N"))).FullName;
    private readonly int _puerto = PuertoLibre();
    private readonly List<FrontDeLaApp> _fronts = [];

    private static int PuertoLibre()
    {
        var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        var puerto = ((IPEndPoint)escucha.LocalEndpoint).Port;
        escucha.Stop();
        return puerto;
    }

    private string Url => $"http://127.0.0.1:{_puerto}";

    private ComandoDelFront Comando(bool falla = false) => new(
        "powershell",
        ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(AppContext.BaseDirectory, "Paginas", "front-falso.ps1"), "-Puerto", _puerto.ToString(), .. falla ? new[] { "-Falla" } : []],
        AppContext.BaseDirectory,
        Url);

    private FrontDeLaApp Nuevo()
    {
        var front = new FrontDeLaApp(_carpeta);
        _fronts.Add(front);
        return front;
    }

    private static async Task EsperarAsync(FrontDeLaApp front, EstadoDelFront estado, int segundos = 40)
    {
        for (var i = 0; i < segundos * 4 && front.Estado != estado; i++)
        {
            await Task.Delay(250);
        }
        Assert.True(front.Estado == estado, $"Se esperaba {estado} y está {front.Estado}: {front.Detalle} · {string.Join(" | ", front.Lineas)}");
    }

    [Fact]
    public async Task LevantaReiniciaYDetieneElPropio()
    {
        var front = Nuevo();
        await front.LevantarAsync(Comando());
        await EsperarAsync(front, EstadoDelFront.Arriba);
        Assert.True(front.EsPropio);
        // El log se lee cada 700 ms: la app puede contestar antes de que llegue la línea.
        for (var i = 0; i < 20 && !front.Lineas.Any(l => l.Contains("Now listening on")); i++)
        {
            await Task.Delay(250);
        }
        Assert.Contains(front.Lineas, l => l.Contains("Now listening on"));
        var antes = File.ReadAllText(Path.Combine(_carpeta, "front-pid.txt"));

        await front.ReiniciarAsync(Comando(), cortarAjeno: false);
        await EsperarAsync(front, EstadoDelFront.Arriba);
        Assert.NotEqual(antes, File.ReadAllText(Path.Combine(_carpeta, "front-pid.txt")));

        await front.DetenerAsync(Url);
        Assert.Equal(EstadoDelFront.Detenido, front.Estado);
        Assert.False(await ChequeoDeInstalacion.AppRespondeAsync(Url));
    }

    [Fact]
    public async Task OtroDevToolsLoReconoceComoPropio()
    {
        var primero = Nuevo();
        await primero.LevantarAsync(Comando());
        await EsperarAsync(primero, EstadoDelFront.Arriba);

        // Como si DevTools se cerrara y se volviera a abrir: otra instancia sobre la misma carpeta de datos.
        var segundo = Nuevo();
        await segundo.RevisarAsync(Url);
        Assert.True(segundo.EsPropio);
        await EsperarAsync(segundo, EstadoDelFront.Arriba);
        await segundo.DetenerAsync(Url);
    }

    [Fact]
    public async Task UnFrontAjenoNoSeTocaSinConfirmar()
    {
        var ajeno = Nuevo();
        await ajeno.LevantarAsync(Comando());
        await EsperarAsync(ajeno, EstadoDelFront.Arriba);

        // Otra carpeta de datos: este DevTools no lo levantó.
        var otraCarpeta = Directory.CreateDirectory(Path.Combine(_carpeta, "otro")).FullName;
        var front = new FrontDeLaApp(otraCarpeta);
        await front.RevisarAsync(Url);
        Assert.Equal(EstadoDelFront.Ajeno, front.Estado);

        await front.ReiniciarAsync(Comando(), cortarAjeno: false);
        Assert.Equal(EstadoDelFront.Ajeno, front.Estado);
        Assert.True(ajeno.EsPropio);

        await front.ReiniciarAsync(Comando(), cortarAjeno: true);
        await EsperarAsync(front, EstadoDelFront.Arriba);
        Assert.True(front.EsPropio);
        await front.DetenerAsync(Url);
    }

    [Fact]
    public async Task UnaFallaDeCompilacionDejaElEstadoEnFalloConElError()
    {
        var front = Nuevo();
        await front.LevantarAsync(Comando(falla: true));
        await EsperarAsync(front, EstadoDelFront.Fallo);
        Assert.Contains("error CS1002", front.Detalle);
    }

    public void Dispose()
    {
        foreach (var front in _fronts.Where(f => f.EsPropio))
        {
            front.DetenerAsync(Url).GetAwaiter().GetResult();
        }
        try
        {
            Directory.Delete(_carpeta, true);
        }
        catch (IOException)
        {
        }
    }
}
