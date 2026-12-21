using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Services.Mcp;

namespace AlgoritmoDevTools.Tools.PruebasUI.Test.Mcp;

/// <summary>El nombre del pipe sale de la carpeta del ejecutable: el instalado y el de Debug no se cruzan.</summary>
public sealed class CanalDelMcpTest
{
    [Fact]
    public void ElNombreDelPipeEsEstableParaUnaRutaYDistintoParaOtra()
    {
        var instalado = CanalDelMcp.NombreDelPipe(@"C:\Users\x\AppData\Local\AlgoritmoDevTools");

        Assert.Equal(instalado, CanalDelMcp.NombreDelPipe(@"C:\Users\x\AppData\Local\AlgoritmoDevTools"));
        // La misma carpeta escrita con otra caja o con la barra final es la misma.
        Assert.Equal(instalado, CanalDelMcp.NombreDelPipe(@"c:\users\X\AppData\Local\AlgoritmoDevTools\"));
        Assert.NotEqual(instalado, CanalDelMcp.NombreDelPipe(@"C:\repos\AlgoritmoDevTools\AlgoritmoDevTools.Shell\bin\Debug\net10.0-windows\win-x64"));
        Assert.StartsWith(CanalDelMcp.Prefijo, instalado);
        Assert.Matches("^[0-9a-f]{8}$", instalado[CanalDelMcp.Prefijo.Length..]);
    }

    [Fact]
    public void UnPedidoYUnaRespuestaVanYVuelvenEnUnaLinea()
    {
        var pedido = new PedidoDelMcp(7, "correr", new JsonObject { ["pedido"] = "OperacionCVT/Base/f3-1", ["hasta"] = "Confirmar" });

        var linea = CanalDelMcp.Serializar(pedido);
        var leido = CanalDelMcp.Leer<PedidoDelMcp>(linea)!;

        Assert.DoesNotContain('\n', linea);
        Assert.Equal(7, leido.Id);
        Assert.Equal("correr", leido.Herramienta);
        Assert.Equal("Confirmar", leido.Argumentos!["hasta"]!.GetValue<string>());

        var error = CanalDelMcp.Leer<RespuestaDelMcp>(CanalDelMcp.Serializar(new RespuestaDelMcp(7, false, Error: CodigosDelMcp.Ocupado, Detalle: "Corriendo f2-4 (2 de 5 casos)")))!;
        Assert.False(error.Ok);
        Assert.Equal("ocupado", error.Error);
    }
}
