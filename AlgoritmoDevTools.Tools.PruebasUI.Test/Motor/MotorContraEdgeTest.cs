using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Motor;

/// <summary>Un Edge sin ventana para toda la clase: arrancarlo por prueba haría la suite lenta.</summary>
public sealed class EdgeSinVentana : IAsyncLifetime
{
    public NavegadorDePruebas? Navegador { get; private set; }

    public string? Motivo { get; private set; }

    public List<string> Avisos { get; } = [];

    public async Task InitializeAsync()
    {
        var ejecutable = UbicadorDeNavegador.Buscar("msedge") ?? UbicadorDeNavegador.Buscar("chrome");
        if (ejecutable is null)
        {
            Motivo = "No hay Edge ni Chrome instalado.";
            return;
        }
        var perfil = Path.Combine(Path.GetTempPath(), "pruebasui-test", Guid.NewGuid().ToString("N"));
        Navegador = await LanzadorDeNavegador.LanzarAsync(new OpcionesDeNavegador(ejecutable, perfil, true, 1440, 900), Avisos.Add);
    }

    public async Task DisposeAsync()
    {
        if (Navegador is not null)
        {
            await Navegador.DisposeAsync();
        }
    }
}

/// <summary>
/// El motor contra el Edge instalado, sobre una página fija: cubre los criterios del motor que no necesitan SoftCereal.
/// </summary>
public sealed class MotorContraEdgeTest(EdgeSinVentana edge) : IClassFixture<EdgeSinVentana>
{
    private static readonly string Pagina = new Uri(Path.Combine(AppContext.BaseDirectory, "Paginas", "motor.html")).AbsoluteUri;

    private async Task<Actuador> AbrirAsync(int timeoutMs = 3000)
    {
        Assert.True(edge.Navegador is not null, edge.Motivo);
        var pestania = await edge.Navegador!.AbrirPestaniaAsync();
        await pestania.CargarAsync(Pagina, 15000);
        return new Actuador(pestania, new OpcionesDeAccion(TimeoutMs: timeoutMs, VerificarTimeoutMs: 1500));
    }

    private static JsonNode Sel(string json) => JsonNode.Parse(json)!;

    [Fact]
    public void ArrancaPorPipeSinPuerto()
    {
        Assert.True(edge.Navegador is not null, edge.Motivo);
        Assert.Equal("pipe", edge.Navegador!.Canal.Transporte);
        Assert.Empty(edge.Avisos);
    }

    [Fact]
    public async Task ConCapaDeCompatibilidadArrancaIgualPorPipe()
    {
        Assert.True(edge.Navegador is not null, edge.Motivo);
        const string variable = "__COMPAT_LAYER";
        var anterior = Environment.GetEnvironmentVariable(variable);
        var avisos = new List<string>();
        var perfil = Path.Combine(Path.GetTempPath(), "pruebasui-test", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable(variable, "DetectorsAppHealth");
        try
        {
            await using var navegador = await LanzadorDeNavegador.LanzarAsync(edge.Navegador!.Opciones with { Perfil = perfil }, avisos.Add);
            Assert.Equal("pipe", navegador.Canal.Transporte);
            Assert.True(navegador.Vivo);
            Assert.Empty(avisos);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, anterior);
        }
    }

    [Fact]
    public async Task NoSaleAInternet()
    {
        var actuador = await AbrirAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => actuador.Pestania.CargarAsync("http://example.com", 15000));
        Assert.Contains("ERR_NAME_NOT_RESOLVED", error.Message);
    }

    [Fact]
    public async Task LaAppVeTamanioFijoYAgenteSinHeadless()
    {
        var actuador = await AbrirAsync();
        Assert.Equal(1440, (await actuador.Pestania.EvaluarAsync("innerWidth")).GetInt32());
        Assert.Equal(900, (await actuador.Pestania.EvaluarAsync("innerHeight")).GetInt32());
        Assert.DoesNotContain("Headless", (await actuador.Pestania.EvaluarAsync("navigator.userAgent")).GetString());
    }

    [Fact]
    public async Task ElClicEsDeVerdad()
    {
        var actuador = await AbrirAsync();
        await actuador.ClicAsync(Sel("""{ "rol": "button", "nombre": "Aceptar", "exacto": true }"""));
        await actuador.VerificarAsync(Sel("""{ "css": "#salida" }"""), "texto", "clic:Aceptar:true", false, null);
    }

    [Fact]
    public async Task ElDobleClicEsDeVerdad()
    {
        var actuador = await AbrirAsync();
        await actuador.DobleClicAsync(Sel("""{ "rol": "treeitem", "nombre": "Urea granel" }"""));
        Assert.Equal("doble:Urea granel:true", (await actuador.Pestania.EvaluarAsync("document.getElementById('salida').dataset.doble")).GetString());
    }

    [Fact]
    public async Task ElControlManualHaceClicYEscribeDeVerdad()
    {
        var actuador = await AbrirAsync();
        var pestania = actuador.Pestania;
        var centro = await pestania.EvaluarAsync("(() => { const r = document.getElementById('aceptar').getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; })()");
        var (x, y) = (centro[0].GetDouble(), centro[1].GetDouble());
        await pestania.RatonAsync("mouseMoved", x, y, "none", 0, 0, 0, 0, 0);
        await pestania.RatonAsync("mousePressed", x, y, "left", 1, 1, 0, 0, 0);
        await pestania.RatonAsync("mouseReleased", x, y, "left", 0, 1, 0, 0, 0);
        await actuador.VerificarAsync(Sel("""{ "css": "#salida" }"""), "texto", "clic:Aceptar:true", false, null);

        await pestania.EvaluarAsync("document.getElementById('cuenta').select()");
        foreach (var c in "Ok")
        {
            await pestania.TeclaManualAsync(true, c.ToString(), $"Key{char.ToUpperInvariant(c)}", char.ToUpperInvariant(c), c.ToString(), c == 'O' ? 8 : 0);
            await pestania.TeclaManualAsync(false, c.ToString(), $"Key{char.ToUpperInvariant(c)}", char.ToUpperInvariant(c), null, 0);
        }
        await pestania.TeclaManualAsync(true, "Backspace", "Backspace", 8, null, 0);
        await pestania.TeclaManualAsync(false, "Backspace", "Backspace", 8, null, 0);
        Assert.Equal("O", (await pestania.EvaluarAsync("document.getElementById('cuenta').value")).GetString());
    }

    [Fact]
    public async Task DosElementosHacenFallarElPaso()
    {
        var actuador = await AbrirAsync();
        var falla = await Assert.ThrowsAsync<FallaDePaso>(() => actuador.ClicAsync(Sel("""{ "rol": "button", "nombre": "Aceptar" }""")));
        Assert.Contains("encontró 2 elementos", falla.Message);
    }

    [Fact]
    public async Task UnBotonDeshabilitadoEsperaYFalla()
    {
        var actuador = await AbrirAsync(timeoutMs: 1200);
        var falla = await Assert.ThrowsAsync<FallaDePaso>(() => actuador.ClicAsync(Sel("""{ "rol": "button", "nombre": "Grabar" }""")));
        Assert.Contains("deshabilitado", falla.Message);
    }

    [Fact]
    public async Task UnElementoTapadoFallaYForzadoHaceElClic()
    {
        var actuador = await AbrirAsync(timeoutMs: 1200);
        var tapado = Sel("""{ "rol": "button", "nombre": "Tapado" }""");
        var falla = await Assert.ThrowsAsync<FallaDePaso>(() => actuador.ClicAsync(tapado));
        Assert.Contains("otro elemento recibe el clic", falla.Message);
    }

    [Fact]
    public async Task ElAvisoDeSesionPorVencerSeCierraYElClicLlega()
    {
        var actuador = await AbrirAsync(timeoutMs: 3000);
        actuador.CerrarAvisos = ct => EsperasDeLaApp.ContinuarLaSesionAsync(actuador, ct);
        // Como el de Reautenticacion.razor: fijo, encima de todo, y se va al tocar «Continuar trabajando». Acá tapa a Aceptar.
        await actuador.Pestania.EvaluarAsync("""
            (() => {
              const t = document.getElementById('aceptar').getBoundingClientRect();
              const aviso = document.createElement('aside');
              aviso.setAttribute('role', 'status');
              aviso.style.cssText = `position:fixed;z-index:2147483646;background:white;overflow:hidden;left:${t.left - 10}px;top:${t.top - 50}px;width:${t.width + 260}px;height:${t.height + 60}px`;
              aviso.innerHTML = '<button style="position:absolute;left:4px;top:4px">Continuar trabajando</button>'
                + '<p style="position:absolute;left:4px;top:30px;margin:0;font-size:10px;white-space:nowrap">La sesión está próxima a vencer. Continuar no extiende su duración máxima.</p>';
              window.__continuar = 0;
              aviso.querySelector('button').addEventListener('click', () => { window.__continuar++; aviso.remove(); });
              document.body.appendChild(aviso);
            })()
            """);

        await actuador.ClicAsync(Sel("""{ "rol": "button", "nombre": "Aceptar", "exacto": true }"""));

        await actuador.VerificarAsync(Sel("""{ "css": "#salida" }"""), "texto", "clic:Aceptar:true", false, null);
        Assert.Equal(1, (await actuador.Pestania.EvaluarAsync("window.__continuar")).GetInt32());
        Assert.False(await EsperasDeLaApp.ContinuarLaSesionAsync(actuador, CancellationToken.None));
    }

    [Fact]
    public async Task ElCartelPorLaEsperaDelWasmNoEsUnaCaida()
    {
        var actuador = await AbrirAsync();
        var app = new OpcionesDeLaApp("about:blank", 10000, []);
        // Como blazor.webassembly.js ante una línea de stderr del runtime: console.error y el cartel a la vista.
        await actuador.Pestania.EvaluarAsync("""
            (() => {
              const cartel = document.createElement('div');
              cartel.id = 'blazor-error-ui';
              cartel.innerHTML = 'An unhandled error has occurred. <a class="dismiss">x</a>';
              document.body.appendChild(cartel);
              console.error('still waiting on run dependencies:');
              console.error('dependency: wasm-instantiate');
            })()
            """);
        await actuador.EsperarAsync(_ => Task.FromResult(actuador.Pestania.Consola.Any(l => l.Texto.Contains("wasm-instantiate"))), 2000, CancellationToken.None);

        Assert.Null(await EsperasDeLaApp.CaidaAsync(actuador, app, "al arrancar", CancellationToken.None));
        Assert.False(await EsperasDeLaApp.HayCartelAsync(actuador, CancellationToken.None));

        // Con una excepción de verdad sí es una caída, aunque la espera del wasm siga en la consola.
        await actuador.Pestania.EvaluarAsync("""
            document.getElementById('blazor-error-ui').style.display = 'block';
            console.error('crit: Microsoft.AspNetCore.Components.WebAssembly.Rendering.WebAssemblyRenderer[100] System.InvalidOperationException: se cayó');
            """);
        await actuador.EsperarAsync(_ => Task.FromResult(actuador.Pestania.Consola.Any(l => l.Texto.Contains("se cayó"))), 2000, CancellationToken.None);
        Assert.Contains("InvalidOperationException", await EsperasDeLaApp.CaidaAsync(actuador, app, "al arrancar", CancellationToken.None));
    }

    [Fact]
    public async Task UnElementoInerteNoSeTocaYUnOcultoNoSeEncuentra()
    {
        var actuador = await AbrirAsync(timeoutMs: 1000);
        await Assert.ThrowsAsync<FallaDePaso>(() => actuador.ClicAsync(Sel("""{ "rol": "button", "nombre": "Inerte" }""")));
        var oculto = await Assert.ThrowsAsync<FallaDePaso>(() => actuador.ClicAsync(Sel("""{ "rol": "button", "nombre": "Oculto" }""")));
        Assert.Contains("no apareció", oculto.Message);
    }

    [Fact]
    public async Task EsperaAlElementoQueApareceTarde()
    {
        var actuador = await AbrirAsync(timeoutMs: 5000);
        await actuador.ClicAsync(Sel("""{ "rol": "button", "nombre": "Tardio" }"""));
        await actuador.VerificarAsync(Sel("""{ "css": "#salida" }"""), "contieneTexto", "Tardio", false, null);
    }

    [Fact]
    public async Task TipearReemplazaYMandaTeclas()
    {
        var actuador = await AbrirAsync();
        await actuador.TipearAsync(Sel("""{ "etiqueta": "Cuenta" }"""), "El Tejar");
        await actuador.VerificarAsync(Sel("""{ "etiqueta": "Cuenta" }"""), "valor", "El Tejar", false, null);
        Assert.Contains("Tejar", (await actuador.Pestania.EvaluarAsync("document.getElementById('salida').dataset.teclas")).GetString());
    }

    [Fact]
    public async Task LaEtiquetaFlotanteEncuentraSuCampo()
    {
        var actuador = await AbrirAsync();
        await actuador.TipearAsync(Sel("""{ "etiqueta": "Fecha" }"""), "01/12/2026");
        Assert.Equal("01/12/2026", (await actuador.Pestania.EvaluarAsync("document.getElementById('fecha').value")).GetString());
    }

    [Fact]
    public async Task UnCampoDeSoloLecturaNoSeTipea()
    {
        var actuador = await AbrirAsync(timeoutMs: 1000);
        var falla = await Assert.ThrowsAsync<FallaDePaso>(() => actuador.TipearAsync(Sel("""{ "etiqueta": "Solo lectura" }"""), "x"));
        Assert.Contains("sólo lectura", falla.Message);
    }

    [Fact]
    public async Task TieneYDentroDeEligenLaFila()
    {
        var actuador = await AbrirAsync();
        await actuador.ClicAsync(Sel("""{ "rol": "button", "nombre": "Editar", "dentroDe": { "rol": "row", "tiene": { "texto": "Glifosato" } } }"""));
        await actuador.VerificarAsync(Sel("""{ "css": "#salida" }"""), "texto", "clic:Editar:true", false, null);
    }

    [Fact]
    public async Task VerificarReintentaYFallaAlVencer()
    {
        var actuador = await AbrirAsync();
        var inicio = DateTime.UtcNow;
        var falla = await Assert.ThrowsAsync<FallaDePaso>(() => actuador.VerificarAsync(Sel("""{ "texto": "No existe" }"""), "visible", null, false, 1500));
        Assert.True(DateTime.UtcNow - inicio >= TimeSpan.FromMilliseconds(1400));
        Assert.Contains("Se esperaba visible", falla.Message);
        await actuador.VerificarAsync(Sel("""{ "texto": "No existe" }"""), "visible", null, true, null);
    }

    [Fact]
    public async Task ElScreencastMandaCuadros()
    {
        var actuador = await AbrirAsync();
        var cuadro = new TaskCompletionSource<byte[]>();
        actuador.Pestania.Cuadro += c => cuadro.TrySetResult(c);
        await actuador.Pestania.IniciarScreencastAsync(800);
        await actuador.ClicAsync(Sel("""{ "rol": "button", "nombre": "Cancelar" }"""));
        var recibido = await cuadro.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await actuador.Pestania.DetenerScreencastAsync();
        Assert.True(recibido.Length > 1000);
        Assert.Equal(0xFF, recibido[0]);
    }
}
