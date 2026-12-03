using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Test.Lenguaje;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Corrida;

/// <summary>Registrar un defecto desde una falla, reconocerlo abierto en la próxima y los rodeos (<c>siDefecto</c>) del camino.</summary>
public sealed class DefectosTest
{
    // La falla real de f2-1 (USER198207): la opción «<Todos>» del combo Tipo Flete sale en blanco.
    private const string MotivoDelCombo = """El combo {"css":".e-ddl","tiene":{"css":"label","conTexto":"Tipo Flete","conTextoExacto":true},"primero":true,"dentroDe":{"css":".e-dialog","conTexto":"Creación de nuevo item","ultimo":true}} no tiene la opción «<Todos>». Muestra:  | Corto | Largo.""";

    [Fact]
    public void ElTextoQueLoDelataSaleDelMotivoSinElSelectorNiLasOpciones()
    {
        var texto = RegistroDeDefectos.TextoQueLoDelata(MotivoDelCombo);

        Assert.Equal("no tiene la opción «<Todos>»", texto);
        Assert.Contains(texto!, MotivoDelCombo);
        Assert.Null(RegistroDeDefectos.TextoQueLoDelata(null));
    }

    [Fact]
    public void ElTemaDelArchivoEsElTituloCortoYSinAcentos()
    {
        // Corta por palabras enteras antes de los 45 caracteres.
        Assert.Equal("el-combo-tipo-flete-muestra-la-opcion-todos", RegistroDeDefectos.Tema("El combo Tipo Flete muestra la opción «Todos» en blanco"));
        Assert.Equal("defecto", RegistroDeDefectos.Tema("¿?"));
    }

    [Fact]
    public void LaPropuestaVaALaCarpetaDelCaminoYDiceDondeSeReprodujo()
    {
        using var repo = new RepoDePrueba();
        var camino = repo.Escribir(@"Caminos\OperacionesComerciales\ServiciosFleteACobrarProducto\ServicioFleteACobrarProducto.camino.json", "{}");
        var configuracion = ConfiguracionDePruebas.Cargar(repo.Raiz);

        var propuesta = RegistroDeDefectos.Proponer(configuracion, camino, "f2-1-imputacion-glifosato-todos-null", @"_items\USER198207",
            "USER198207", "Elegir el Tipo Flete", MotivoDelCombo, "20261202-183434", new DateTime(2026, 12, 2, 18, 40, 0));

        Assert.Equal(@"Frontend\OperacionesComerciales\ServiciosFleteACobrarProducto", propuesta.Carpeta);
        Assert.StartsWith("reproducido · el 02/12/2026", propuesta.Estado);
        Assert.Equal("no tiene la opción «<Todos>»", propuesta.SeDetectaPor);
        Assert.Contains("paso «Elegir el Tipo Flete»", propuesta.ComoSeReproduce);
        Assert.Equal("USER198207, 02/12/2026.", propuesta.EncontradoEn);

        var sinCamino = RegistroDeDefectos.Proponer(configuracion, null, "x", "", null, null, null, "c", DateTime.Now);
        Assert.Equal(@"Frontend\Infraestructura", sinCamino.Carpeta);
    }

    [Fact]
    public void RegistradoLoLeeElRegistroConElProximoNumeroYLaProximaFallaLoDetectaAbierto()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Defectos\Frontend\Infraestructura\DI-019-otro.md", "# DI-019 · Otro\n\n- **Estado:** corregido · ya está\n- **Se detecta por:** `no tiene la opción «<Todos>»`\n");
        var configuracion = ConfiguracionDePruebas.Cargar(repo.Raiz);

        var defecto = RegistroDeDefectos.Escribir(configuracion, new DefectoNuevo(
            "El combo Tipo Flete muestra la opción Todos en blanco", @"Frontend\OperacionesComerciales\ServiciosFleteACobrarProducto",
            "reproducido · corrida 20261202-183434", "no tiene la opción «<Todos>»", MotivoDelCombo, "caso f2-1.", "USER198207, 02/12/2026."));

        Assert.Equal("DI-020", defecto.Numero);
        Assert.True(File.Exists(Path.Combine(repo.Raiz, defecto.Archivo)));
        Assert.EndsWith(@"DI-020-el-combo-tipo-flete-muestra-la-opcion-todos.md", defecto.Archivo);
        var leido = Assert.Single(Alertas.Registro(configuracion), d => d.Numero == "DI-020");
        Assert.Equal("El combo Tipo Flete muestra la opción Todos en blanco", leido.Titulo);
        Assert.True(leido.Abierto);
        Assert.Equal(["no tiene la opción «<Todos>»"], leido.SeDetectaPor);

        // Los dos lo delatan, pero sólo el abierto hace que la falla cuente como DEFECTO.
        var alertas = Alertas.Detectar(configuracion, MotivoDelCombo, []);
        Assert.Equal(["DI-019", "DI-020"], alertas.Select(a => a.Registrado).Order());
        Assert.Equal(["DI-020"], alertas.Where(a => a.Abierta).Select(a => a.Registrado));
    }

    [Fact]
    public void NoSeRegistraFueraDeFrontendOBackendNiSinTitulo()
    {
        using var repo = new RepoDePrueba();
        var configuracion = ConfiguracionDePruebas.Cargar(repo.Raiz);
        DefectoNuevo Con(string titulo, string carpeta) => new(titulo, carpeta, "sospecha", null, "s", "c", "e");

        Assert.Throws<InvalidOperationException>(() => RegistroDeDefectos.Escribir(configuracion, Con("Algo", @"..\Casos")));
        Assert.Throws<InvalidOperationException>(() => RegistroDeDefectos.Escribir(configuracion, Con("Algo", "Otra")));
        Assert.Throws<InvalidOperationException>(() => RegistroDeDefectos.Escribir(configuracion, Con(" ", @"Frontend\Infraestructura")));
        Assert.Empty(Alertas.Registro(configuracion));
    }

    [Fact]
    public void UnDefectoSinTextoDelataCualquierFallaYUnoCorregidoNoEstaAbierto()
    {
        var deComportamiento = new Defecto("DI-001", "x", "avisado · a Facundo", [], "a.md");
        Assert.True(deComportamiento.Delata("lo que sea"));
        Assert.True(deComportamiento.Abierto);

        var corregido = new Defecto("DI-002", "x", "Corregido · en master", ["texto"], "b.md");
        Assert.False(corregido.Abierto);
        Assert.False(corregido.Delata("otra cosa"));
    }

    private const string CaminoConRodeo = """
        { "camino": "Imputacion",
          "datos": { "tipoFlete": { "tipo": "texto" } },
          "pasos": [
            { "navegar": "/imputacion" },
            { "hasta": "pantalla" },
            { "paso": "Elegir el Tipo Flete", "elegir": { "css": ".e-ddl" }, "valor": "{tipoFlete}",
              "siDefecto": { "DI-020": { "posicion": 1 } } },
            { "clic": { "texto": "Otro" }, "siDefecto": { "DI-021": [ { "tecla": "Escape" }, { "clic": { "texto": "Otro" }, "forzar": true } ] } },
            { "hasta": "item" } ] }
        """;

    private const string CaminoSinRodeo = """
        { "camino": "Imputacion",
          "datos": { "tipoFlete": { "tipo": "texto" } },
          "pasos": [
            { "navegar": "/imputacion" },
            { "hasta": "pantalla" },
            { "paso": "Elegir el Tipo Flete", "elegir": { "css": ".e-ddl" }, "valor": "{tipoFlete}" },
            { "clic": { "texto": "Otro" } },
            { "hasta": "item" } ] }
        """;

    [Fact]
    public void ElRodeoValidaYNoCambiaLaHuellaDeLosTramos()
    {
        using var repo = new RepoDePrueba();
        var archivo = repo.Escribir(@"Caminos\Imputacion.camino.json", CaminoConRodeo);
        var con = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Empty(con.Errores);
        var item = Versiones.HuellaDelTramo(con.Caminos["Imputacion"], con, "item");

        File.WriteAllText(archivo, CaminoSinRodeo);
        var sin = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Empty(sin.Errores);
        Assert.Equal(item, Versiones.HuellaDelTramo(sin.Caminos["Imputacion"], sin, "item"));
    }

    [Theory]
    [InlineData("""{ "si": "{x}", "pasos": [], "siDefecto": { "DI-020": {} } }""", "va en un paso que hace algo")]
    [InlineData("""{ "clic": { "texto": "A" }, "siDefecto": { "020": {} } }""", "números de defecto")]
    [InlineData("""{ "clic": { "texto": "A" }, "siDefecto": { "DI-020": [ { "hasta": "otro" } ] } }""", "un rodeo no lleva marcas")]
    [InlineData("""{ "clic": { "texto": "A" }, "siDefecto": { "DI-020": [ { "si": "{x}", "pasos": [ { "graba": "algo" } ] } ] } }""", "un rodeo no lleva marcas")]
    [InlineData("""{ "clic": { "texto": "A" }, "siDefecto": { "DI-020": { "tecla": "Escape" } } }""", "cambia claves del mismo paso")]
    [InlineData("""{ "clic": { "texto": "A" }, "siDefecto": { "DI-020": "posicion 1" } }""", "un objeto (claves que cambian en el paso) o una lista")]
    public void UnRodeoMalArmadoNoValida(string paso, string motivo)
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Mal.camino.json", $$"""{ "camino": "Mal", "datos": { "x": { "tipo": "texto" } }, "pasos": [ {{paso}} ] }""");
        var catalogo = CatalogoDeCaminos.Cargar(repo.Raiz);
        Assert.Contains(catalogo.Errores, e => e.Motivo.Contains(motivo));
        Assert.False(catalogo.Caminos.ContainsKey("Mal"));
    }

    [Fact]
    public void ElegirPorPosicionNoNecesitaValor()
    {
        using var repo = new RepoDePrueba();
        repo.Escribir(@"Caminos\Pos.camino.json", """{ "camino": "Pos", "pasos": [ { "elegir": { "css": ".e-ddl" }, "posicion": 1 } ] }""");
        Assert.Empty(CatalogoDeCaminos.Cargar(repo.Raiz).Errores);
    }
}
