using System.Text;
using System.Text.Json;
using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>
/// La herramienta en marcha: el browser de pruebas (vivo mientras DevTools está abierto, para pagar el arranque del WASM
/// una vez), la tanda en curso, el login, y los cuadros del panel en vivo. Hace una sola cosa a la vez.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed partial class ServicioDePruebas : IAsyncDisposable
{
    private const string PreferenciaCarpeta = "CarpetaDelRepo";

    private readonly RepositorioDePruebas _repositorio;
    private readonly SesionDePruebas _sesion;
    private readonly SemaphoreSlim _unaCosa = new(1, 1);
    private readonly SemaphoreSlim _arranques = new(1, 1);
    private readonly SemaphoreSlim _navegadorCandado = new(1, 1);
    private readonly List<Pestania> _pestanias = [];

    private NavegadorDePruebas? _navegador;

    // El puertoDeDepuracion de pruebas.json con que se lanzó _navegador.
    private bool _lanzadoConPuerto;
    private CancellationTokenSource? _cancelacion;
    private TaskCompletionSource? _loginHecho;

    /// <summary>Por qué no entró el login en esta tanda: los casos siguientes no lo vuelven a intentar.</summary>
    private string? _loginFallidoEnLaTanda;
    private bool _panelVisible;
    private int _anchoDelPanel = 900;
    private int _pestaniaDelPanel;

    private readonly IBackDeLaApp? _back;

    /// <param name="back">El back de la app (tye), para levantarlo antes de una tanda si no corre; null no lo mira.</param>
    public ServicioDePruebas(RepositorioDePruebas repositorio, IBackDeLaApp? back = null)
    {
        _repositorio = repositorio;
        _back = back;
        _sesion = new SesionDePruebas(repositorio);
        Front = new FrontDeLaApp(repositorio.CarpetaDeDatos);
        Front.Cambio += Notificar;
        Seguridad = new ActualizadorDeSeguridad(repositorio.CarpetaDeDatos);
        Seguridad.Cambio += Notificar;
    }

    /// <summary>«Update database» y «Dar permisos»: catálogo de autorización y permisos del usuario de las pruebas en la base local.</summary>
    public ActualizadorDeSeguridad Seguridad { get; }

    /// <summary>El front de la app, levantado desde la pantalla (§4.10 del plan).</summary>
    public FrontDeLaApp Front { get; }

    /// <summary>El back de la app, si DevTools lo registró (para <c>estado_del_entorno</c> del MCP).</summary>
    public IBackDeLaApp? Back => _back;

    /// <summary>El front que mira el preparador del entorno. Los tests lo reemplazan para no levantar uno de verdad.</summary>
    internal IPiezaDelEntorno? FrontParaPreparar { get; set; }

    public ComandoDelFront ComandoDelFront(bool compilar = true) => Services.ComandoDelFront.De(Configuracion(), compilar);

    public RepositorioDePruebas Repositorio => _repositorio;

    public Actividad Actividad { get; private set; } = Actividad.Libre;

    public string? DetalleDeActividad { get; private set; }

    public TandaEnCurso? Tanda { get; private set; }

    /// <summary>Algo cambió: actividad, tanda, caso o paso. La pantalla se redibuja.</summary>
    public event Action? Cambio;

    /// <summary>Un cuadro JPEG para el panel en vivo, de la pestaña elegida.</summary>
    public event Action<byte[]>? Cuadro;

    /// <summary>
    /// El último cuadro de la pestaña del panel. El browser manda cuadros sólo cuando la página cambia: un panel que se
    /// abre con la pantalla quieta (al separarlo o acoplarlo) lo muestra en lugar de quedarse esperando.
    /// </summary>
    public byte[]? UltimoCuadro { get; private set; }

    /// <summary>Un aviso para la barra o una pastilla: texto y clase (estado-exito, estado-error...).</summary>
    public event Action<string, string>? Aviso;

    /// <summary>
    /// Arrancó algo que se mira en el panel (una tanda o el login automático): el panel, que está oculto hasta que se
    /// corre, se muestra.
    /// </summary>
    public event Action? PanelPedido;

    /// <summary>El usuario detuvo la tanda: el panel se cierra (también la ventana separada) y pierde la imagen.</summary>
    public event Action? Detenido;

    public string CarpetaDelRepo
    {
        get => _repositorio.Preferencia(PreferenciaCarpeta) ?? Path.Combine(RutasDeTrabajo.CarpetaDeRepositorios, PreparadorDelRepoDePruebas.NombreDeLaCarpeta);
        set => _repositorio.GuardarPreferencia(PreferenciaCarpeta, value);
    }

    public string CarpetaDeResultados => Path.Combine(_repositorio.CarpetaDeDatos, "Resultados");

    public string Perfil => Path.Combine(_repositorio.CarpetaDeDatos, "perfil");

    public ConfiguracionDePruebas Configuracion() => ConfiguracionDePruebas.Cargar(CarpetaDelRepo);

    /// <summary>Crea lo que falte de la carpeta de pruebas y la skill /caso-prueba (nunca pisa nada).</summary>
    public PreparacionDelRepo PrepararCarpeta() => PreparadorDelRepoDePruebas.Preparar(CarpetaDelRepo, RutasDeTrabajo.CarpetaDeRepositorios);

    public CatalogoDeCaminos Catalogo() => CatalogoDeCaminos.Cargar(CarpetaDelRepo);

    /// <summary>El transporte de CDP del browser abierto ("pipe" o "puerto 127.0.0.1:N"), o null si no hay browser.</summary>
    public string? Transporte => _navegador is { Vivo: true } n ? n.Canal.Transporte : null;

    public string? VersionDelNavegador => _navegador is { Vivo: true } n ? n.Version : null;

    public IReadOnlyList<Pestania> Pestanias => _pestanias;

    public string? Ejecutable(ConfiguracionDePruebas configuracion) =>
        UbicadorDeNavegador.Buscar(configuracion.Navegador.Preferido) ?? UbicadorDeNavegador.Buscar(configuracion.Navegador.Alternativo);

    public bool Ocupado => Actividad is not Actividad.Libre;

    /// <summary>Si la pantalla de la herramienta está abierta: si no, el fin de una tanda se avisa con una pastilla.</summary>
    public bool PantallaAbierta { get; set; }

    // ── Browser ────────────────────────────────────────────────────────────────────────────────────────────────────

    private async Task<NavegadorDePruebas> NavegadorAsync(ConfiguracionDePruebas configuracion, CancellationToken cancelacion)
    {
        await _navegadorCandado.WaitAsync(cancelacion);
        try
        {
            if (_navegador is { Vivo: true })
            {
                // Si cambió puertoDeDepuracion desde que se lanzó, se relanza, siempre que nadie lo esté usando.
                // Se compara con lo pedido y no con el transporte, porque un pipe que no respondió cae en puerto y se relanzaría siempre.
                if (_lanzadoConPuerto == configuracion.Navegador.PuertoDeDepuracion || _pestanias.Count > 0 || _retenido is not null)
                {
                    return _navegador;
                }
                await CerrarNavegadorAsync();
            }
            var ejecutable = Ejecutable(configuracion)
                ?? throw new InvalidOperationException("No hay Edge ni Chrome instalado: el browser de pruebas es uno de los dos.");
            var opciones = new OpcionesDeNavegador(ejecutable, Perfil, true, configuracion.Navegador.Viewport[0], configuracion.Navegador.Viewport[1],
                PreferirPipe: !configuracion.Navegador.PuertoDeDepuracion);
            _navegador = await LanzadorDeNavegador.LanzarAsync(opciones, aviso => Aviso?.Invoke(aviso, "estado-advertencia"), cancelacion);
            _lanzadoConPuerto = configuracion.Navegador.PuertoDeDepuracion;
            _pestanias.Clear();
            if (_sesion.Leer(configuracion.UrlBase) is { } sesion)
            {
                await SesionDePruebas.RestaurarAsync(_navegador, sesion);
            }
            return _navegador;
        }
        finally
        {
            _navegadorCandado.Release();
        }
    }

    /// <summary>Una pestaña nueva, con la sesión restaurada (en su contexto si es aislada) y conectada al panel.</summary>
    private async Task<Pestania> NuevaPestaniaAsync(NavegadorDePruebas navegador, ConfiguracionDePruebas configuracion, string? contexto, CancellationToken cancelacion)
    {
        var sesion = _sesion.Leer(configuracion.UrlBase);
        if (contexto is not null && sesion is not null)
        {
            await SesionDePruebas.RestaurarAsync(navegador, sesion, contexto);
        }
        var pestania = await navegador.AbrirPestaniaAsync(contexto, cancelacion);
        if (sesion is not null)
        {
            await pestania.AgregarScriptAsync(SesionDePruebas.ScriptDeLocalStorage(configuracion.UrlBase, sesion));
        }
        await ConectarAlPanelAsync(pestania, false);
        return pestania;
    }

    /// <summary>Suma la pestaña a las del panel; con <paramref name="mostrarla"/>, el panel pasa a mostrarla.</summary>
    private async Task ConectarAlPanelAsync(Pestania pestania, bool mostrarla)
    {
        lock (_pestanias)
        {
            _pestanias.Add(pestania);
            if (mostrarla)
            {
                _pestaniaDelPanel = _pestanias.Count - 1;
                UltimoCuadro = null;
            }
        }
        pestania.Cuadro += cuadro =>
        {
            if (_pestanias.IndexOf(pestania) == _pestaniaDelPanel)
            {
                // Con el panel oculto no se guarda: un cuadro que llega tarde, después de detener, no tiene que
                // aparecer cuando el panel se vuelva a abrir.
                if (_panelVisible)
                {
                    UltimoCuadro = cuadro;
                }
                Cuadro?.Invoke(cuadro);
            }
        };
        await ActualizarScreencastAsync();
        Notificar();
    }

    private async Task CerrarPestaniaAsync(NavegadorDePruebas navegador, Pestania pestania)
    {
        lock (_pestanias)
        {
            _pestanias.Remove(pestania);
        }
        try
        {
            await navegador.CerrarPestaniaAsync(pestania);
        }
        catch (Exception)
        {
            // Ya estaba cerrada.
        }
        await ActualizarScreencastAsync();
    }

    /// <summary>El browser de pruebas para el diagnóstico (lo arranca si no está).</summary>
    public Task<NavegadorDePruebas> NavegadorParaDiagnosticoAsync(ConfiguracionDePruebas configuracion, CancellationToken cancelacion) =>
        NavegadorAsync(configuracion, cancelacion);

    /// <summary>
    /// Al terminar una tanda (OK, con fallas o detenida): borra las cookies y el localStorage de la app en el perfil y
    /// cierra el browser, así la próxima arranca uno nuevo que sólo trae la sesión guardada. Lo salvan, mientras la tanda
    /// no se haya detenido, la pestaña de un tramo corrido solo (retenida para seguir desde su marca) y la app que quedó
    /// abierta porque el último caso terminó bien.
    /// </summary>
    private async Task LimpiarYCerrarNavegadorAsync(ConfiguracionDePruebas configuracion, bool detenida)
    {
        if ((_retenido is not null || _appAbierta is not null) && !detenida)
        {
            return;
        }
        if (_navegador is { Vivo: true } navegador)
        {
            try
            {
                await navegador.BorrarCookiesAsync();
                await navegador.BorrarLocalStorageAsync(SesionDePruebas.OrigenDeLaApp(configuracion.UrlBase, _sesion.Leer(configuracion.UrlBase)));
            }
            catch (Exception)
            {
                // Se cierra igual: un perfil sin limpiar lo pisa la sesión que repone el browser nuevo.
            }
        }
        await CerrarNavegadorAsync();
    }

    public async Task CerrarNavegadorAsync()
    {
        _retenido = null;
        _appAbierta = null;
        if (_navegador is not null)
        {
            await _navegador.DisposeAsync();
            _navegador = null;
        }
        _pestanias.Clear();
        UltimoCuadro = null;
        Notificar();
    }

    // ── Panel en vivo ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// El panel se ve (incrustado o separado) o no. Oculto, se deja de pedir cuadros y la prueba sigue a la misma
    /// velocidad: el browser no tiene ventana, así que no hay nada que se frene.
    /// </summary>
    public Task MostrarPanelAsync(bool visible, int ancho)
    {
        _panelVisible = visible;
        _anchoDelPanel = Math.Max(320, ancho);
        return ActualizarScreencastAsync();
    }

    public Task ElegirPestaniaDelPanelAsync(int indice)
    {
        _pestaniaDelPanel = indice;
        UltimoCuadro = null;
        return ActualizarScreencastAsync();
    }

    public int PestaniaDelPanel => _pestaniaDelPanel;

    private async Task ActualizarScreencastAsync()
    {
        List<Pestania> pestanias;
        lock (_pestanias)
        {
            pestanias = [.. _pestanias];
        }
        if (_pestaniaDelPanel >= pestanias.Count)
        {
            _pestaniaDelPanel = 0;
        }
        for (var i = 0; i < pestanias.Count; i++)
        {
            try
            {
                if (_panelVisible && i == _pestaniaDelPanel)
                {
                    await pestanias[i].IniciarScreencastAsync(_anchoDelPanel);
                }
                else
                {
                    await pestanias[i].DetenerScreencastAsync();
                }
            }
            catch (Exception)
            {
                // La pestaña se cerró mientras tanto.
            }
        }
    }

    // ── Sesión ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Si hay sesión guardada y si el BFF la sigue aceptando. Abre una pestaña sólo si hay sesión guardada.</summary>
    public async Task<(bool Vigente, string Detalle)> EstadoDeSesionAsync(CancellationToken cancelacion = default)
    {
        var configuracion = Configuracion();
        if (_sesion.Leer(configuracion.UrlBase) is null)
        {
            return (false, "no hay sesión guardada: la próxima tanda entra sola");
        }
        var navegador = await NavegadorAsync(configuracion, cancelacion);
        var pestania = await navegador.AbrirPestaniaAsync(cancelacion: cancelacion);
        try
        {
            var (vigente, _, detalle) = await SesionDePruebas.VerificarAsync(pestania, configuracion.UrlBase, cancelacion);
            if (!vigente && detalle.Contains("venció"))
            {
                _sesion.Borrar(configuracion.UrlBase);
            }
            return (vigente, detalle);
        }
        finally
        {
            await navegador.CerrarPestaniaAsync(pestania);
        }
    }

    /// <summary>
    /// Login: cierra el browser sin ventana y abre Edge con ventana sobre el mismo perfil, en la app. El desarrollador
    /// entra ahí. DevTools sólo consulta las cookies cada 2 s (no habilita Network, Input ni Runtime: la contraseña no
    /// pasa por acá). Con la cookie del BFF, lee el localStorage, cierra la ventana, vuelve al browser sin ventana con la
    /// sesión restaurada, pregunta el vencimiento al BFF y la guarda cifrada.
    /// </summary>
    public async Task<bool> LoginAsync()
    {
        var esperandoEnTanda = Actividad == Actividad.EsperandoLogin;
        if (!esperandoEnTanda && !await _unaCosa.WaitAsync(0))
        {
            throw new InvalidOperationException($"Ya está {DescribirActividad()}.");
        }
        var anterior = Actividad;
        var configuracion = Configuracion();
        NavegadorDePruebas? conVentana = null;
        try
        {
            // Con credenciales entra el login automático y, si falla, no se abre la ventana: el motivo ya quedó en el
            // aviso. La ventana es para cuando no hay credenciales, están marcadas como fallidas o el switch está apagado.
            if (PuedeEntrarSolo(configuracion.UrlBase))
            {
                Cambiar(Actividad.Login, "Entrando a la app con las credenciales guardadas...");
                PedirPanel();
                return await EntrarSoloAsync(configuracion, CancellationToken.None) is null;
            }
            Cambiar(Actividad.Login, "Entrá a la app en la ventana de Edge que se abrió. Al entrar, se cierra sola.");
            await CerrarNavegadorAsync();
            var ejecutable = Ejecutable(configuracion) ?? throw new InvalidOperationException("No hay Edge ni Chrome instalado.");
            conVentana = await LanzadorDeNavegador.LanzarAsync(
                new OpcionesDeNavegador(ejecutable, Perfil, false, configuracion.Navegador.Viewport[0], configuracion.Navegador.Viewport[1], configuracion.UrlBase),
                aviso => Aviso?.Invoke(aviso, "estado-advertencia"));

            JsonElement? cookies = null;
            var limite = DateTime.UtcNow.AddMinutes(15);
            while (DateTime.UtcNow < limite && conVentana.Vivo)
            {
                var actuales = await conVentana.CookiesAsync();
                if (actuales.EnumerateArray().Any(c => c.GetProperty("name").GetString() == SesionDePruebas.CookieDelBff))
                {
                    // Un momento más: la app termina de guardar lo suyo después de recibir la cookie.
                    await Task.Delay(2000);
                    cookies = await conVentana.CookiesAsync();
                    break;
                }
                await Task.Delay(2000);
            }
            if (cookies is null)
            {
                Aviso?.Invoke("No se guardó la sesión: la ventana se cerró (o pasaron 15 minutos) antes de entrar.", "estado-advertencia");
                return false;
            }

            // La pestaña de la app: la de urlBase o, si el front redirigió (http → https), la del mismo host. El localStorage
            // se lee del origen donde quedó, que es el que la app usa.
            var paginas = await conVentana.PestaniasAsync();
            var localStorage = new List<string[]>();
            var origen = SesionDePruebas.Origen(configuracion.UrlBase);
            var host = new Uri(configuracion.UrlBase).Host;
            var deLaApp = paginas.FirstOrDefault(p => p.Url.StartsWith(configuracion.UrlBase, StringComparison.OrdinalIgnoreCase));
            if (deLaApp.Id is null)
            {
                deLaApp = paginas.FirstOrDefault(p => Uri.TryCreate(p.Url, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http") && string.Equals(u.Host, host, StringComparison.OrdinalIgnoreCase));
            }
            if (deLaApp.Id is not null)
            {
                origen = SesionDePruebas.Origen(deLaApp.Url);
                localStorage = await SesionDePruebas.LeerLocalStorageAsync(await conVentana.EngancharAsync(deLaApp.Id), origen);
            }
            await File.WriteAllLinesAsync(Path.Combine(_repositorio.CarpetaDeDatos, "login-cdp.txt"), conVentana.Canal.MetodosEnviados);
            await conVentana.DisposeAsync();
            conVentana = null;

            // El vencimiento lo dice el BFF: se pregunta desde el browser sin ventana, ya con la sesión puesta.
            _sesion.Guardar(configuracion.UrlBase, cookies.Value, localStorage, DateTime.UtcNow.AddHours(12), origen);
            var navegador = await NavegadorAsync(configuracion, CancellationToken.None);
            var pestania = await navegador.AbrirPestaniaAsync();
            var (vigente, vence, detalle) = await SesionDePruebas.VerificarAsync(pestania, configuracion.UrlBase);
            await navegador.CerrarPestaniaAsync(pestania);
            if (!vigente)
            {
                _sesion.Borrar(configuracion.UrlBase);
                Aviso?.Invoke($"La sesión no quedó vigente en el browser de pruebas: {detalle}.", "estado-error");
                return false;
            }
            _sesion.Guardar(configuracion.UrlBase, cookies.Value, localStorage, vence!.Value, origen);
            Aviso?.Invoke($"Sesión guardada: {detalle}.", "estado-exito");
            _loginHecho?.TrySetResult();
            return true;
        }
        finally
        {
            if (conVentana is not null)
            {
                await conVentana.DisposeAsync();
            }
            if (esperandoEnTanda)
            {
                Cambiar(anterior, "Esperando que entres para seguir la tanda.");
            }
            else
            {
                Cambiar(Actividad.Libre, null);
                _unaCosa.Release();
            }
        }
    }

    // ── Plan y corrida ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Qué casos correrían, en qué ola y por qué, sin abrir el browser.</summary>
    public Plan Planear(IReadOnlyList<string> pedidos, OpcionesDeCorrida opciones)
    {
        var configuracion = Configuracion();
        var catalogo = Catalogo();
        var archivos = BuscadorDeCasos.Buscar(configuracion.Casos, pedidos);
        if (opciones.SoloRepetibles)
        {
            archivos = archivos.Where(a => CorreConSoloRepetibles(a, catalogo)).ToList();
        }
        if (opciones.Excluidos is { Count: > 0 } excluidos)
        {
            archivos = archivos.Where(a => !excluidos.Contains(a)).ToList();
        }
        return Plan.Armar(archivos, catalogo, opciones.Tramo, opciones.SoloRepetibles, configuracion.CarpetaDePlanes);
    }

    /// <summary>Con marcas <c>graba</c> en su camino o con <c>"sql"</c> corre siempre (frena antes de grabar); si no, sólo si es <c>repetible</c>.</summary>
    private static bool CorreConSoloRepetibles(string archivo, CatalogoDeCaminos catalogo)
    {
        try
        {
            var caso = Caso.Leer(archivo);
            return ZonaQueGraba.CorreConSoloRepetibles(catalogo.Caminos.GetValueOrDefault(caso.Camino), catalogo, caso.Repetible, caso.Sql);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Corta la tanda, devuelve el control si estaba tomado y avisa para que el panel se cierre sin imagen: lo que
    /// quedaba en pantalla era de una corrida que ya no sigue.
    /// </summary>
    public void Detener()
    {
        _cancelacion?.Cancel();
        _ = SoltarTramoRetenidoAsync();
        _ = SoltarAppAbiertaAsync();
        Interlocked.Exchange(ref _soltarControl, null)?.TrySetResult();
        UltimoCuadro = null;
        try
        {
            Detenido?.Invoke();
        }
        catch (Exception)
        {
            // La ventana que escucha se está cerrando.
        }
        Notificar();
    }

    private void PedirPanel()
    {
        UltimoCuadro = null;
        try
        {
            PanelPedido?.Invoke();
        }
        catch (Exception)
        {
            // La ventana que escucha se está cerrando.
        }
    }

    // ── Control manual ──────────────────────────────────────────────────────────────────────────────────────────────

    private TaskCompletionSource? _soltarControl;

    /// <summary>Si el usuario tomó el control desde el panel: la tanda queda en pausa antes del paso siguiente.</summary>
    public bool ConControl => _soltarControl is not null;

    public void TomarControl()
    {
        _soltarControl ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Notificar();
    }

    public void SoltarControl()
    {
        Interlocked.Exchange(ref _soltarControl, null)?.TrySetResult();
        Notificar();
    }

    /// <summary>Lo que espera el intérprete antes de cada paso.</summary>
    private Task EsperarSiHayControlAsync(CancellationToken cancelacion) =>
        _soltarControl is { } soltar ? soltar.Task.WaitAsync(cancelacion) : Task.CompletedTask;

    /// <summary>La pestaña que muestra el panel, que es la que recibe el mouse y el teclado del control manual.</summary>
    private Pestania? PestaniaControlada()
    {
        lock (_pestanias)
        {
            return _pestaniaDelPanel < _pestanias.Count ? _pestanias[_pestaniaDelPanel] : null;
        }
    }

    /// <summary>
    /// Un evento de mouse sobre el panel. <paramref name="fx"/> y <paramref name="fy"/> son la posición en la imagen, de 0
    /// a 1: se pasan a coordenadas de la página con el tamaño de la ventana de pruebas (<c>navegador.viewport</c>).
    /// </summary>
    public async Task RatonManualAsync(string tipo, double fx, double fy, string boton, int botones, int clics, int modificadores, double deltaX, double deltaY)
    {
        if (!ConControl || PestaniaControlada() is not { } pestania)
        {
            return;
        }
        var viewport = Configuracion().Navegador.Viewport;
        try
        {
            await pestania.RatonAsync(tipo, Math.Clamp(fx, 0, 1) * viewport[0], Math.Clamp(fy, 0, 1) * viewport[1], boton, botones, clics, modificadores, deltaX, deltaY);
        }
        catch (Exception)
        {
            // La pestaña se cerró en el medio: el evento se pierde.
        }
    }

    public async Task TeclaManualAsync(bool baja, string tecla, string codigo, int codigoWindows, string? texto, int modificadores)
    {
        if (!ConControl || PestaniaControlada() is not { } pestania)
        {
            return;
        }
        try
        {
            await pestania.TeclaManualAsync(baja, tecla, codigo, codigoWindows, texto, modificadores);
        }
        catch (Exception)
        {
            // La pestaña se cerró en el medio: la tecla se pierde.
        }
    }

    /// <summary>
    /// Corre una tanda. Los casos que chocan corren en el orden de la tanda; los que no, en paralelo si se pidió. Antes de
    /// abrir el browser levanta el back y el front si no corren (<see cref="PreparadorDelEntorno"/>).
    /// </summary>
    /// <param name="alArmar">Recibe el id de la corrida en cuanto la tanda queda armada, antes de preparar el entorno: el
    /// MCP lo devuelve enseguida sin esperar la tanda.</param>
    /// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
    public async Task CorrerAsync(IReadOnlyList<string> pedidos, OpcionesDeCorrida opciones, Action<string>? alArmar = null)
    {
        if (!await _unaCosa.WaitAsync(0))
        {
            throw new InvalidOperationException($"Ya está {DescribirActividad()}.");
        }
        _cancelacion = new CancellationTokenSource();
        var cancelacion = _cancelacion.Token;
        var configuracion = Configuracion();
        var catalogo = Catalogo();
        var plan = Planear(pedidos, opciones);
        var corrida = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        _loginFallidoEnLaTanda = null;
        Tanda = new TandaEnCurso
        {
            Corrida = corrida,
            Tramo = opciones.Tramo,
            Pedido = $"{string.Join(" ", pedidos)}{(opciones.Lento ? " · lento" : "")}{(opciones.Aislado ? " · aislado" : "")}{(opciones.SoloRepetibles ? " · repetibles" : "")}{(opciones.Excluidos is { Count: > 0 } sin ? $" · sin {string.Join(", ", sin.Select(Path.GetFileNameWithoutExtension).Order(StringComparer.OrdinalIgnoreCase))}" : "")}{(opciones.Paralelo > 1 ? $" · paralelo {opciones.Paralelo}" : "")}{(opciones.Tramo is { } t ? $"{(t.Desde is null ? "" : $" · desde {t.Desde}")} · hasta {t.Hasta ?? "el final"}" : "")}",
            Casos = plan.Pasos.Select(p => new CasoEnCurso
            {
                Nombre = Path.GetFileNameWithoutExtension(p.Archivo),
                Archivo = p.Archivo,
                Carpeta = Path.GetDirectoryName(Path.GetRelativePath(configuracion.Casos, p.Archivo)) ?? "",
                Ola = p.Ola,
                Graba = p.Graba,
            }).ToList(),
        };
        foreach (var repetido in BuscadorDeCasos.Repetidos(configuracion.Casos))
        {
            Tanda.Avisos.Add($"Hay casos con el mismo nombre: {repetido}. El historial los mezcla: renombrar uno.");
        }

        try
        {
            Cambiar(Actividad.PreparandoElEntorno, "Revisando si el back y el front corren...");
            // Recién ahora: con la actividad ya puesta, un segundo pedido del MCP ve la herramienta ocupada.
            alArmar?.Invoke(corrida);
            var preparador = new PreparadorDelEntorno(_back, FrontParaPreparar ?? new FrontParaLaTanda(Front, Configuracion));
            if (await preparador.PrepararAsync(detalle => Cambiar(Actividad.PreparandoElEntorno, detalle), cancelacion) is { } sinEntorno)
            {
                NoCorre(sinEntorno);
                return;
            }
            Cambiar(Actividad.Arrancando, "Preparando el browser de pruebas");
            PedirPanel();
            var repos = await Task.Run(() => Versiones.DeLosRepos(configuracion), cancelacion);
            Tanda.Codigo = string.Join(" · ", repos.Select(r => $"{r.Key} {r.Value}"));
            if (await Task.Run(() => Versiones.AvisoDeLaUI(configuracion), cancelacion) is { } avisoUi)
            {
                Tanda.Avisos.Add($"Atención: {avisoUi}.");
            }
            var navegador = await NavegadorAsync(configuracion, cancelacion);
            var seguir = await TomarParaSeguirAsync(opciones, plan, navegador);
            // La app que dejó abierta la tanda anterior: el primer caso no la vuelve a arrancar. Se decide antes de limpiar
            // el localStorage, que con la app abierta no se toca (la app lo escucha y cambiaría de sesión).
            var abierta = seguir is null ? await TomarAppAbiertaAsync(opciones, navegador, configuracion.UrlBase, repos.GetValueOrDefault("ui")) : null;
            if (seguir is null && abierta is null)
            {
                // Lo que la app dejó en el localStorage del perfil en corridas anteriores (su contexto de trabajo, por
                // ejemplo) no se arrastra: la tanda arranca con el que se guardó al entrar, que el script repone.
                try
                {
                    await navegador.BorrarLocalStorageAsync(SesionDePruebas.OrigenDeLaApp(configuracion.UrlBase, _sesion.Leer(configuracion.UrlBase)), cancelacion);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Tanda.Avisos.Add($"No se pudo limpiar el localStorage de la app antes de la tanda: {ex.Message}");
                }
            }
            _repositorio.EmpezarCorrida(new CorridaGuardada(corrida, DateTime.Now, null, Tanda.Pedido, repos.GetValueOrDefault("ui"), repos.GetValueOrDefault("back"), repos.GetValueOrDefault("pruebas"), navegador.Version));

            // Sin front no hay login ni caso que pueda andar: se dice eso, en lugar de esperar el formulario hasta el timeout.
            if (!await ChequeoDeInstalacion.AppRespondeAsync(configuracion.UrlBase, cancelacion))
            {
                NoCorre($"el front no responde en {configuracion.UrlBase}. Levantalo desde «Front» y volvé a correr");
                return;
            }
            var (vigente, detalle) = await EstadoDeSesionAsync(cancelacion);
            if (!vigente && abierta is not null)
            {
                // Con la sesión vencida, la app abierta quedó con la anterior: se cierra y el primer caso la arranca de nuevo.
                await CerrarPestaniaAsync(abierta.Navegador, abierta.Pestania);
                abierta = null;
            }
            if (!vigente && await EsperarLoginAsync(detalle, cancelacion) is { } sinLogin)
            {
                NoCorre(sinLogin);
                return;
            }

            Cambiar(Actividad.Corriendo, null);
            var trabajadores = Math.Max(1, Math.Min(opciones.Paralelo, plan.Pasos.Count));
            var terminados = new HashSet<int>();
            var tomados = new HashSet<int>();
            var senial = new SemaphoreSlim(0);
            var candado = new object();

            async Task TrabajadorAsync(int numero)
            {
                // El primer trabajador sigue en la pestaña que dejó el tramo anterior, si se pidió y todavía sirve, o en la
                // app que dejó abierta la tanda anterior.
                var siguiendo = numero == 0 ? seguir : null;
                var reusada = numero == 0 ? abierta : null;
                Pestania? pestania = siguiendo?.Pestania ?? reusada?.Pestania;
                NavegadorDePruebas? deLaPestania = siguiendo?.Navegador ?? reusada?.Navegador;
                var arrancada = siguiendo is not null || reusada is not null;
                while (true)
                {
                    Plan.Paso? siguiente = null;
                    lock (candado)
                    {
                        if (tomados.Count == plan.Pasos.Count)
                        {
                            break;
                        }
                        siguiente = plan.Pasos.FirstOrDefault(p => !tomados.Contains(p.Indice) && p.Espera.All(terminados.Contains));
                        if (siguiente is not null)
                        {
                            tomados.Add(siguiente.Indice);
                        }
                    }
                    if (siguiente is null)
                    {
                        await senial.WaitAsync(500, CancellationToken.None);
                        continue;
                    }

                    try
                    {
                        if (!cancelacion.IsCancellationRequested)
                        {
                            (pestania, deLaPestania, arrancada) = await CorrerCasoAsync(siguiente, numero, pestania, deLaPestania, arrancada, opciones, configuracion, catalogo, corrida, siguiendo, cancelacion);
                            siguiendo = null;
                        }
                        else
                        {
                            Marcar(siguiente, "CORTADO", "se detuvo la tanda");
                        }
                    }
                    finally
                    {
                        lock (candado)
                        {
                            terminados.Add(siguiente.Indice);
                        }
                        senial.Release(trabajadores);
                    }
                }
                if (pestania is not null && deLaPestania is { Vivo: true }
                    && !DejarAppAbierta(pestania, deLaPestania, arrancada, opciones, configuracion.UrlBase, repos.GetValueOrDefault("ui"), cancelacion))
                {
                    await CerrarPestaniaAsync(deLaPestania, pestania);
                }
            }

            await Task.WhenAll(Enumerable.Range(0, trabajadores).Select(TrabajadorAsync));
        }
        catch (OperationCanceledException)
        {
            foreach (var caso in Tanda.Casos.Where(c => c.Estado is "esperando" or "corriendo"))
            {
                caso.Estado = "CORTADO";
            }
        }
        catch (Exception ex)
        {
            Tanda.Avisos.Add($"La tanda no pudo correr: {ex.Message}");
            Aviso?.Invoke($"La tanda no pudo correr: {ex.Message}", "estado-error");
        }
        finally
        {
            Tanda.Fin = DateTime.Now;
            try
            {
                _repositorio.TerminarCorrida(corrida);
            }
            catch (Exception)
            {
                // La corrida puede no haber llegado a anotarse.
            }
            try
            {
                await LimpiarYCerrarNavegadorAsync(configuracion, cancelacion.IsCancellationRequested);
            }
            catch (Exception)
            {
                // El browser ya estaba cerrado.
            }
            var resumen = $"{Tanda.Ok} OK · {Tanda.Fallas} fallaron{(Tanda.Defectos > 0 ? $" · {Tanda.Defectos} por defectos conocidos" : "")} · {Tanda.Casos.Count - Tanda.Ok - Tanda.Fallas - Tanda.Defectos} sin correr";
            Aviso?.Invoke($"Terminó la tanda {Tanda.Pedido}: {resumen}.", Tanda.Fallas > 0 ? "estado-error" : Tanda.Defectos > 0 ? "estado-advertencia" : "estado-exito");
            _cancelacion = null;
            Cambiar(Actividad.Libre, null);
            _unaCosa.Release();
        }
    }

    /// <summary>La tanda (o un caso) sin la app: los casos que esperaban quedan sin correr y el motivo, en los avisos.</summary>
    private void NoCorre(string motivo)
    {
        Tanda!.Avisos.Add($"La tanda no corrió: {motivo}.");
        foreach (var caso in Tanda.Casos.Where(c => c.Estado is "esperando"))
        {
            caso.Estado = "CORTADO";
        }
        Notificar();
    }

    /// <summary>
    /// Entra a la app: con credenciales, con el login automático; sin ellas, en la ventana de Edge. Devuelve <c>null</c>
    /// si entró o el motivo si no; no lanza (salvo que se detenga la tanda), así la tanda termina sola con su motivo y un
    /// depurador no se frena acá. Si ya falló en esta tanda, devuelve ese motivo sin volver a intentar.
    /// </summary>
    private async Task<string?> EsperarLoginAsync(string motivo, CancellationToken cancelacion)
    {
        if (_loginFallidoEnLaTanda is { } yaFallo)
        {
            return yaFallo;
        }
        _loginHecho = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var configuracion = Configuracion();
        if (PuedeEntrarSolo(configuracion.UrlBase))
        {
            // Con credenciales no se abre la ventana de Edge aunque el login automático falle: la tanda termina con su motivo.
            Cambiar(Actividad.Arrancando, "Entrando a la app con las credenciales guardadas...");
            if (await EntrarSoloAsync(configuracion, cancelacion) is { } fallo)
            {
                return _loginFallidoEnLaTanda = $"el login automático no entró: {fallo}";
            }
            Cambiar(Actividad.Corriendo, null);
            return null;
        }
        // No hay botón Login: la tanda abre la ventana de Edge sola. Si se cierra sin entrar, la tanda termina en lugar de esperar para siempre.
        var hecho = _loginHecho;
        Cambiar(Actividad.EsperandoLogin, $"La tanda espera: {motivo}. Entrá en la ventana de Edge que se abrió; al entrar sigue sola.");
        Aviso?.Invoke("La tanda espera que entres en la ventana de Edge que se abrió.", "estado-advertencia");
        _ = Task.Run(async () =>
        {
            try
            {
                if (!await LoginAsync())
                {
                    hecho.TrySetException(new InvalidOperationException("no se entró a la app: la ventana de login se cerró o pasaron 15 minutos"));
                }
            }
            catch (Exception ex)
            {
                hecho.TrySetException(ex);
            }
        }, CancellationToken.None);
        using var registro = cancelacion.Register(() => hecho.TrySetCanceled());
        try
        {
            await hecho.Task;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return _loginFallidoEnLaTanda = ex.Message;
        }
        Cambiar(Actividad.Corriendo, null);
        return null;
    }

    private void Marcar(Plan.Paso paso, string estado, string? motivo)
    {
        var caso = Tanda!.Casos[paso.Indice];
        caso.Estado = estado;
        caso.Motivo = motivo;
        Notificar();
    }

    private async Task<(Pestania?, NavegadorDePruebas?, bool)> CorrerCasoAsync(
        Plan.Paso paso, int numero, Pestania? pestania, NavegadorDePruebas? deLaPestania, bool arrancada,
        OpcionesDeCorrida opciones, ConfiguracionDePruebas configuracion, CatalogoDeCaminos catalogo, string corrida, TramoRetenido? siguiendo,
        CancellationToken cancelacion)
    {
        var enCurso = Tanda!.Casos[paso.Indice];
        enCurso.Estado = "corriendo";
        enCurso.Pestania = numero;
        Notificar();
        var inicio = DateTime.Now;

        if (paso.Problema is not null || paso.Caso is null)
        {
            Terminar(paso, enCurso, null, "FALLO", "Validar el caso", $"No se puede correr: {paso.Problema}", [], corrida, catalogo, inicio);
            return (pestania, deLaPestania, arrancada);
        }

        var caso = paso.Caso;
        var camino = catalogo.Caminos[caso.Camino];
        var carpeta = Path.Combine(CarpetaDeResultados, corrida, caso.Nombre);
        Directory.CreateDirectory(carpeta);
        string? contexto = null;
        EjecucionDeCaso? ejecucion = null;

        for (var intento = 0; intento < 2; intento++)
        {
            var navegador = await NavegadorAsync(configuracion, cancelacion);
            // Sólo en el primer intento: si la sesión venció, el caso vuelve a correr desde el principio.
            var desde = intento == 0 && siguiendo is not null && pestania == siguiendo.Pestania && deLaPestania == navegador && navegador.Vivo
                ? siguiendo.Hasta : null;
            if (opciones.Aislado || pestania is null || deLaPestania != navegador || !navegador.Vivo)
            {
                if (pestania is not null && deLaPestania is { Vivo: true })
                {
                    await CerrarPestaniaAsync(deLaPestania, pestania);
                }
                contexto = opciones.Aislado ? await navegador.CrearContextoAsync(cancelacion) : null;
                pestania = await NuevaPestaniaAsync(navegador, configuracion, contexto, cancelacion);
                deLaPestania = navegador;
                arrancada = false;
            }

            var registro = new RegistroDePasos(carpeta);
            var actuador = new Actuador(pestania, new OpcionesDeAccion(configuracion.TimeoutMs, configuracion.VerificarTimeoutMs, configuracion.LentitudMs, opciones.Lento), registro);
            // El aviso de la sesión por vencer tapa los clics de abajo a la derecha (los botones de los diálogos).
            actuador.CerrarAvisos = ct => EsperasDeLaApp.ContinuarLaSesionAsync(actuador, ct);
            ejecucion = new EjecucionDeCaso
            {
                Caso = caso,
                Camino = camino,
                Catalogo = catalogo,
                Actuador = actuador,
                App = configuracion.App,
                BaseLocal = new BaseLocal(configuracion.BaseLocal),
                Corrida = corrida,
                Carpeta = carpeta,
                AntesDeCadaPaso = EsperarSiHayControlAsync,
                FrenarAntesDeGrabar = opciones.SoloRepetibles,
                // Por caso y no por tanda: un defecto registrado a mitad de la tanda ya vale para los que siguen.
                Defectos = Alertas.Registro(configuracion),
                Desde = desde,
                CorridaDelAmbito = desde is null ? null : siguiendo!.Corrida,
                CarpetasDelIncidente = IncidenteDelCaso.Carpetas(caso, configuracion.CarpetaDePlanes),
            };
            var actual = ejecucion;
            ejecucion.PasoCambiado += nombre =>
            {
                enCurso.Paso = nombre;
                // Copia, no la lista: el intérprete la sigue llenando mientras la pantalla la lee.
                enCurso.TramosPasados = [.. actual.TramosPasados];
                Notificar();
            };
            void AlDescargar(string archivo) => actual.Descargas.Enqueue((archivo, DateTime.Now));
            pestania.Descargado += AlDescargar;
            await navegador.DescargarEnAsync(carpeta, contexto);

            try
            {
                if (desde is not null)
                {
                    ejecucion.Paso($"Seguir desde {desde}");
                }
                else if (!await Interprete.SqlAlEmpezarAsync(ejecucion, cancelacion))
                {
                    // «Sólo repetibles» con un SQL que graba en el primer tramo: termina bien sin correrlo ni abrir la app.
                    Terminar(paso, enCurso, ejecucion, "OK", null, $"Frenó antes de grabar: {ejecucion.FrenoAntesDeGrabar}", pestania.Consola.Select(l => l.Texto), corrida, catalogo, inicio);
                    break;
                }
                else if (!arrancada)
                {
                    await AbrirLaAppAsync(ejecucion, registro, cancelacion);
                    arrancada = true;
                }
                else
                {
                    await PrepararSiguienteCasoAsync(pestania, configuracion, cancelacion);
                }
                await Interprete.CorrerAsync(ejecucion, cancelacion);
                var frenoAntesDeGrabar = ejecucion.FrenoAntesDeGrabar is { } queGraba ? $"Frenó antes de grabar: {queGraba}" : null;
                Terminar(paso, enCurso, ejecucion, "OK", null, frenoAntesDeGrabar, pestania.Consola.Select(l => l.Texto), corrida, catalogo, inicio);
                if (Retener(paso, opciones, ejecucion, pestania, navegador, catalogo))
                {
                    // La pestaña queda en la marca para el tramo siguiente: el trabajador no la cierra ni la reusa.
                    return (null, null, false);
                }
                break;
            }
            catch (SesionVencida) when (intento == 0)
            {
                // La tanda se frena, se ofrece Login y el caso se vuelve a correr desde el principio.
                arrancada = false;
                pestania.Descargado -= AlDescargar;
                if (await EsperarLoginAsync("la sesión venció", cancelacion) is { } sinLogin)
                {
                    Terminar(paso, enCurso, ejecucion, "FALLO", ejecucion.PasoActual, $"la sesión venció y {sinLogin}", pestania.Consola.Select(l => l.Texto), corrida, catalogo, inicio);
                    break;
                }
                pestania = null;
            }
            catch (OperationCanceledException)
            {
                Terminar(paso, enCurso, ejecucion, "CORTADO", ejecucion.PasoActual, "se detuvo la tanda", pestania.Consola.Select(l => l.Texto), corrida, catalogo, inicio);
                break;
            }
            catch (Exception ex)
            {
                Terminar(paso, enCurso, ejecucion, "FALLO", ejecucion.PasoActual, ex.Message, pestania.Consola.Select(l => l.Texto), corrida, catalogo, inicio);
                // Después de una falla la pantalla puede quedar en cualquier estado: el próximo caso arranca la app de nuevo.
                arrancada = false;
                break;
            }
            finally
            {
                if (pestania is not null)
                {
                    pestania.Descargado -= AlDescargar;
                }
            }
        }

        if (opciones.Aislado && contexto is not null && deLaPestania is { Vivo: true })
        {
            if (pestania is not null)
            {
                await CerrarPestaniaAsync(deLaPestania, pestania);
            }
            await deLaPestania.CerrarContextoAsync(contexto);
            pestania = null;
        }
        return (pestania, deLaPestania, arrancada);
    }

    /// <summary>Abre la app y espera el arranque del WASM; los arranques van de a uno porque juntos se pisan la CPU.</summary>
    private async Task AbrirLaAppAsync(EjecucionDeCaso ejecucion, RegistroDePasos registro, CancellationToken cancelacion)
    {
        await _arranques.WaitAsync(cancelacion);
        Exception? falla = null;
        try
        {
            ejecucion.Paso("Abrir la app");
            await registro.EmpezarAsync(ejecucion.Actuador.Pestania, "Abrir la app", "arranque", null, cancelacion);
            var mapeos = await EsperasDeLaApp.ArranqueAsync(ejecucion.Actuador, ejecucion.App, cancelacion);
            if (mapeos.Count > 0)
            {
                var aviso = $"Atención: AutoMapper informó mapeos duplicados al arrancar: {string.Join("; ", mapeos)}. Ver el caso arranque-sin-mapeos-duplicados.";
                if (!Tanda!.Avisos.Contains(aviso))
                {
                    Tanda.Avisos.Add(aviso);
                }
            }
        }
        catch (Exception ex)
        {
            falla = ex;
            throw;
        }
        finally
        {
            await registro.TerminarAsync(ejecucion.Actuador.Pestania, falla, CancellationToken.None);
            _arranques.Release();
        }
    }

    /// <summary>
    /// Deja la app lista para el próximo caso: cierra los diálogos que quedaron y pasa por la página principal. Pasar por
    /// la principal importa: navegar a la ruta en la que ya está no recrea el componente y el caso arrancaría con los
    /// filtros del anterior.
    /// </summary>
    private static async Task PrepararSiguienteCasoAsync(Pestania pestania, ConfiguracionDePruebas configuracion, CancellationToken cancelacion)
    {
        await pestania.EvaluarAsync("""
            (async () => {
              for (let i = 0; i < 5; i++) {
                const cerrar = Array.from(document.querySelectorAll('.e-dialog .e-dlg-closeicon-btn')).filter(b => window.__pruebas.visible(b));
                if (cerrar.length === 0) break;
                cerrar[cerrar.length - 1].click();
                await new Promise(r => setTimeout(r, 500));
              }
            })()
            """, cancelacion);
        await pestania.EvaluarAsync($"Blazor.navigateTo({JsonSerializer.Serialize(new Uri(configuracion.UrlBase).AbsolutePath)})", cancelacion);
        await Task.Delay(2000, cancelacion);
    }

    private void Terminar(Plan.Paso paso, CasoEnCurso enCurso, EjecucionDeCaso? ejecucion, string resultado, string? pasoDeLaFalla, string? motivo,
        IEnumerable<string> consola, string corrida, CatalogoDeCaminos catalogo, DateTime inicio)
    {
        var caso = paso.Caso;
        var configuracion = Configuracion();
        var lineasDeConsola = consola.ToList();
        var alertas = resultado == "FALLO" ? Alertas.Detectar(configuracion, motivo, lineasDeConsola) : [];
        // La falla de un defecto registrado que sigue abierto (o la del caso de regresión de uno) ya se conoce: cuenta
        // como DEFECTO, no como FALLO. Cuando el defecto pase a "corregido", la misma falla vuelve a ser FALLO.
        if (resultado == "FALLO" && (alertas.Any(a => a.Abierta) || DefectoConocidoAbierto(configuracion, caso)))
        {
            resultado = "DEFECTO";
        }
        IReadOnlyList<string> rodeos = ejecucion?.Rodeos ?? [];
        if (resultado == "OK" && rodeos.Count > 0)
        {
            motivo = string.Join(" · ", new[] { motivo, $"Siguió por el rodeo de {string.Join(", ", rodeos)}" }.OfType<string>());
        }
        enCurso.Estado = resultado;
        enCurso.Paso = pasoDeLaFalla ?? enCurso.Paso;
        enCurso.Motivo = motivo;
        enCurso.Segundos = Math.Round((DateTime.Now - inicio).TotalSeconds, 1);
        enCurso.Alertas.AddRange(alertas.Select(a => a.Registrado is null
            ? $"DEFECTO NUEVO que no es del item: {a.Tipo}: {a.Detalle}. Registrarlo («Registrar defecto», en esta fila), avisarle a Facundo Piriz y dejarlo escrito en el TP."
            : $"Defecto que no es del item, registrado como {a.Registrado} ({a.Estado}): {a.Archivo}"));
        if (resultado != "OK")
        {
            enCurso.Alertas.AddRange(rodeos.Select(r => $"Usó el rodeo de {r} antes de {(resultado == "CORTADO" ? "cortarse" : "fallar")}."));
        }
        // Si pasó por el rodeo de su propio defecto, el defecto sigue: no es que ya no se reproduzca.
        if (resultado == "OK" && caso?.DefectoConocido is { } conocido
            && !rodeos.Any(r => r.StartsWith($"{conocido} ", StringComparison.OrdinalIgnoreCase)))
        {
            enCurso.Alertas.Add($"{conocido} YA NO SE REPRODUCE: el caso pasó. Pasarlo a \"corregido\" y sacar \"defectoConocido\" del caso.");
        }

        if (resultado != "OK" && ejecucion is not null)
        {
            try
            {
                File.WriteAllText(Path.Combine(ejecucion.Carpeta, "errores.txt"),
                    $"Paso: {pasoDeLaFalla}{Environment.NewLine}Motivo: {motivo}{Environment.NewLine}{Environment.NewLine}Consola:{Environment.NewLine}{string.Join(Environment.NewLine, lineasDeConsola)}",
                    Encoding.UTF8);
            }
            catch (IOException)
            {
            }
        }

        var camino = caso is not null ? catalogo.Caminos.GetValueOrDefault(caso.Camino) : null;
        var fila = new ResultadoDeCaso(
            corrida,
            enCurso.Nombre,
            enCurso.Carpeta,
            caso is { Items.Count: > 0 } ? string.Join(",", caso.Items) : Caso.ItemDe(enCurso.Carpeta),
            caso?.Camino ?? "?",
            caso is { Cp.Count: > 0 } ? string.Join(",", caso.Cp) : null,
            resultado,
            pasoDeLaFalla,
            motivo,
            enCurso.Segundos,
            alertas.Count > 0 ? string.Join(" | ", alertas.Select(a => a.ToString())) : null,
            camino is null ? "?" : Versiones.HuellaDelCamino(camino, catalogo),
            caso is null ? "?" : Versiones.HuellaDelCaso(caso),
            caso?.DefectoConocido,
            Hasta: caso?.Hasta,
            HuellaTramo: camino is null ? null : Versiones.HuellaDelTramo(camino, catalogo, caso?.Hasta));
        _repositorio.Anotar(fila);
        if (caso is not null && camino is { TramosEnOrden.Count: > 0 })
        {
            _repositorio.AnotarTramos(corrida, enCurso.Nombre, ResultadosDeTramos(caso, camino, catalogo, ejecucion?.TramosPasados ?? [], resultado, pasoDeLaFalla, motivo, ejecucion?.FrenoAntesDeGrabar is not null));
        }
        if (resultado is "FALLO" or "DEFECTO")
        {
            enCurso.DesdeElUltimoOk = _repositorio.DesdeElUltimoOk(fila);
        }
        Notificar();
    }

    /// <summary>El caso es el de regresión de un defecto (<c>defectoConocido</c>) que está registrado y sigue abierto.</summary>
    private static bool DefectoConocidoAbierto(ConfiguracionDePruebas configuracion, Caso? caso) =>
        caso?.DefectoConocido is { } numero
        && Alertas.Registro(configuracion).FirstOrDefault(d => d.Numero.Equals(numero, StringComparison.OrdinalIgnoreCase)) is { Abierto: true };

    // ── Defectos ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Lo que se propone registrar para un caso que falló (de la tanda en vivo o del historial): carpeta según su camino,
    /// el texto que lo delata sacado del motivo, cómo se reproduce y dónde se encontró. Lo demás lo completa quien registra.
    /// </summary>
    public DefectoNuevo ProponerDefecto(string corrida, string caso, string carpeta, string? camino, string? item, string? paso, string? motivo, DateTime fecha)
    {
        var archivoDelCamino = camino is not null ? Catalogo().Caminos.GetValueOrDefault(camino)?.Archivo : null;
        return RegistroDeDefectos.Proponer(Configuracion(), archivoDelCamino, caso, carpeta, item, paso, motivo, corrida, fecha);
    }

    /// <summary>
    /// Lo que propone «Crear rodeo» para un caso que falló: el paso que falló sale del <c>registro.json</c> de la corrida
    /// (nombre, acción y selector) y se busca en el camino y sus bloques; el defecto es el abierto que delata el motivo.
    /// </summary>
    public RodeoPropuesto ProponerRodeo(string corrida, string caso, string camino, string? motivo)
    {
        var entrada = RegistroDePasos.Leer(Path.Combine(CarpetaDeResultados, corrida, caso)).LastOrDefault(e => e.Resultado == "falla");
        var nombre = entrada is null ? null : RodeosDeDefectos.NombreDelPaso(entrada.Paso);
        var pasos = entrada is null ? [] : RodeosDeDefectos.Buscar(Catalogo(), camino, nombre!, entrada.Tipo, entrada.Selector);
        var abiertos = Alertas.Registro(Configuracion()).Where(d => d.Abierto).OrderBy(d => d.Numero).ToList();
        var delata = motivo is null ? null : abiertos.FirstOrDefault(d => d.SeDetectaPor.Count > 0 && d.Delata(motivo));
        return new RodeoPropuesto(nombre, entrada?.Tipo, pasos, abiertos, delata?.Numero, RodeosDeDefectos.Propuesta(entrada?.Tipo ?? "", motivo));
    }

    /// <summary>
    /// Agrega el rodeo al paso y vuelve a cargar los caminos: si el archivo queda con un error que antes no tenía, lo deja
    /// como estaba y lanza con el motivo.
    /// </summary>
    public void CrearRodeo(PasoParaRodeo paso, string defecto, string rodeo)
    {
        bool DelArchivo(ErrorDeCamino e) => Path.GetFullPath(e.Archivo).Equals(Path.GetFullPath(paso.Archivo), StringComparison.OrdinalIgnoreCase);
        var antes = Catalogo().Errores.Where(DelArchivo).Select(e => e.Motivo).ToHashSet();
        var original = RodeosDeDefectos.Escribir(paso, defecto, rodeo);
        if (Catalogo().Errores.Where(DelArchivo).FirstOrDefault(e => !antes.Contains(e.Motivo)) is { } nuevo)
        {
            File.WriteAllBytes(paso.Archivo, original);
            throw new InvalidOperationException($"Con ese rodeo {Path.GetFileName(paso.Archivo)} no valida, así que quedó como estaba: {nuevo.Motivo}.");
        }
    }

    /// <summary>Escribe el defecto en <c>Defectos\</c> con el próximo número. Desde la próxima corrida, la falla que lo delata cuenta como DEFECTO.</summary>
    public Defecto RegistrarDefecto(DefectoNuevo nuevo) => RegistroDeDefectos.Escribir(Configuracion(), nuevo);

    // ── Estado ──────────────────────────────────────────────────────────────────────────────────────────────────────

    public string DescribirActividad() => Actividad switch
    {
        Actividad.PreparandoElEntorno => "preparando el entorno para una tanda",
        Actividad.Arrancando or Actividad.Corriendo => "corriendo una tanda",
        Actividad.EsperandoLogin => "esperando el login para seguir la tanda",
        Actividad.Login => "abierta la ventana de login",
        Actividad.Grabando => "grabando",
        _ => "libre",
    };

    private void Cambiar(Actividad actividad, string? detalle)
    {
        Actividad = actividad;
        DetalleDeActividad = detalle;
        Notificar();
    }

    private void Notificar()
    {
        try
        {
            Cambio?.Invoke();
        }
        catch (Exception)
        {
            // Una pantalla que falla al redibujar no puede cortar la corrida.
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cancelacion?.Cancel();
        await CerrarNavegadorAsync();
    }
}
