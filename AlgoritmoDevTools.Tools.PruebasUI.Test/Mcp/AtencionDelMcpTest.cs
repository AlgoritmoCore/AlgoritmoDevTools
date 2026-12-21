using System.Diagnostics;
using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;
using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.Tools.PruebasUI.Services.Mcp;
using AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Mcp;

/// <summary>Las herramientas del MCP sobre un repo de pruebas de ejemplo, sin pipe ni browser.</summary>
public sealed class AtencionDelMcpTest : IDisposable
{
    // Un alta: la pantalla es repetible y aceptar graba.
    private const string Camino = """
        { "camino": "Alta",
          "datos": { "cuenta": { "tipo": "texto", "obligatorio": true }, "hasta": { "tipo": "opcion", "valores": ["pantalla"] } },
          "pasos": [
            { "navegar": "/alta" },
            { "hasta": "pantalla" },
            { "graba": "graba el alta" },
            { "clic": { "texto": "Aceptar" } } ] }
        """;

    private readonly RepoDePrueba _repo = new();
    private readonly AlmacenamientoTemporal _almacenamiento = new();
    private readonly RepositorioDePruebas _repositorio;

    public AtencionDelMcpTest()
    {
        _repositorio = new RepositorioDePruebas(_almacenamiento);
        _repo.Escribir(@"Caminos\Alta.camino.json", Camino);
        _repo.Escribir(@"Casos\USER1\f1-pantalla.json", """{ "camino": "Alta", "datos": { "cuenta": "Lopez", "hasta": "pantalla" } }""");
        _repo.Escribir(@"Casos\USER1\f2-alta.json", """{ "camino": "Alta", "datos": { "cuenta": "Lopez" } }""");
        _repo.Escribir(@"Casos\Otro\g1-pantalla.json", """{ "camino": "Alta", "datos": { "cuenta": "Perez", "hasta": "pantalla" } }""");
    }

    private ServicioDePruebas Servicio(IBackDeLaApp? back = null) =>
        new(_repositorio, back) { CarpetaDelRepo = _repo.Raiz, FrontParaPreparar = new PiezaFalsa(corriendo: true) };

    private static Task<RespuestaDelMcp> Pedir(AtencionDelMcp atencion, string herramienta, JsonObject? argumentos = null) =>
        atencion.AtenderAsync(new PedidoDelMcp(1, herramienta, argumentos), CancellationToken.None);

    private static AtencionDelMcp Atencion(ServicioDePruebas servicio, bool confirma = true) =>
        new(servicio, (_, _) => Task.FromResult(confirma));

    [Fact]
    public async Task ListarCasosDevuelveLosDelFiltroConSiGrabaYSusTramos()
    {
        var respuesta = await Pedir(Atencion(Servicio()), "listar_casos", new JsonObject { ["filtro"] = "USER1" });

        Assert.True(respuesta.Ok, respuesta.Detalle);
        var casos = respuesta.Resultado!.AsArray();
        Assert.Equal(["f1-pantalla", "f2-alta"], casos.Select(c => c!["pedido"]!.GetValue<string>()));
        Assert.False(casos[0]!["graba"]!.GetValue<bool>());
        Assert.True(casos[1]!["graba"]!.GetValue<bool>());
        Assert.Equal("pantalla", casos[0]!["tramos"]![0]!.GetValue<string>());
        Assert.Equal("USER1", casos[0]!["carpeta"]!.GetValue<string>());
    }

    [Fact]
    public async Task ValidarDevuelveElDatoFaltanteConLaRutaDelArchivo()
    {
        var sinCuenta = _repo.Escribir(@"Casos\USER2\f1-sin-cuenta.json", """{ "camino": "Alta", "datos": { "hasta": "pantalla" } }""");

        var respuesta = await Pedir(Atencion(Servicio()), "validar", new JsonObject { ["pedido"] = "USER2" });

        Assert.True(respuesta.Ok, respuesta.Detalle);
        Assert.False(respuesta.Resultado!["valido"]!.GetValue<bool>());
        var error = respuesta.Resultado["errores"]!.AsArray().Single()!;
        Assert.Equal(sinCuenta, error["archivo"]!.GetValue<string>());
        Assert.Contains("cuenta", error["mensaje"]!.GetValue<string>());
    }

    [Fact]
    public async Task CorrerUnCasoQueGrabaSinConfirmarDevuelveRechazadoYNoCorreNada()
    {
        var servicio = Servicio();
        var preguntas = 0;
        var atencion = new AtencionDelMcp(servicio, (_, mensaje) =>
        {
            preguntas++;
            Assert.Contains("f2-alta", mensaje);
            return Task.FromResult(false);
        });

        var respuesta = await Pedir(atencion, "correr", new JsonObject { ["pedido"] = "f2-alta" });

        Assert.False(respuesta.Ok);
        Assert.Equal(CodigosDelMcp.Rechazado, respuesta.Error);
        Assert.Equal(1, preguntas);
        Assert.Null(servicio.Tanda);
        Assert.False(servicio.Ocupado);
    }

    [Fact]
    public async Task CorrerDevuelveLaCorridaEnseguidaYConUnaTandaEnCursoDevuelveOcupado()
    {
        // El back no contesta: la tanda queda preparando el entorno, ocupada, hasta que se la detiene.
        var servicio = Servicio(new BackQueNoContesta());
        var atencion = Atencion(servicio);
        var reloj = Stopwatch.StartNew();

        var primera = await Pedir(atencion, "correr", new JsonObject { ["pedido"] = "f1-pantalla" });

        Assert.True(primera.Ok, primera.Detalle);
        Assert.True(reloj.Elapsed < TimeSpan.FromSeconds(2), $"tardó {reloj.Elapsed}");
        var corrida = primera.Resultado!["corrida"]!.GetValue<string>();
        try
        {
            await Esperar(() => servicio.Actividad == Actividad.PreparandoElEntorno);

            var segunda = await Pedir(atencion, "correr", new JsonObject { ["pedido"] = "g1-pantalla" });

            Assert.False(segunda.Ok);
            Assert.Equal(CodigosDelMcp.Ocupado, segunda.Error);
            Assert.Equal(corrida, servicio.Tanda!.Corrida);
            Assert.Equal(["f1-pantalla"], servicio.Tanda.Casos.Select(c => c.Nombre));

            var estado = await Pedir(atencion, "estado", new JsonObject { ["corrida"] = corrida });
            Assert.Equal(nameof(Actividad.PreparandoElEntorno), estado.Resultado!["actividad"]!.GetValue<string>());
        }
        finally
        {
            servicio.Detener();
            await Esperar(() => !servicio.Ocupado);
        }
    }

    [Fact]
    public async Task LeerFallaTraeElPasoLaConsolaYLasCapturasQueExisten()
    {
        var servicio = Servicio();
        var carpeta = Path.Combine(servicio.CarpetaDeResultados, "c1", "f2-alta");
        var registro = new RegistroDePasos(carpeta);
        var entrada = await registro.EmpezarAsync(null, "Clic en Aceptar", "clic", new JsonObject { ["texto"] = "Aceptar" }, CancellationToken.None);
        entrada.Consola.Add("error: Uncaught TypeError: x is undefined");
        entrada.Capturas.Add("01-despues.png");
        entrada.Capturas.Add("01-no-existe.png");
        File.WriteAllBytes(Path.Combine(carpeta, "01-despues.png"), [0x89, 0x50, 0x4E, 0x47]);
        await registro.TerminarAsync(null, new InvalidOperationException("No encontró «Aceptar»."), CancellationToken.None);
        File.WriteAllText(Path.Combine(carpeta, "errores.txt"), "Paso: Clic en Aceptar");
        _repositorio.EmpezarCorrida(new CorridaGuardada("c1", DateTime.Now, null, "f2-alta", null, null, null, null));
        _repositorio.Anotar(new ResultadoDeCaso("c1", "f2-alta", "USER1", "USER1", "Alta", null, "FALLO", "Clic en Aceptar", "No encontró «Aceptar».", 3.2, null, "h1", "h2"));

        var respuesta = await Pedir(Atencion(servicio), "leer_falla", new JsonObject { ["corrida"] = "c1", ["caso"] = "f2-alta" });

        Assert.True(respuesta.Ok, respuesta.Detalle);
        var falla = respuesta.Resultado!;
        Assert.Equal("FALLO", falla["resultado"]!.GetValue<string>());
        Assert.Equal("Paso: Clic en Aceptar", falla["errores"]!.GetValue<string>());
        Assert.Contains("nunca pasó", falla["desdeElUltimoOk"]!.GetValue<string>());
        Assert.EndsWith(@"Casos\USER1\f2-alta.json", falla["archivoDelCaso"]!.GetValue<string>());
        var paso = falla["paso"]!;
        Assert.Equal("Clic en Aceptar", paso["paso"]!.GetValue<string>());
        Assert.Equal("No encontró «Aceptar».", paso["motivo"]!.GetValue<string>());
        Assert.Contains("TypeError", paso["consola"]![0]!.GetValue<string>());
        Assert.Equal([Path.Combine(carpeta, "01-despues.png")], paso["capturas"]!.AsArray().Select(c => c!.GetValue<string>()));
    }

    [Fact]
    public async Task LeerFallaDeUnCasoSinResultadosDevuelveNoEncontrado()
    {
        var respuesta = await Pedir(Atencion(Servicio()), "leer_falla", new JsonObject { ["corrida"] = "c9", ["caso"] = "f1-pantalla" });

        Assert.False(respuesta.Ok);
        Assert.Equal(CodigosDelMcp.NoEncontrado, respuesta.Error);
    }

    private static async Task Esperar(Func<bool> condicion)
    {
        var limite = DateTime.UtcNow.AddSeconds(15);
        while (!condicion())
        {
            Assert.True(DateTime.UtcNow < limite, "no se cumplió en 15 s");
            await Task.Delay(50);
        }
    }

    public void Dispose()
    {
        _repo.Dispose();
        _almacenamiento.Dispose();
    }
}
