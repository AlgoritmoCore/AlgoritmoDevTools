using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Grabador;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;
using AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Test.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Grabador;

/// <summary>El script de grabación sobre una página fija, en el Edge sin ventana, con clics y teclas de verdad por CDP.</summary>
public sealed class GrabadorContraEdgeTest(EdgeSinVentana edge) : IClassFixture<EdgeSinVentana>
{
    [Fact]
    public async Task GrabaElComboComoUnElegirYNoGrabaLaContrasenia()
    {
        Assert.True(edge.Navegador is not null, edge.Motivo);
        var pestania = await edge.Navegador!.AbrirPestaniaAsync();
        var pasos = new List<JsonObject>();
        edge.Navegador.Canal.Evento += e =>
        {
            if (e.Sesion == pestania.Sesion && e.Metodo == "Runtime.bindingCalled")
            {
                lock (pasos)
                {
                    pasos.Add(JsonNode.Parse(e.Parametros.GetProperty("payload").GetString()!)!.AsObject());
                }
            }
        };
        await pestania.EnviarAsync("Runtime.addBinding", new { name = "__pruebasGrabar" });
        await pestania.AgregarScriptAsync(Pestania.LeerRecurso("PruebasUI.grabador.js"));
        await pestania.CargarAsync(new Uri(Path.Combine(AppContext.BaseDirectory, "Paginas", "grabador.html")).AbsoluteUri, 15000);

        var actuador = new Actuador(pestania, new OpcionesDeAccion(TimeoutMs: 3000));
        await actuador.TipearAsync(JsonNode.Parse("""{ "etiqueta": "Cuenta" }""")!, "El Tejar");
        await actuador.TipearAsync(JsonNode.Parse("""{ "etiqueta": "Clave" }""")!, "secreta123");
        await actuador.ClicAsync(JsonNode.Parse("""{ "css": "#combo" }""")!);
        await actuador.ClicAsync(JsonNode.Parse("""{ "css": "li.e-list-item", "conTexto": "Remito de Ventas" }""")!);
        await actuador.ClicAsync(JsonNode.Parse("""{ "rol": "button", "nombre": "Aceptar", "exacto": true }""")!);
        await Task.Delay(500);

        List<string> grabados;
        lock (pasos)
        {
            grabados = pasos.Select(p => p.ToJsonString()).ToList();
        }
        // Para un campo con etiqueta, rol + nombre gana: es el primero en el orden de Playwright (getByRole).
        Assert.Contains(grabados, p => p.Contains("\"tipear\"") && p.Contains("\"rol\":\"textbox\",\"nombre\":\"Cuenta\"") && p.Contains("El Tejar"));
        Assert.Contains(grabados, p => p.Contains("\"elegir\"") && p.Contains("Remito de Ventas"));
        Assert.Contains(grabados, p => p.Contains("\"clic\"") && p.Contains("Aceptar"));
        Assert.DoesNotContain(grabados, p => p.Contains("secreta123"));
        Assert.DoesNotContain(grabados, p => p.Contains("li.e-list-item"));
    }
}

public sealed class RevisionYGuardadoTest
{
    private static Grabacion Grabada() => new()
    {
        Nombre = "remito-venta",
        Pasos =
        [
            JsonNode.Parse("""{ "tipear": { "etiqueta": "Cuenta", "exacto": true }, "valor": "El Tejar" }""")!.AsObject(),
            JsonNode.Parse("""{ "elegir": { "etiqueta": "Fecha de entrega", "exacto": true }, "valor": "Remito de Ventas", "_tipo": "elegir" }""")!.AsObject(),
            JsonNode.Parse("""{ "clic": { "texto": "Sobra", "exacto": true } }""")!.AsObject(),
            JsonNode.Parse("""{ "numero": { "etiqueta": "Cantidad" }, "valor": "12,5" }""")!.AsObject(),
            JsonNode.Parse("""{ "elegir": { "placeholder": "Ingrese 3 caracteres" }, "valor": "Atanor", "_tipo": "buscar" }""")!.AsObject(),
        ],
    };

    [Fact]
    public void LaRevisionProponeNombresDeDatoYConvierteElBuscador()
    {
        var pasos = Grabada().Revisar();
        Assert.Equal("cuenta,fechaDeEntrega,,cantidad,ingrese3Caracteres", string.Join(",", pasos.Select(p => p.Dato)));
        Assert.Equal("buscar", pasos[4].Accion);
        Assert.False(pasos[1].Paso.ContainsKey("_tipo"));
    }

    [Fact]
    public void GuardaCaminoYCasoConLoElegido()
    {
        using var repo = new RepoDePrueba();
        var pasos = Grabada().Revisar();
        pasos[2].Incluir = false;
        pasos[1].Fijo = true;

        var resultado = GeneradorDeGrabacion.Guardar(repo.Raiz, pasos, ModoDeGuardado.CaminoYCaso, "RemitoVenta", @"OC\CVT", "g1-remito", @"_items\USER1", CatalogoDeCaminos.Cargar(repo.Raiz), new DateTime(2026, 12, 1));

        Assert.Equal(2, resultado.Archivos.Count);
        var camino = File.ReadAllText(Path.Combine(repo.Raiz, @"Caminos\OC\CVT\RemitoVenta.camino.json"));
        Assert.DoesNotContain("Sobra", camino);
        Assert.Contains("\"valor\": \"Remito de Ventas\"", camino);
        Assert.Contains("\"valor\": \"{cuenta}\"", camino);
        var caso = JsonNode.Parse(File.ReadAllText(Path.Combine(repo.Raiz, @"Casos\_items\USER1\g1-remito.json")))!;
        Assert.Equal("El Tejar", caso["datos"]!["cuenta"]!.GetValue<string>());
        Assert.Equal(12.5m, caso["datos"]!["cantidad"]!.GetValue<decimal>());
        Assert.Null(caso["datos"]!["fechaDeEntrega"]);

        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Empty(catalogo.Errores);
        Assert.Empty(ValidadorDeCaso.Validar(PruebasUI.Corrida.Caso.Leer(Path.Combine(repo.Raiz, @"Casos\_items\USER1\g1-remito.json")), catalogo));
    }

    [Fact]
    public void SoloCasoUsaLosDatosDelCaminoExistenteSinTocarlo()
    {
        using var repo = new RepoDePrueba();
        var ruta = repo.Escribir(@"Caminos\Existente.camino.json", """
            { "camino": "Existente", "datos": { "cuenta": { "tipo": "texto", "obligatorio": true }, "deposito": { "tipo": "texto", "obligatorio": true } },
              "pasos": [ { "tipear": { "etiqueta": "Cuenta" }, "valor": "{cuenta}" }, { "tipear": { "etiqueta": "Depósito" }, "valor": "{deposito}" } ] }
            """);
        var antes = File.ReadAllText(ruta);
        var pasos = Grabada().Revisar();

        var resultado = GeneradorDeGrabacion.Guardar(repo.Raiz, pasos, ModoDeGuardado.SoloCaso, "Existente", "", "g2", "_items", CatalogoDeCaminos.Cargar(repo.Raiz), DateTime.Now);

        Assert.Equal(antes, File.ReadAllText(ruta));
        Assert.Single(resultado.Archivos);
        Assert.Contains(resultado.Avisos, a => a.Contains("\"cantidad\" no está"));
        Assert.Contains(resultado.Avisos, a => a.Contains("obligatorio \"deposito\""));
    }

    [Fact]
    public void UnDobleClicGrabadoQuedaComoUnPaso()
    {
        var grabacion = new Grabacion
        {
            Nombre = "arbol",
            Pasos =
            [
                JsonNode.Parse("""{ "clic": { "texto": "Otra cosa" } }""")!.AsObject(),
                JsonNode.Parse("""{ "clic": { "texto": "Urea granel", "exacto": true } }""")!.AsObject(),
                JsonNode.Parse("""{ "clic": { "texto": "Urea granel", "exacto": true } }""")!.AsObject(),
                JsonNode.Parse("""{ "dobleClic": { "texto": "Urea granel", "exacto": true }, "_anularClics": 2 }""")!.AsObject(),
            ],
        };
        var pasos = grabacion.Revisar();
        Assert.Equal("clic,dobleClic", string.Join(",", pasos.Select(p => p.Accion)));
        Assert.False(pasos[1].Paso.ContainsKey("_anularClics"));
    }

    [Fact]
    public void NuncaPisaUnArchivoQueYaEsta()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\X\Ya.camino.json", "{}");
        Assert.Throws<InvalidOperationException>(() =>
            GeneradorDeGrabacion.Guardar(repo.Raiz, Grabada().Revisar(), ModoDeGuardado.SoloCamino, "Ya", "X", "c", "_items", new CatalogoDeCaminos(), DateTime.Now));
    }
}
