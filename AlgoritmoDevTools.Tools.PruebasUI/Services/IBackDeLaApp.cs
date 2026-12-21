namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>Una pieza del entorno que la tanda necesita corriendo: el back o el front.</summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
public interface IPiezaDelEntorno
{
    /// <summary>Si ya corre: entonces no se toca.</summary>
    Task<bool> CorriendoAsync(CancellationToken cancelacion);

    /// <summary>La levanta compilando y espera a que quede arriba. Null si quedó arriba; si no, el motivo.</summary>
    Task<string?> LevantarAsync(TimeSpan espera, CancellationToken cancelacion);
}

/// <summary>
/// El back de la app (hoy tye, con <c>dev.ps1 run</c>). PruebasUI sólo referencia Core: la implementación vive en la UI
/// (<c>BackConTye</c>), que conoce el Selector de tye.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
public interface IBackDeLaApp : IPiezaDelEntorno
{
    /// <summary>Si el entorno se levanta (o se levantó) con <c>--watch</c>: sin watch, un arreglo en el back no se toma solo.</summary>
    bool ConWatch { get; }

    /// <summary>Cómo está el back, para <c>estado_del_entorno</c>: si responde y qué servicios no están listos.</summary>
    Task<EstadoDelBack> EstadoAsync(CancellationToken cancelacion);
}

/// <summary>El back según el panel de tye: si responde, cuántos servicios hay, cuántos listos y cuáles no.</summary>
public sealed record EstadoDelBack(bool Responde, int Servicios, int Listos, IReadOnlyList<string> NoListos);
