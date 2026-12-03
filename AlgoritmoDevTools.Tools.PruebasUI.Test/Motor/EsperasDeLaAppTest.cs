using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Motor;

/// <summary>El motivo que se muestra cuando aparece el cartel de error de Blazor.</summary>
public class EsperasDeLaAppTest
{
    private static readonly OpcionesDeLaApp App = new("https://localhost:5590", 10000, ["is already registered"]);

    [Fact]
    public void ElMotivoEsLaPrimeraExcepcionNoTolerada()
    {
        var motivo = EsperasDeLaApp.MensajeDelCartel("al arrancar",
        [
            "fail: Mapping for X is already registered",
            "crit: Microsoft.AspNetCore.Components.WebAssembly.Rendering.WebAssemblyRenderer[100]\n      Unhandled exception rendering component: The operation was canceled.\nSystem.OperationCanceledException: The operation was canceled.\n   at Algo.Metodo()\n   at Otro.Metodo()",
        ], App);

        Assert.StartsWith("Blazor mostró 'An unhandled error has occurred' al arrancar: crit:", motivo);
        Assert.Contains("System.OperationCanceledException", motivo);
        Assert.DoesNotContain("Otro.Metodo", motivo);
        Assert.DoesNotContain("already registered", motivo);
    }

    [Fact]
    public void SinExcepcionesEnLaConsolaMandaAMirarlaConF12()
    {
        var motivo = EsperasDeLaApp.MensajeDelCartel("al entrar", [], App);

        Assert.Contains("no llegó a la consola del browser de pruebas", motivo);
        Assert.Contains("F12", motivo);
    }

    [Fact]
    public void UnaExcepcionLargaSeRecortaA400Caracteres()
    {
        var motivo = EsperasDeLaApp.MensajeDelCartel("al arrancar", ["crit: " + new string('x', 1000)], App);

        Assert.Contains("x…", motivo);
        Assert.True(motivo.Length < 600);
    }
}
