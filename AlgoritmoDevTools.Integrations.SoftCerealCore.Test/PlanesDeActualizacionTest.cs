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
              "trial": {"result":{"ok":true,"message":"Aprobado"},"sha256":"candidato","mode":"checkout"},
              "staged": {"status":"ok","branch":"entrega","files":[{"path":"upgrade.sql","sha256":"original"}]},
              "installation": {"path":"install.sql","manifest":"manifest.json","current":false,"stagedCurrent":false}
            }
            """, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.True(estado.SqlEditado);
        Assert.True(estado.Trial?.Result.Ok);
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
