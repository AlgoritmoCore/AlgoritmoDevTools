using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Test;

/// <summary>El perfil predeterminado de Windows Terminal se lee y se cambia sin tocar el resto de su configuración.</summary>
public class TerminalDeWindowsTest
{
    private const string WindowsPowerShell = "{61c54bbd-c2c6-5271-96e7-009a87ff44bf}";

    [Fact]
    public void Cambia_solo_el_predeterminado_y_conserva_comentarios()
    {
        const string json = """
            {
                // "defaultProfile": "comentado",
                "$schema": "https://aka.ms/terminal-profiles-schema",
                "defaultProfile": "{61c54bbd-c2c6-5271-96e7-009a87ff44bf}", /* el mío */
                "copyOnSelect": true,
            }
            """;

        var nueva = TerminalDeWindows.ConPowerShell7PorDefecto(json);

        Assert.False(TerminalDeWindows.EsPorDefecto(json));
        Assert.True(TerminalDeWindows.EsPorDefecto(nueva));
        Assert.Equal(json.Replace(WindowsPowerShell, TerminalDeWindows.PerfilDePowerShell7), nueva);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "copyOnSelect": true }""")]
    [InlineData("""/* { */ { "copyOnSelect": true }""")]
    public void Agrega_el_predeterminado_si_no_esta(string json) =>
        Assert.True(TerminalDeWindows.EsPorDefecto(TerminalDeWindows.ConPowerShell7PorDefecto(json)));

    [Theory]
    [InlineData("""{ "guid": "{a}", "name": "Mi consola", "commandline": "C:\\pwsh\\pwsh.exe -NoLogo" }""", "{a}", true)]
    [InlineData("""{ "guid": "{a}", "name": "PowerShell", "source": "Windows.Terminal.PowershellCore" }""", "PowerShell", true)]
    [InlineData("""{ "guid": "{a}", "name": "Windows PowerShell", "commandline": "powershell.exe" }""", "{a}", false)]
    public void Reconoce_un_perfil_propio_de_PowerShell_7(string perfil, string elegido, bool esperado) =>
        Assert.Equal(esperado, TerminalDeWindows.EsPorDefecto(
            $$"""{ "defaultProfile": "{{elegido}}", "profiles": { "list": [ {{perfil}} ] } }"""));
}
