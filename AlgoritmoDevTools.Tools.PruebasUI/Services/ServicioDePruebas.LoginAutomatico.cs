using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

public sealed partial class ServicioDePruebas
{
    private static readonly JsonNode CampoUsuario = new JsonObject { ["css"] = "#InicioSesion-Usuario" };
    private static readonly JsonNode CampoClave = new JsonObject { ["css"] = "#InicioSesion-Clave" };
    private static readonly JsonNode CampoGrupo = new JsonObject { ["css"] = "#InicioSesion-GrupoEconomico" };
    private static readonly JsonNode BotonIngresar = new JsonObject { ["css"] = "#InicioSesion-Ingresar" };

    /// <summary>Si hay credenciales guardadas para la app, y si el último intento falló.</summary>
    private const string PreferenciaLoginAutomatico = "LoginAutomatico";

    /// <summary>
    /// El switch «Login automático» de la pantalla. Apagado, las tandas y la grabación sin sesión abren Edge para que entres a mano
    /// aunque haya credenciales guardadas; prendido, entran con ellas. Por defecto prendido.
    /// </summary>
    public bool LoginAutomaticoActivo
    {
        get => _repositorio.Preferencia(PreferenciaLoginAutomatico) != "0";
        set
        {
            _repositorio.GuardarPreferencia(PreferenciaLoginAutomatico, value ? "1" : "0");
            Notificar();
        }
    }

    private bool PuedeEntrarSolo(string urlBase) => LoginAutomaticoActivo && _sesion.PuedeEntrarSolo(urlBase);

    public (bool Hay, bool Fallaron) EstadoDeCredenciales()
    {
        var url = Configuracion().UrlBase;
        return (_sesion.HayCredenciales(url), _sesion.CredencialesFallaron(url));
    }

    /// <summary>
    /// Las guarda (el grupo económico en mayúsculas) y descarta la sesión guardada: la próxima tanda entra con ellas y
    /// no con la sesión de un login anterior, que puede ser de otro usuario.
    /// </summary>
    /// <remarks>Con la contraseña vacía conserva la guardada: la pantalla no la recibe nunca, sólo usuario y grupo.</remarks>
    public void GuardarCredenciales(Credenciales credenciales)
    {
        var url = Configuracion().UrlBase;
        var clave = string.IsNullOrEmpty(credenciales.Clave)
            ? _sesion.LeerCredenciales(url)?.Clave ?? throw new InvalidOperationException("Falta la contraseña.")
            : credenciales.Clave;
        _sesion.GuardarCredenciales(url, credenciales with { Clave = clave, GrupoEconomico = credenciales.GrupoEconomico.ToUpperInvariant() });
        _sesion.Borrar(url);
    }

    /// <summary>Usuario y grupo económico guardados, para mostrarlos. La contraseña no sale del servicio.</summary>
    public (string Usuario, string GrupoEconomico)? CredencialesGuardadas() =>
        _sesion.LeerCredenciales(Configuracion().UrlBase) is { } c ? (c.Usuario, c.GrupoEconomico.ToUpperInvariant()) : null;

    public void BorrarCredenciales() => _sesion.BorrarCredenciales(Configuracion().UrlBase);

    /// <summary>
    /// Descarta la sesión guardada y cierra el browser si nadie lo usa: la próxima tanda vuelve a entrar y la app arma el
    /// menú con los permisos de ahora (lo arma al iniciar sesión). Un tramo retenido conserva su pestaña.
    /// </summary>
    public async Task DescartarSesionAsync()
    {
        _sesion.Borrar(Configuracion().UrlBase);
        if (!Ocupado && _retenido is null)
        {
            await CerrarNavegadorAsync();
        }
    }

    /// <summary>
    /// Login automático en el browser sin ventana, con las credenciales guardadas (cifradas con DPAPI). Se hace en un
    /// contexto limpio, con los campos del formulario de la app (los de <c>_pruebas-ui</c>, LoginAutomatico.cs), y se
    /// intenta <b>una sola vez</b>: el login bloquea el usuario después de varios intentos fallidos. Si falla, deja
    /// <c>login-fallido.png</c> y no vuelve a intentar hasta que se guarden de nuevo las credenciales. Lo tipeado no queda
    /// en ningún registro: el canal CDP sólo anota los nombres de los métodos.
    /// </summary>
    /// <returns><c>null</c> si entró; si no, el motivo. Cualquier falla deja <c>login-fallido.png</c>.</returns>
    private async Task<string?> EntrarSoloAsync(ConfiguracionDePruebas configuracion, CancellationToken cancelacion)
    {
        var url = configuracion.UrlBase;
        if (!PuedeEntrarSolo(url) || _sesion.LeerCredenciales(url) is not { } credenciales)
        {
            return "no hay credenciales guardadas para " + url;
        }
        if (!await ChequeoDeInstalacion.AppRespondeAsync(url, cancelacion))
        {
            var sinFront = $"el front no responde en {url}. Levantalo desde «Front»";
            Aviso?.Invoke($"El login automático no se intentó: {sinFront}.", "estado-error");
            return sinFront;
        }

        var navegador = await NavegadorAsync(configuracion, cancelacion);
        var contexto = await navegador.CrearContextoAsync(cancelacion);
        var pestania = await navegador.AbrirPestaniaAsync(contexto, cancelacion);
        // El panel en vivo muestra el login mientras se completa; al terminar vuelve a la pestaña que mostraba.
        var anterior = _pestaniaDelPanel;
        await ConectarAlPanelAsync(pestania, true);
        var actuador = new Actuador(pestania, new OpcionesDeAccion(configuracion.TimeoutMs, configuracion.VerificarTimeoutMs));
        try
        {
            await pestania.CargarAsync(url, configuracion.ArranqueTimeoutMs, cancelacion);
            // Si el WASM se cae, el formulario no aparece (o no se va) nunca: las esperas cortan con la caída.
            string? caida = null;
            var app = configuracion.App;
            var hayFormulario = await actuador.EsperarAsync(async ct =>
                (await actuador.LeerAsync(CampoClave, ct)).Cantidad > 0 || (caida = await EsperasDeLaApp.CaidaAsync(actuador, app, "antes del login", ct)) is not null,
                configuracion.ArranqueTimeoutMs, cancelacion);
            caida ??= await EsperasDeLaApp.CaidaAsync(actuador, app, "antes del login", cancelacion);
            if (caida is not null || !hayFormulario)
            {
                return await FallaDelLoginAsync(pestania, caida is null
                    ? $"no apareció el formulario de login en {configuracion.ArranqueTimeoutMs / 1000} s"
                    : $"no llegó al formulario: {caida}{await PistaDeSeguridadAsync(configuracion)}", cancelacion);
            }

            await actuador.TipearAsync(CampoUsuario, credenciales.Usuario, cancelacion: cancelacion);
            await actuador.TipearAsync(CampoClave, credenciales.Clave, cancelacion: cancelacion);
            await actuador.TipearAsync(CampoGrupo, credenciales.GrupoEconomico.ToUpperInvariant(), cancelacion: cancelacion);
            await pestania.TeclaAsync("Tab", cancelacion);
            await actuador.ClicAsync(BotonIngresar, cancelacion: cancelacion);

            var entro = await actuador.EsperarAsync(async ct =>
                    (await actuador.LeerAsync(CampoClave, ct)).Cantidad == 0 || (caida = await EsperasDeLaApp.CaidaAsync(actuador, app, "al entrar", ct)) is not null,
                    60000, cancelacion)
                && caida is null
                && await actuador.EsperarAsync(async ct => (await navegador.CookiesAsync(contexto, ct)).EnumerateArray()
                    .Any(c => c.GetProperty("name").GetString() == SesionDePruebas.CookieDelBff), 30000, cancelacion);
            // También después de entrar: la caída de «Confirmar sesión y permisos» llega con la cookie ya puesta.
            caida ??= await EsperasDeLaApp.CaidaAsync(actuador, app, "al entrar", cancelacion);
            if (caida is not null)
            {
                // Se cayó la app, no fallaron las credenciales: no se marcan y la próxima tanda vuelve a intentar.
                return await FallaDelLoginAsync(pestania, $"se cayó la app (las credenciales no se marcan como fallidas): {caida}{await PistaDeSeguridadAsync(configuracion)}", cancelacion);
            }
            if (!entro)
            {
                _sesion.MarcarCredencialesFallidas(url);
                return await FallaDelLoginAsync(pestania, "no entró con las credenciales guardadas. No se vuelve a intentar hasta que las guardes de nuevo (el login bloquea el usuario después de varios intentos)", cancelacion);
            }

            // El de donde quedó la app al entrar, no el de urlBase: el front puede haber redirigido a https.
            var origen = (await pestania.EvaluarAsync("location.origin", cancelacion)).GetString() is { Length: > 0 } leido && leido != "null"
                ? leido
                : SesionDePruebas.Origen(url);
            var localStorage = await SesionDePruebas.LeerLocalStorageAsync(pestania, origen);
            var cookies = await navegador.CookiesAsync(contexto, cancelacion);
            var (vigente, vence, detalle) = await SesionDePruebas.VerificarAsync(pestania, url, cancelacion);
            if (!vigente)
            {
                return await FallaDelLoginAsync(pestania, $"entró, pero la sesión no quedó vigente: {detalle}", cancelacion);
            }
            _sesion.Guardar(url, cookies, localStorage, vence!.Value, origen);
            // Las pestañas de la tanda usan el contexto principal: la sesión nueva se pone ahí.
            await SesionDePruebas.RestaurarAsync(navegador, _sesion.Leer(url)!);
            Aviso?.Invoke($"Login automático: {detalle}.", "estado-exito");
            _loginHecho?.TrySetResult();
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Una página que no responde o el browser que se cerró: es un motivo más, no se marca ninguna credencial.
            return await FallaDelLoginAsync(pestania, ex.Message, cancelacion);
        }
        finally
        {
            try
            {
                _pestaniaDelPanel = anterior;
                await CerrarPestaniaAsync(navegador, pestania);
                Notificar();
                await navegador.CerrarContextoAsync(contexto);
            }
            catch (Exception)
            {
                // El browser se cerró mientras tanto.
            }
        }
    }

    /// <summary>
    /// Si la app se cayó y el catálogo de Seguridad no está al día (sin compilar o sin publicar), lo dice: es la causa
    /// más común y la caída de la app no la nombra.
    /// </summary>
    private static async Task<string> PistaDeSeguridadAsync(ConfiguracionDePruebas configuracion)
    {
        try
        {
            return await SeguridadLocal.CatalogoAsync(configuracion) is { Ok: false } catalogo ? $". Puede ser Seguridad: {catalogo.Detalle}" : "";
        }
        catch (Exception)
        {
            // Sin pista: el motivo de la caída alcanza.
            return "";
        }
    }

    /// <summary>Deja <c>login-fallido.png</c> (si la pestaña responde), avisa y devuelve el motivo.</summary>
    private async Task<string> FallaDelLoginAsync(Pestania pestania, string motivo, CancellationToken cancelacion)
    {
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(_repositorio.CarpetaDeDatos, "login-fallido.png"), await pestania.CapturarAsync(cancelacion), cancelacion);
            motivo += ". Ver login-fallido.png";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sin captura: el motivo alcanza.
        }
        Aviso?.Invoke($"El login automático falló: {motivo}.", "estado-error");
        return motivo;
    }
}
