using System.Text.Json;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>El navegador de pruebas: cuál usar y el tamaño fijo de la pantalla probada.</summary>
public sealed class ConfiguracionDelNavegador
{
    public string Preferido { get; init; } = "msedge";
    public string Alternativo { get; init; } = "chrome";
    public int[] Viewport { get; init; } = [1440, 900];

    /// <summary>
    /// Lanza el browser de pruebas con <c>--remote-debugging-port=0</c> en lugar del pipe, para engancharse desde afuera
    /// (el puerto queda en <c>perfil\DevToolsActivePort</c>). Sólo para diagnosticar: cualquier proceso local puede
    /// conectarse a ese puerto y leer las cookies de la sesión. Se prende con <c>navegador.puertoDeDepuracion: true</c> en
    /// <c>pruebas.json</c>; la plantilla lo trae en <c>false</c>.
    /// </summary>
    /// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 3 «Puerto de depuración a pedido».</remarks>
    public bool PuertoDeDepuracion { get; init; }
}

/// <summary>El front de la app: el proyecto (relativo al repo "ui") y el perfil de su launchSettings.json.</summary>
public sealed class ConfiguracionDelFront
{
    public string Proyecto { get; init; } = @"Algoritmo.SoftCerealCore.UI.WASM\Server\Algoritmo.SoftCerealCore.UI.WASM.Server.csproj";
    public string Perfil { get; init; } = "WASM.Server DEV";
}

/// <summary><c>pruebas.json</c> del repo de pruebas: la app, los tiempos, los repos a anotar, la base y el navegador.</summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class ConfiguracionDePruebas
{
    private static readonly JsonSerializerOptions Lectura = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    // https: el front redirige http://localhost:5190 a este, y la cookie __Host- del BFF y el localStorage son de acá.
    public string UrlBase { get; init; } = "https://localhost:5590";
    public int TimeoutMs { get; init; } = 30000;
    public int VerificarTimeoutMs { get; init; } = 5000;
    public int ArranqueTimeoutMs { get; init; } = 240000;
    public int LentitudMs { get; init; } = 250;
    public List<string> ErroresDeArranqueTolerados { get; init; } = [];
    public Dictionary<string, string> Repos { get; init; } = new() { ["ui"] = @"..\Algoritmo.SoftCerealCore.UI", ["back"] = @"..\AlgoritmoCore" };
    public ConexionBaseLocal BaseLocal { get; init; } = new();
    public ConfiguracionDelNavegador Navegador { get; init; } = new();
    public ConfiguracionDelFront Front { get; init; } = new();

    /// <summary>
    /// La carpeta de los planes de las US y los BUG (<c>&lt;NRO&gt; - &lt;Título&gt;\</c>), relativa a la raíz del repo de pruebas.
    /// Va aparte de <c>Repos</c> para que su estado git no se anote en cada resultado.
    /// </summary>
    /// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
    public string Planes { get; init; } = @"..\.planes";

    /// <summary>La carpeta del repo de pruebas.</summary>
    public string Raiz { get; private set; } = "";

    public string Casos => Path.Combine(Raiz, "Casos");
    public string Defectos => Path.Combine(Raiz, "Defectos");
    public string CarpetaDePlanes => Path.GetFullPath(Path.Combine(Raiz, Planes));

    public OpcionesDeLaApp App => new(UrlBase, ArranqueTimeoutMs, ErroresDeArranqueTolerados);

    public static ConfiguracionDePruebas Cargar(string raiz)
    {
        var archivo = Path.Combine(raiz, "pruebas.json");
        var configuracion = File.Exists(archivo)
            ? JsonSerializer.Deserialize<ConfiguracionDePruebas>(File.ReadAllText(archivo), Lectura) ?? new()
            : new ConfiguracionDePruebas();
        configuracion.Raiz = raiz;
        return configuracion;
    }
}
