using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;
using AlgoritmoDevTools.Tools.PruebasUI.Test.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;

/// <summary>Un camino JSON corrido de punta a punta sobre la página fija: datos, repetir, si sobre lo que se ve, hasta y registro.</summary>
public sealed class InterpreteContraEdgeTest(EdgeSinVentana edge) : IClassFixture<EdgeSinVentana>
{
    private const string Camino = """
        {
          "camino": "Pagina",
          "datos": {
            "cuenta": { "tipo": "texto", "obligatorio": true },
            "botones": { "tipo": "lista", "de": { "nombre": { "tipo": "texto" } } },
            "hasta": { "tipo": "opcion", "valores": ["cuenta"] }
          },
          "pasos": [
            { "paso": "Tipear la cuenta", "tipear": { "etiqueta": "Cuenta" }, "valor": "{cuenta} {corrida}" },
            { "verificar": { "etiqueta": "Cuenta" }, "valor": "{cuenta} {corrida}" },
            { "hasta": "cuenta" },
            { "repetir": "{botones}", "como": "b", "pasos": [
                { "paso": "Clic en {b.nombre}", "clic": { "rol": "button", "nombre": "{b.nombre}", "exacto": true } },
                { "verificar": { "css": "#salida" }, "contieneTexto": "{b.nombre}" }
            ]},
            { "si": { "visible": { "rol": "button", "nombre": "Oculto" } }, "pasos": [ { "clic": { "texto": "no existe" } } ],
              "sino": [ { "paso": "El oculto no se ve", "verificar": { "rol": "button", "nombre": "Oculto" }, "oculto": true } ] },
            { "captura": "final" }
          ]
        }
        """;

    private async Task<(EjecucionDeCaso Ejecucion, RepoDePrueba Repo)> PrepararAsync(string datos, Func<CancellationToken, Task>? antesDeCadaPaso = null)
    {
        Assert.True(edge.Navegador is not null, edge.Motivo);
        var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Pagina.camino.json", Camino);
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Empty(catalogo.Errores);
        var caso = Caso.Leer(repo.Escribir(@"Casos\x\c1-pagina.json", $$"""{ "camino": "Pagina", "datos": {{datos}} }"""));
        Assert.Empty(ValidadorDeCaso.Validar(caso, catalogo));

        var pestania = await edge.Navegador!.AbrirPestaniaAsync();
        await pestania.CargarAsync(new Uri(Path.Combine(AppContext.BaseDirectory, "Paginas", "motor.html")).AbsoluteUri, 15000);
        var carpeta = Path.Combine(repo.Raiz, "Resultados", "c1");
        var ejecucion = new EjecucionDeCaso
        {
            Caso = caso,
            Camino = catalogo.Caminos["Pagina"],
            Catalogo = catalogo,
            Actuador = new Actuador(pestania, new OpcionesDeAccion(TimeoutMs: 3000, VerificarTimeoutMs: 1500), new RegistroDePasos(carpeta)),
            App = new OpcionesDeLaApp("about:blank", 10000, []),
            BaseLocal = new BaseLocal(new ConexionBaseLocal()),
            Corrida = "X1",
            Carpeta = carpeta,
            AntesDeCadaPaso = antesDeCadaPaso,
        };
        return (ejecucion, repo);
    }

    [Fact]
    public async Task CorreElCaminoEnteroYDejaElRegistro()
    {
        var (ejecucion, repo) = await PrepararAsync("""{ "cuenta": "El Tejar", "botones": [ { "nombre": "Cancelar" }, { "nombre": "Aceptar" } ] }""");
        using (repo)
        {
            await Interprete.CorrerAsync(ejecucion, CancellationToken.None);

            var registro = RegistroDePasos.Leer(ejecucion.Carpeta);
            Assert.Contains(registro, r => r.Paso == "Clic en Aceptar" && r.Tipo == "clic" && r.Capturas.Count == 3);
            Assert.Contains(registro, r => r.Paso == "El oculto no se ve");
            Assert.True(File.Exists(Path.Combine(ejecucion.Carpeta, "final.png")));
            // Corrido entero atraviesa la marca: ese tramo queda aprobado en la misma pasada.
            Assert.Equal(["cuenta"], ejecucion.TramosPasados);
        }
    }

    [Fact]
    public async Task ConElControlTomadoNoCorreNingunPasoHastaSoltarlo()
    {
        var soltar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (ejecucion, repo) = await PrepararAsync("""{ "cuenta": "Agrupación Fortines", "hasta": "cuenta" }""", ct => soltar.Task.WaitAsync(ct));
        using (repo)
        {
            var corrida = Interprete.CorrerAsync(ejecucion, CancellationToken.None);
            await Task.Delay(800);
            Assert.False(corrida.IsCompleted);
            Assert.Equal("viejo", (await ejecucion.Actuador.Pestania.EvaluarAsync("document.getElementById('cuenta').value")).GetString());

            soltar.SetResult();
            await corrida.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.StartsWith("Agrupación Fortines", (await ejecucion.Actuador.Pestania.EvaluarAsync("document.getElementById('cuenta').value")).GetString());
        }
    }

    [Fact]
    public async Task ElHastaCortaBienSinSeguir()
    {
        var (ejecucion, repo) = await PrepararAsync("""{ "cuenta": "Atanor", "botones": [ { "nombre": "Grabar" } ], "hasta": "cuenta" }""");
        using (repo)
        {
            // "Grabar" está deshabilitado: si el hasta no cortara, el caso fallaría.
            await Interprete.CorrerAsync(ejecucion, CancellationToken.None);
            Assert.DoesNotContain(RegistroDePasos.Leer(ejecucion.Carpeta), r => r.Paso.Contains("Grabar"));
            Assert.Empty(ejecucion.TramosPasados);
        }
    }

    [Fact]
    public async Task ElTramoSiguienteSigueEnLaPestaniaSinRehacerLoDeArriba()
    {
        var (primero, repo) = await PrepararAsync("""{ "cuenta": "Bunge", "botones": [ { "nombre": "Aceptar" } ], "hasta": "cuenta" }""");
        using (repo)
        {
            await Interprete.CorrerAsync(primero, CancellationToken.None);
            Assert.Equal("cuenta", primero.Alcanzado);

            // Otra corrida sobre la misma pestaña: no vuelve a tipear y {corrida} sigue siendo la del tramo que dejó la pestaña.
            var carpeta = Path.Combine(repo.Raiz, "Resultados", "c2");
            var segundo = new EjecucionDeCaso
            {
                Caso = primero.Caso.ConHasta(null),
                Camino = primero.Camino,
                Catalogo = primero.Catalogo,
                Actuador = new Actuador(primero.Actuador.Pestania, new OpcionesDeAccion(TimeoutMs: 3000, VerificarTimeoutMs: 1500), new RegistroDePasos(carpeta)),
                App = primero.App,
                BaseLocal = primero.BaseLocal,
                Corrida = "X2",
                CorridaDelAmbito = primero.Corrida,
                Carpeta = carpeta,
                Desde = "cuenta",
            };
            await Interprete.CorrerAsync(segundo, CancellationToken.None);

            var registro = RegistroDePasos.Leer(carpeta);
            Assert.DoesNotContain(registro, r => r.Paso == "Tipear la cuenta");
            Assert.Contains(registro, r => r.Paso == "Clic en Aceptar");
            Assert.Null(segundo.Alcanzado);
            Assert.Equal(["cuenta"], segundo.TramosPasados);
            Assert.Equal("Bunge X1", (await segundo.Actuador.Pestania.EvaluarAsync("document.getElementById('cuenta').value")).GetString());
        }
    }

    [Fact]
    public async Task UnPasoQueFallaQuedaEnElRegistroConSuMotivo()
    {
        var (ejecucion, repo) = await PrepararAsync("""{ "cuenta": "Atanor", "botones": [ { "nombre": "Grabar" } ] }""");
        using (repo)
        {
            var falla = await Assert.ThrowsAsync<FallaDePaso>(() => Interprete.CorrerAsync(ejecucion, CancellationToken.None));
            Assert.Contains("deshabilitado", falla.Message);
            Assert.Equal("Clic en Grabar", ejecucion.PasoActual);
            var ultimo = RegistroDePasos.Leer(ejecucion.Carpeta)[^1];
            Assert.Equal("falla", ultimo.Resultado);
            Assert.Contains("deshabilitado", ultimo.Motivo);
            Assert.Contains("deshabilitado", ultimo.Esperando);
        }
    }
}
