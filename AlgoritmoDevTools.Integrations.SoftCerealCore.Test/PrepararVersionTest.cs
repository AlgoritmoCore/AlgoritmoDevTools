using AlgoritmoDevTools.Integrations.SoftCerealCore.Actualizaciones;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Test;

public sealed class PrepararVersionTest
{
    private static readonly SolicitudPreparacion Parche = new(
        @"C:\Frontend con espacios", "patch", "2026.31", "ignorar", "cereales,frontend",
        "2026.31.1", "corrección #15", "revisar $variable & (datos)");

    [Fact]
    public void RechazaUnaVistaBloqueadaOConCamposEditados()
    {
        var servicio = new PrepararVersionService("sin script");
        var resultado = new ResultadoPreparacion { Ok = true, SuiteVersion = "2026.31.2" };
        var bloqueada = new VistaPreviaVersion(Parche, resultado);
        Assert.False(bloqueada.PermiteAplicar(Parche));
        var previa = new VistaPreviaVersion(Parche, resultado with { Token = "token" });
        Assert.True(previa.PermiteAplicar(Parche));
        foreach (var cambio in new[] { Parche with { Componentes = "full" }, Parche with { LineaBase = "" },
            Parche with { UiRoot = "otro" }, Parche with { Incidencia = "" }, Parche with { Tipo = "lts" } })
        {
            Assert.False(previa.PermiteAplicar(cambio));
            Assert.Throws<InvalidOperationException>(() => { _ = servicio.AplicarAsync(cambio, previa); });
        }
    }

    [Fact]
    public async Task ConservaArgumentosYTokenYSeparaLaVerificacionDelApply()
    {
        // El doble se ejecuta en el mismo pwsh que usa la aplicación. No contiene operaciones de Git.
        var carpeta = Directory.CreateTempSubdirectory("devtools prueba ");
        var dev = carpeta.CreateSubdirectory("Dev");
        var script = Path.Combine(dev.FullName, "Prepare-Release.ps1");
        try
        {
            await File.WriteAllTextAsync(script, """
                param($Action,$Result,$UiRoot,$Type,$Line,$Year,$Components,$Issue,$Advisory,$Baseline,$Token,$Version)
                $ok = $UiRoot -eq 'C:\Frontend con espacios'
                $data = @{ suiteVersion='2026.31.2'; message=$Result }
                switch ($Action) {
                  'status' { $data.needsBaseline=$true; $data.suggestedBaseline='2026.31.1'; $data.services=@('cereales') }
                  'check' { $ok = $ok -and !$Type -and !$Token -and ($Version -eq '2026.31.2') }
                  default {
                    if ($Type -eq 'patch') {
                      $ok = $ok -and !$Year -and ($Line -eq '2026.31') -and ($Components -eq 'cereales,frontend')
                    } else {
                      $ok = $ok -and !$Line -and !$Components -and ($Year -eq '2026') -and ($Type -eq 'lts')
                    }
                    $ok = $ok -and ($Baseline -eq '2026.31.1') -and ($Issue -eq 'corrección #15') -and ($Advisory -eq 'revisar $variable & (datos)')
                    if ($Action -eq 'preview' -and !$Token) { $data.token='abc123' }
                    elseif ($Action -eq 'apply' -and $Token -eq 'abc123') { $data.preparedVersion=$data.suiteVersion }
                    else { $ok=$false }
                  }
                }
                $data.ok = $ok
                if (!$ok) { $data.error = 'Error del preparador' }
                $data | ConvertTo-Json | Set-Content -LiteralPath $Result
                if (!$ok) { exit 1 }
                """);
            var servicio = new PrepararVersionService(carpeta.FullName);
            var estado = await servicio.EstadoAsync(Parche.UiRoot);
            Assert.True(estado.NeedsBaseline);
            Assert.Equal(Parche.LineaBase, estado.SuggestedBaseline);
            Assert.Equal("cereales", Assert.Single(estado.Services));
            Assert.False(File.Exists(estado.Message));
            var previa = await servicio.PrevisualizarAsync(Parche);
            Assert.True(previa.PermiteAplicar(Parche));
            var aplicada = await servicio.AplicarAsync(Parche, previa);
            Assert.Equal("2026.31.2", aplicada.PreparedVersion);
            Assert.True((await servicio.VerificarAsync(Parche.UiRoot, aplicada.PreparedVersion)).Ok);
            var lts = Parche with { Tipo = "lts", Anio = "2026" };
            Assert.True((await servicio.PrevisualizarAsync(lts)).PermiteAplicar(lts));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => servicio.VerificarAsync(Parche.UiRoot, "2026.31.3"));
            Assert.Equal("Error del preparador", error.Message);
        }
        finally
        {
            File.Delete(script);
            dev.Delete();
            carpeta.Delete();
        }
    }
}
