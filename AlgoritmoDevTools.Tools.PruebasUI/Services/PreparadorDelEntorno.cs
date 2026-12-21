using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>
/// Antes de cada tanda (la del play y la del MCP): si el back y el front corren, no hace nada; si alguno no corre, lo
/// levanta compilando y espera a que quede arriba. Primero el back y después el front, de a uno.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
public sealed class PreparadorDelEntorno(IBackDeLaApp? back, IPiezaDelEntorno front)
{
    /// <summary>Lo que espera al back. Es una estimación: se ajusta con la primera medición real.</summary>
    public static readonly TimeSpan EsperaDelBack = TimeSpan.FromMinutes(10);

    /// <summary>Lo que espera al front. Es una estimación: se ajusta con la primera medición real.</summary>
    public static readonly TimeSpan EsperaDelFront = TimeSpan.FromMinutes(8);

    /// <summary>Código de error estable que la tanda deja en sus avisos y el MCP devuelve.</summary>
    public const string NoLevanta = "entorno_no_levanta";

    /// <summary>Null si el entorno quedó listo; si no, <c>entorno_no_levanta: …</c> con el motivo.</summary>
    /// <param name="informar">Recibe lo que se está haciendo, para el «Estado:» de la pantalla.</param>
    public async Task<string?> PrepararAsync(Action<string> informar, CancellationToken cancelacion)
    {
        // Sin back registrado (los tests, o un DevTools sin el Selector) sólo se mira el front.
        if (back is not null && !await back.CorriendoAsync(cancelacion))
        {
            informar("Levantando el back (tye, compilando)...");
            if (await back.LevantarAsync(EsperaDelBack, cancelacion) is { } motivo)
            {
                return $"{NoLevanta}: el back no levantó. {motivo}";
            }
        }
        if (!await front.CorriendoAsync(cancelacion))
        {
            informar("Levantando el front (compilando)...");
            if (await front.LevantarAsync(EsperaDelFront, cancelacion) is { } motivo)
            {
                return $"{NoLevanta}: el front no levantó. {motivo}";
            }
        }
        return null;
    }
}

/// <summary>
/// El front de la app para el preparador: corre si la app responde (sea el de DevTools o uno ajeno); si no, lo levanta
/// compilando con <see cref="FrontDeLaApp"/> y espera a que responda.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
internal sealed class FrontParaLaTanda(FrontDeLaApp front, Func<ConfiguracionDePruebas> configuracion) : IPiezaDelEntorno
{
    private const int LineasDelMotivo = 20;

    public Task<bool> CorriendoAsync(CancellationToken cancelacion) =>
        ChequeoDeInstalacion.AppRespondeAsync(configuracion().UrlBase, cancelacion);

    public async Task<string?> LevantarAsync(TimeSpan espera, CancellationToken cancelacion)
    {
        var comando = ComandoDelFront.De(configuracion(), compilar: true);
        // Si ya hay uno compilando o arrancando (propio o ajeno), LevantarAsync no lanza otro: queda esperarlo.
        await front.LevantarAsync(comando, cancelacion);
        var limite = DateTime.UtcNow + espera;
        while (DateTime.UtcNow < limite)
        {
            if (front.Estado == EstadoDelFront.Fallo)
            {
                return $"{front.Detalle}{UltimasLineas()}";
            }
            if (await ChequeoDeInstalacion.AppRespondeAsync(comando.Url, cancelacion))
            {
                return null;
            }
            await Task.Delay(TimeSpan.FromSeconds(3), cancelacion);
        }
        return $"No respondió en {comando.Url} en {espera.TotalMinutes:0} minutos.{UltimasLineas()}";
    }

    private string UltimasLineas()
    {
        var lineas = front.Lineas.TakeLast(LineasDelMotivo).ToList();
        return lineas.Count == 0 ? "" : $" Últimas líneas de {front.Log}:{Environment.NewLine}{string.Join(Environment.NewLine, lineas)}";
    }
}
