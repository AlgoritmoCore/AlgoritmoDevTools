using System.Text.Json;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Actualizaciones;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Test;

public class PlanesDeActualizacionTest
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReensayoDelArchivoUsaLaHuellaElegidaSinRegenerar(bool agregarAGit)
    {
        const string plan = @"C:\Core de prueba\Deploy\Database\UpgradePlans\2026.99.1\plan.json";
        const string huella = "abc";
        var args = PlanesDeActualizacionService.ArgumentosParaEnsayarSqlActual(plan, huella, "local", agregarAGit);

        Assert.Equal(new[] { "db", "test-upgrade", "-Plan", plan, "-UseCurrentSql", "-ExpectedSha256", huella, "-Profile", "local" },
            args.Take(9));
        Assert.Equal(agregarAGit ? new[] { "-Stage" } : [], args.Skip(9));
    }

    [Theory]
    [InlineData(false, "ref de prueba", "ref de prueba")]
    [InlineData(true, " ref de prueba ", "ref de prueba")]
    [InlineData(true, null, null)]
    [InlineData(false, " ", null)]
    public void AlEnsayarSqlDelCheckoutEnviaElCatalogoCuandoSeSeleccionaUnaReferenciaAlternativa(
        bool integral, string? referencia, string? referenciaEsperada)
    {
        var args = PlanesDeActualizacionService.ArgumentosParaEnsayarSqlActual("plan.json", "abc", "local",
            agregarAGit: true, conservarBase: true, referencia: referencia, integral: integral);

        Assert.Contains("-Stage", args);
        Assert.Contains("-KeepTrialDatabase", args);
        Assert.Equal(integral, args.Contains("-Integral"));
        Assert.Equal("local", PlanesDeActualizacionService.OpcionDeEnsayo(args, "-Profile"));
        Assert.Equal(referenciaEsperada, PlanesDeActualizacionService.OpcionDeEnsayo(args, "-TrialReference"));
    }

    [Theory]
    [InlineData(true, "abc", "plan.json", "integral")]
    [InlineData(false, "ABC", "plan.json", "independent")]
    [InlineData(true, "anterior", "plan.json", null)]
    [InlineData(true, "abc", "otro-plan.json", null)]
    public void IdentificaUnFalloPrevioAlEnsayoDeLaRevisionActual(
        bool integral, string huellaActual, string planActual, string? alcanceEsperado)
    {
        var argumentos = PlanesDeActualizacionService.ArgumentosParaEnsayarSqlActual("plan.json", "abc", "local",
            agregarAGit: true, integral: integral).ToArray();
        var estado = new EstadoDeEjecucion(PlanesDeActualizacionService.AccionEnsayar, "local", "ensayo.log", 0, DateTime.Now, null);
        var intento = new EnsayoRegistrado(estado, new() { Error = "Falta la instalación acreditada." }, 1, argumentos);

        Assert.Equal(alcanceEsperado, intento.AlcanceDelFalloPrevioAlEnsayo(planActual, huellaActual));
        Assert.Null((intento with { Argumentos = ["db", "test-published-delivery"] })
            .AlcanceDelFalloPrevioAlEnsayo(planActual, huellaActual));
        Assert.Null((intento with { Datos = new() { Trial = new(false, "Falló SQL", null, null) } })
            .AlcanceDelFalloPrevioAlEnsayo(planActual, huellaActual));
    }

    [Theory]
    [InlineData(PlanesDeActualizacionService.AccionTraerReferencia, false)]
    [InlineData(PlanesDeActualizacionService.AccionEnsayar, true)]
    [InlineData(PlanesDeActualizacionService.AccionInstalar, true)]
    public void UnaCopiaDeReferenciaEnCursoDebePoderLimpiarAntesDeSalir(string accion, bool sePuedeDetener)
    {
        var estado = new EstadoDeEjecucion(accion, "local", "operacion.log", 0, DateTime.Now, null);

        Assert.Equal(sePuedeDetener, EjecucionDesacoplada.PuedeDetener(estado));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("localhost,1433", true)]
    [InlineData("TCP:127.0.0.1,1444", true)]
    [InlineData("[::1]", true)]
    [InlineData(@".\SQLExpress2025", true)]
    [InlineData(@"LOCALHOST\SQLExpress2025", true)]
    [InlineData(@"localhost\SQL_2025", true)]
    [InlineData(@"servidor\SQLExpress2025", false)]
    [InlineData(@"localhost\SQL-2025", false)]
    [InlineData(@"localhost\abcdefghijklmnopq", false)]
    [InlineData("localhost.example,1433", false)]
    [InlineData("np:localhost", false)]
    [InlineData("10.1.85.207,1433", false)]
    public void CopiaDeReferenciaAdmiteSoloPerfilesDeLoopback(string? servidor, bool esperado)
    {
        Assert.Equal(esperado, PlanesDeActualizacionService.EsServidorDeReferenciaLocal(servidor));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  Referencia local  ", "Referencia local")]
    public void CopiaDeReferenciaFijaElPlanYElPerfilConfirmados(string? referencia, string? esperado)
    {
        var args = PlanesDeActualizacionService.ArgumentosParaTraerReferencia("plan.json", "abc", "local", "localhost,1433", referencia);

        Assert.Equal(new[] { "db", "copy-upgrade-reference", "-Plan", "plan.json", "-Profile", "local",
            "-ExpectedPlanSha256", "abc", "-ExpectedServer", "localhost,1433" }, args.Take(10));
        Assert.Equal(esperado is null ? [] : new[] { "-TrialReference", esperado }, args.Skip(10));
    }

    [Theory]
    [InlineData(true, true, "b", false, false, false)]  // La instalación acredita el destino.
    [InlineData(true, false, null, true, true, false)]   // El salto acredita el destino.
    [InlineData(true, true, "a", false, false, true)]   // La instalación era de otro commit.
    [InlineData(true, false, "b", false, true, true)]   // Evidencia vencida.
    [InlineData(true, false, "b", true, false, true)]   // Ensayo fallido.
    [InlineData(false, true, "b", true, true, true)]    // Hubo cambios de código.
    [InlineData(false, false, null, false, false, true)] // Plan previo a la preparación.
    public void SoloLaConsolidacionSqlAcreditadaConservaElDestinoDelPlan(
        bool revisionVigente, bool instalacion, string? origen, bool salto, bool aprobado, bool ofrecer)
    {
        var estado = JsonSerializer.Deserialize<EstadoDeConsolidacion>(JsonSerializer.Serialize(new
        {
            version = "2026.31.2", branch = "entrega", publication = new { status = "unpublished" },
            targetCommit = "B", targetRevisionCurrent = revisionVigente, current = salto,
            trial = new { result = new { ok = aprobado } },
            installation = new { sourceCommit = origen, current = instalacion }
        }), JsonSerializerOptions.Web)!;
        var checkout = new CommitDelCheckout("2026.31.2", "C", "entrega");
        Assert.Equal(ofrecer, estado.PuedeRegenerarConCheckout(checkout));
        Assert.False(estado.PuedeRegenerarConCheckout(checkout with { Commit = "b" }));
        Assert.False(estado.PuedeRegenerarConCheckout(checkout with { Version = "2026.31.3" }));
        Assert.False(estado.PuedeRegenerarConCheckout(checkout with { Rama = "otra" }));
        var publicada = estado with { Publication = estado.Publication with { Status = "published" } };
        Assert.False(publicada.PuedeRegenerarConCheckout(checkout));
    }

    [Fact]
    public void EstadoDeCoreDistingueLaRevisionActualDeLaAnteriorEnGit()
    {
        var estado = JsonSerializer.Deserialize<EstadoDeConsolidacion>("""
            {
              "version": "2026.99.1",
              "branch": "entrega",
              "publication": {"status":"unpublished"},
              "plan": "plan.json",
              "path": "upgrade.sql",
              "sha256": "candidato",
              "generatedSha256": "original",
              "current": true,
              "stagedCurrent": false,
              "trial": {"result":{"ok":true,"message":"Aprobado","scope":"independent"},"sha256":"candidato","mode":"checkout"},
              "staged": {"status":"ok","branch":"entrega","files":[{"path":"upgrade.sql","sha256":"original"}]},
              "installation": {"path":"install.sql","manifest":"manifest.json","current":false,"stagedCurrent":false}
            }
            """, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.True(estado.SqlEditado);
        Assert.True(estado.Trial?.Result.Ok);
        Assert.Equal("independent", estado.Trial?.Result.Scope);
        Assert.True(estado.Current);
        Assert.False(estado.StagedCurrent);
        Assert.Equal("original", Assert.Single(estado.Staged!.Files).Sha256);
        Assert.False(estado.Installation.Current);
    }

    [Fact]
    public void AvanceEnVivoConservaLaUltimaSecuenciaDeCadaEtapa()
    {
        using var carpeta = new CarpetaTemporal();
        var log = carpeta.Escribir("ensayo.log", "Salida de diagnóstico");
        carpeta.Escribir("ensayo.log.stderr", """
            [ETAPA] {"sequence":1,"stage":"generate","status":"running","message":"Generando"}
            [ETAPA] {"sequence":3,"stage":"generate","status":"ok","message":"SQL generado"}
            [ETAPA] {"sequence":2,"stage":"generate","status":"running","message":"Generando"}
            [ETAPA] {"sequence":4,"stage":"execute","status":"running","message":"Ejecutando"}
            [ETAPA] {"sequence":5,
            """);
        var estado = new EstadoDeEjecucion(PlanesDeActualizacionService.AccionEnsayar, "local", log, 0, DateTime.Now, null);

        var (etapas, actualizado) = PlanesDeActualizacionService.Progreso(estado);

        Assert.Equal(["ok", "running"], etapas.Select(etapa => etapa.Status));
        Assert.NotNull(actualizado);
        Assert.Contains("Salida de diagnóstico", PlanesDeActualizacionService.LeerRegistro(estado));
    }

    [Theory]
    [InlineData(false, "skipped", false, false)]
    [InlineData(true, "failed", true, true)]
    [InlineData(true, "ok", true, false)]
    public void RecuperaElResultadoEstructuradoAunqueLaCliTermineConError(
        bool ensayoOk, string git, bool aprobado, bool pendiente)
    {
        using var carpeta = new CarpetaTemporal();
        var log = carpeta.Escribir("ensayo.log", "");
        carpeta.Escribir("ensayo.log.exit", git == "ok" ? "0" : "1");
        carpeta.Escribir("ensayo.log.json", $$"""
            {
              "trial": {"ok": {{ensayoOk.ToString().ToLowerInvariant()}}, "message": "Ensayo"},
              "git": {"requested": true, "status": "{{git}}", "branch": "entrega", "files": [{"path": "install.sql", "sha256": "abc"}]},
              "stages": [{"sequence": 3, "stage": "verify", "status": "ok", "message": "Paquete verificado"}]
            }
            """);
        var estado = new EstadoDeEjecucion(PlanesDeActualizacionService.AccionInstalar, "local", log, 0, DateTime.Now, null);

        var datos = PlanesDeActualizacionService.Resultado(estado);
        var codigo = EjecucionDesacoplada.CodigoDeSalida(estado)!.Value;
        var ensayo = new EnsayoRegistrado(estado, datos, codigo, null);
        var (etapas, actualizado) = PlanesDeActualizacionService.Progreso(estado, datos);

        Assert.Equal(aprobado, ensayo.Aprobado);
        Assert.Equal(pendiente, ensayo.PendienteDeGit);
        Assert.Equal("install.sql", Assert.Single(datos!.Git!.Files).Path);
        Assert.Equal("verify", Assert.Single(etapas).Stage);
        Assert.NotNull(actualizado);
    }
}
