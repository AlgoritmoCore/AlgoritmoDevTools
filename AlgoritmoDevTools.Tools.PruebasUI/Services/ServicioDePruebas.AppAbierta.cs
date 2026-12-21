using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>
/// La pestaña con la app ya arrancada que dejó la última tanda cuyo último caso terminó bien, para que la próxima no
/// vuelva a pasar por «Preparando su espacio de trabajo». <see cref="VersionDeLaUi"/> es la del repo de la UI cuando
/// quedó: si cambió, la pestaña corre un wasm viejo y no se reusa.
/// </summary>
internal sealed record AppAbierta(Pestania Pestania, NavegadorDePruebas Navegador, string UrlBase, string? VersionDeLaUi);

/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § «La app queda abierta entre tandas».</remarks>
public sealed partial class ServicioDePruebas
{
    private AppAbierta? _appAbierta;

    /// <summary>
    /// Al terminar un trabajador: deja su pestaña como app abierta si el último caso terminó bien (<paramref name="arrancada"/>),
    /// la tanda no se detuvo ni corrió aislada, y no quedó ya otra (con varios trabajadores, gana el primero). Devuelve si la dejó.
    /// </summary>
    private bool DejarAppAbierta(Pestania pestania, NavegadorDePruebas navegador, bool arrancada, OpcionesDeCorrida opciones,
        string urlBase, string? versionDeLaUi, CancellationToken cancelacion)
    {
        if (!arrancada || opciones.Aislado || cancelacion.IsCancellationRequested || !navegador.Vivo)
        {
            return false;
        }
        return Interlocked.CompareExchange(ref _appAbierta, new AppAbierta(pestania, navegador, urlBase, versionDeLaUi), null) is null;
    }

    /// <summary>
    /// Al empezar una tanda que no sigue un tramo retenido: la app abierta si todavía sirve (mismo browser, la pestaña sigue
    /// en el panel, misma URL, misma versión de la UI y la tanda no es aislada). Si no sirve, la cierra.
    /// </summary>
    private async Task<AppAbierta?> TomarAppAbiertaAsync(OpcionesDeCorrida opciones, NavegadorDePruebas navegador, string urlBase, string? versionDeLaUi)
    {
        var abierta = _appAbierta;
        var sirve = abierta is not null && !opciones.Aislado && abierta.Navegador == navegador && navegador.Vivo
            && _pestanias.Contains(abierta.Pestania)
            && abierta.UrlBase.Equals(urlBase, StringComparison.OrdinalIgnoreCase)
            && abierta.VersionDeLaUi == versionDeLaUi;
        if (sirve)
        {
            return Interlocked.Exchange(ref _appAbierta, null);
        }
        await SoltarAppAbiertaAsync();
        return null;
    }

    /// <summary>Cierra la pestaña de la app abierta, si hay una.</summary>
    private async Task SoltarAppAbiertaAsync()
    {
        if (Interlocked.Exchange(ref _appAbierta, null) is not { } abierta)
        {
            return;
        }
        try
        {
            if (abierta.Navegador.Vivo)
            {
                await CerrarPestaniaAsync(abierta.Navegador, abierta.Pestania);
            }
        }
        catch (Exception)
        {
            // El browser se cerró en el medio.
        }
        Notificar();
    }
}
