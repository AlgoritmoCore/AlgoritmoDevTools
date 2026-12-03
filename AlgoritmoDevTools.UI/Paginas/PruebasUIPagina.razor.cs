using System.Diagnostics;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;
using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.UI.Servicios;
using Microsoft.AspNetCore.Components;
using Tye = AlgoritmoDevTools.Tools.TyeServiceSelector.Services.Entorno;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace AlgoritmoDevTools.UI.Paginas;

/// <summary>La pantalla de Pruebas de pantalla.</summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public partial class PruebasUIPagina : IAsyncDisposable
{
    private const string PreferenciaAncho = "PanelAncho";

    private static readonly (string Id, string Texto)[] Solapas =
    [
        ("casos", "Casos"),
        ("vivo", "En vivo"),
        ("historial", "Historial y fallas"),
        ("defectos", "Defectos"),
        ("grabar", "Grabar"),
    ];

    // La solapa de la cuenta del login automático no tiene texto: la abre la llave, a la derecha de las demás.
    private const string SolapaCuenta = "cuenta";

    [Inject] private ServicioDePruebas Servicio { get; set; } = default!;
    [Inject] private IVentanaDelPanel Ventana { get; set; } = default!;
    [Inject] private BarraDeEstado Barra { get; set; } = default!;
    [Inject] private ArranqueDeLaBarra BarraDelEntorno { get; set; } = default!;
    [Inject] private IDialogosDelSistema Dialogos { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private DotNetObjectReference<PruebasUIPagina>? _referencia;
    private ElementReference _divisor;
    private ElementReference _panel;
    private ElementReference _lector;

    /// <summary>Un Markdown abierto en el lector: la descripción completa de un caso o el documento de una carpeta.</summary>
    private sealed record Lectura(string Titulo, string? Archivo, string Html);

    private Lectura? _lectura;

    /// <summary>
    /// El defecto que se está por registrar desde una falla, con lo que propone la corrida. <see cref="DeLaTanda"/> es la
    /// fila de En vivo de donde salió (para anotarle el número al registrarlo); null si salió del historial.
    /// </summary>
    private sealed class FormularioDeDefecto
    {
        public required string Numero { get; init; }
        public required string Origen { get; init; }
        public required string? Motivo { get; init; }
        public CasoEnCurso? DeLaTanda { get; init; }
        public string Titulo { get; set; } = "";
        public string Carpeta { get; set; } = "";
        public string Estado { get; set; } = "reproducido";
        public string DetalleDelEstado { get; set; } = "";
        public string SeDetectaPor { get; set; } = "";
        public string Sintoma { get; set; } = "";
        public string ComoSeReproduce { get; set; } = "";
        public string EncontradoEn { get; set; } = "";
        public string? Error { get; set; }

        /// <summary>El texto que lo delata no está en el motivo de esta falla: así no la habría detectado.</summary>
        public bool NoDelataEstaFalla => SeDetectaPor.Trim().Length > 0 && Motivo?.Contains(SeDetectaPor.Trim(), StringComparison.OrdinalIgnoreCase) != true;
    }

    private FormularioDeDefecto? _nuevoDefecto;

    /// <summary>El rodeo que se está por crear desde una falla: lo que propone la corrida y lo que va eligiendo el usuario.</summary>
    private sealed class FormularioDeRodeo
    {
        public required string Origen { get; init; }
        public required string? Motivo { get; init; }
        public required RodeoPropuesto Propuesta { get; init; }
        public int Paso { get; set; }
        public string Defecto { get; set; } = "";
        public string Rodeo { get; set; } = "";
        public string? Error { get; set; }

        public PasoParaRodeo? PasoElegido => Paso >= 0 && Paso < Propuesta.Pasos.Count ? Propuesta.Pasos[Paso] : null;

        /// <summary>El defecto elegido no tiene un texto que esté en el motivo de esta falla: con ella, el rodeo no correría.</summary>
        public bool NoLoUsariaEstaFalla => Propuesta.Abiertos.FirstOrDefault(d => d.Numero == Defecto) is { } elegido
            && (Motivo is null || !elegido.Delata(Motivo));
    }

    private FormularioDeRodeo? _nuevoRodeo;

    /// <summary>Los rodeos de siempre para la acción que falló: el texto del rodeo y para qué sirve.</summary>
    private static IEnumerable<(string Rodeo, string Texto)> RodeosTipicos(string? accion)
    {
        yield return ("[]", "Saltear el paso");
        if (accion == "elegir")
        {
            yield return ("""{ "posicion": 1 }""", "Elegir la primera opción de la lista, sin mirar el texto");
        }
        if (accion is "clic" or "dobleClic")
        {
            yield return ("""{ "forzar": true }""", "Hacer el clic aunque otro elemento lo tape");
        }
        yield return ("""[ { "tecla": "Escape" } ]""", "Apretar Escape en lugar del paso");
    }
    private bool _enfocarLector;
    private int _anchoDelPanel = 640;

    private string _solapa = "casos";
    private string _repo = "";
    private bool _appResponde;

    // Back: lo que reportan los paneles de Tye (el mismo lector que la barra y el Selector de servicios). Null = sin revisar.
    private Tye.EntornoCompleto? _back;
    private bool _sesionVigente;
    private string _sesion = "sin revisar";
    private string? _avisoUi;
    private EstadoDeSeguridad _catalogo = new(null, "sin revisar");
    private PermisosDelUsuario _permisos = new(null, "sin revisar", [], false);
    private bool _verSalidaDeSeguridad;
    private bool _revisandoEstado;

    // Casos
    private List<NodoDeCasos> _nodos = [];
    private readonly HashSet<string> _abiertas = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ResultadoDeCaso> _ultimos = new(StringComparer.OrdinalIgnoreCase);
    private string _filtro = "";
    private bool _listaAbierta;
    private string? _pedido;
    private NodoDeCasos? _detalle;
    private bool _lento;
    private bool _aislado;
    private bool _repetibles;

    // Archivos de caso destildados en la lista de la carpeta: la tanda los deja afuera. Se recuerdan mientras la página
    // está abierta, aunque se elija otra cosa y se vuelva.
    private readonly HashSet<string> _excluidos = new(StringComparer.OrdinalIgnoreCase);
    private int _paralelo = 1;
    private Plan? _plan;
    private (int Graban, int Total)? _confirmandoCorrer;
    private IReadOnlyList<TramoDelCaso> _tramos = [];

    // La primera marca «graba» del camino del caso elegido: «Correr lo repetible» frena ahí. Null sin marcas.
    private string? _primeraMarca;
    private TramoDelCaso? _confirmandoTramo;
    private bool _confirmandoTodos;

    // Lo pedido desde el clic hasta que termina la tanda: cubre el arranque, cuando todavía no hay tanda en curso.
    private (string Archivo, TramoPedido Pedido)? _tramosPedidos;

    // Historial
    private List<CorridaGuardada> _corridas = [];
    private string? _corridaElegida;
    private List<ResultadoDeCaso> _resultados = [];
    private ResultadoDeCaso? _resultadoElegido;
    private List<(EntradaDeRegistro Entrada, CapturaDelRegistro Captura)> _capturas = [];
    private Componentes.CarruselDeCapturas? _carrusel;
    private string? _desdeElUltimoOk;
    private string? _consola;
    private string? _notificaciones;
    private string? _sinNotificaciones;

    // Front
    private bool _confirmandoCortarFront;
    private bool _reiniciarCompilando = true;
    private bool _verSalidaDelFront;

    // Defectos e instalación
    private List<(Defecto Defecto, List<string> Casos)> _defectos = [];
    private string _proximoDefecto = "DI-001";
    // Instalación: se revisa al entrar sólo si cambiaron los requisitos desde la última revisión que dio bien.
    private List<Chequeo> _chequeos = [];
    private EstadoDeInstalacion _instalacion = new(null, "Sin revisar.");
    private bool _revisandoInstalacion;
    private bool _verInstalacion;
    private IReadOnlyList<string> _problemasDelRepo = [];

    private string TextoDeAyuda =>
        "Los caminos (cómo se recorre una pantalla) y los casos (con qué datos) son archivos JSON del repo de pruebas. " +
        "Las pruebas corren en el Edge instalado, sin ventana; el panel en vivo muestra lo que pasa. " +
        "Cada corrida que graba, graba de verdad en la base local.";

    protected override void OnInitialized()
    {
        Servicio.Cambio += AlCambio;
        Servicio.Aviso += AlAviso;
        Ventana.Cambio += AlCambio;
        Servicio.PantallaAbierta = true;
        if (int.TryParse(Servicio.Repositorio.Preferencia(PreferenciaAncho), out var ancho))
        {
            _anchoDelPanel = ancho;
        }
        if (Servicio.Tanda is { Fin: null })
        {
            _solapa = "vivo";
        }
        PrepararCarpeta();
        CargarCasos();
        _ = RevisarEstado();
    }

    /// <summary>Si falta la carpeta de pruebas (o algo de su estructura, o la skill), la crea sin pisar nada.</summary>
    private void PrepararCarpeta()
    {
        try
        {
            var preparacion = Servicio.PrepararCarpeta();
            if (preparacion.Creados.Count > 0)
            {
                Barra.Informar($"Se creó lo que faltaba de {Servicio.CarpetaDelRepo} y la skill /caso-prueba ({preparacion.Creados.Count} carpetas y archivos).", "estado-exito");
            }
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudo preparar la carpeta de pruebas: {ex.Message}", "estado-error");
        }
    }

    private void ActualizarSkill()
    {
        PreparadorDelRepoDePruebas.ActualizarSkill(AlgoritmoDevTools.Core.Infrastructure.RutasDeTrabajo.CarpetaDeRepositorios);
        Barra.Informar("Skill /caso-prueba actualizada.", "estado-exito");
        _ = RevisarInstalacion();
    }

    protected override async Task OnAfterRenderAsync(bool primera)
    {
        if (_enfocarLector && _lectura is not null)
        {
            // Con el foco adentro, Esc lo cierra.
            _enfocarLector = false;
            await _lector.FocusAsync();
        }
        if (Ventana.Estado == EstadoDelPanel.Incrustado)
        {
            _referencia ??= DotNetObjectReference.Create(this);
            await JS.InvokeVoidAsync("devtools.armarDivisor", _divisor, _panel, _referencia);
        }
    }

    [JSInvokable]
    public async Task AnchoDelPanelCambiado(int ancho)
    {
        _anchoDelPanel = ancho;
        Servicio.Repositorio.GuardarPreferencia(PreferenciaAncho, ancho.ToString());
        await Servicio.MostrarPanelAsync(true, ancho);
    }

    private void AlCambio() => _ = InvokeAsync(StateHasChanged);

    private void AlAviso(string texto, string clase) => _ = InvokeAsync(() => Barra.Informar(texto, clase));

    private void ElegirSolapa(string solapa)
    {
        _solapa = solapa;
        switch (solapa)
        {
            case "historial":
                CargarHistorial();
                break;
            case "defectos":
                CargarDefectos();
                break;
        }
    }

    // ── Estado ──────────────────────────────────────────────────────────────────────────────────────────────────────

    private async Task RevisarEstado()
    {
        _revisandoEstado = true;
        try
        {
            var configuracion = Servicio.Configuracion();
            _repo = await Task.Run(() => $"{Servicio.CarpetaDelRepo} · {Versiones.DelRepo(Servicio.CarpetaDelRepo)}");
            _problemasDelRepo = await Task.Run(() => ChequeoDeInstalacion.ProblemasDelRepo(Servicio));
            await Servicio.Front.RevisarAsync(configuracion.UrlBase);
            try
            {
                _back = await new Tye.ProveedorTye().ObtenerEstadoAsync();
            }
            catch (Exception)
            {
                _back = null;
            }
            _appResponde = await ChequeoDeInstalacion.AppRespondeAsync(configuracion.UrlBase);
            _avisoUi = _appResponde ? await Task.Run(() => Versiones.AvisoDeLaUI(configuracion)) : null;
            _catalogo = await SeguridadLocal.CatalogoAsync(configuracion);
            var credenciales = Servicio.CredencialesGuardadas();
            _permisos = await SeguridadLocal.PermisosAsync(configuracion, credenciales?.Usuario, credenciales?.GrupoEconomico);
            if (_appResponde && !Servicio.Ocupado)
            {
                (_sesionVigente, _sesion) = await Servicio.EstadoDeSesionAsync();
            }
            else if (!_appResponde)
            {
                (_sesionVigente, _sesion) = (false, "sin revisar: la app no responde");
            }
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudo revisar el estado: {ex.Message}", "estado-error");
        }
        finally
        {
            _revisandoEstado = false;
            await InvokeAsync(StateHasChanged);
        }
        await RevisarInstalacionSiCambio();
    }

    // Apagado, las tandas sin sesión abren Edge para entrar a mano aunque haya una cuenta guardada.
    private void CambiarLoginAutomatico(ChangeEventArgs e) => Servicio.LoginAutomaticoActivo = e.Value is true;

    // El ojo al lado de la llave: lo acopla si estaba oculto, lo oculta si se veía (acoplado o separado).
    private void AlternarPanelEnVivo()
    {
        if (Ventana.Estado == EstadoDelPanel.Oculto)
        {
            Ventana.Acoplar();
        }
        else
        {
            Ventana.Ocultar();
        }
    }

    private static string ClaseDe(bool? ok) => ok switch { true => "estado-exito", false => "estado-error", _ => "estado-neutro" };

    /// <summary>Catálogo (actualizador sólo de Seguridad si hace falta) y permisos del usuario del login automático.</summary>
    private async Task ActualizarSeguridad()
    {
        var credenciales = Servicio.CredencialesGuardadas();
        await Servicio.Seguridad.ActualizarAsync(Servicio.Configuracion(), credenciales is { } c ? (c.Usuario, c.GrupoEconomico) : null);
        Barra.Informar(Servicio.Seguridad.Detalle ?? "", Servicio.Seguridad.Fallo ? "estado-error" : "estado-exito");
        await RevisarEstado();
    }

    // ── Front ───────────────────────────────────────────────────────────────────────────────────────────────────────

    private bool FrontOcupado => Servicio.Front.Estado is EstadoDelFront.Compilando or EstadoDelFront.Arrancando;

    private string TextoDelFront => Servicio.Front.Estado switch
    {
        EstadoDelFront.Detenido => "detenido",
        EstadoDelFront.Compilando => "compilando...",
        EstadoDelFront.Arrancando => "arrancando...",
        EstadoDelFront.Arriba => Servicio.Front.EsPropio ? "arriba (DevTools)" : "arriba",
        EstadoDelFront.Fallo => "falló",
        EstadoDelFront.Ajeno => Servicio.Front.Detalle ?? "levantado fuera de DevTools",
        _ => "?",
    };

    private string ClaseDelFront => Servicio.Front.Estado switch
    {
        EstadoDelFront.Arriba or EstadoDelFront.Ajeno => "estado-exito",
        EstadoDelFront.Fallo => "estado-error",
        EstadoDelFront.Detenido => "estado-advertencia",
        _ => "estado-neutro",
    };

    // ── Back ────────────────────────────────────────────────────────────────────────────────────────────────────────

    private string TextoDelBack => _back switch
    {
        null => "sin revisar",
        { Vivo: false } => "no corre",
        var e when e.Servicios.Count > 0 && e.Listos == e.Servicios.Count => $"arriba ({e.Listos}/{e.Servicios.Count})",
        var e => $"arrancando ({e.Listos}/{e.Servicios.Count})",
    };

    private string ClaseDelBack => _back switch
    {
        null => "estado-neutro",
        { Vivo: false } => "estado-error",
        var e when e.Servicios.Count > 0 && e.Listos == e.Servicios.Count => "estado-exito",
        _ => "estado-advertencia",
    };

    // El tooltip nombra los que todavía no están listos: es lo que hay que mirar cuando la app no arranca.
    private string? DetalleDelBack => _back is { Vivo: true } e && e.Servicios.Where(s => !s.Arriba).Select(s => $"{s.Nombre} ({s.Estado})").ToList() is { Count: > 0 } faltan
        ? $"Todavía no están listos: {string.Join(", ", faltan)}."
        : null;

    /// <summary>
    /// El ojo del Back: abre la barra del entorno de DevTools para controlar Tye, o la trae al frente si ya está.
    /// </summary>
    /// <remarks>Referencia: AlgoritmoDevTools.Tools.TyeServiceSelector/README.referencia-tecnica-funcional-selector-de-servicios.md.</remarks>
    private void AbrirLaBarraDelEntorno()
    {
        // Sin barra abierta es el «Controlar» del Selector: el entorno lo levantó otro y su sello puede ser de otro momento.
        if (!ArranqueDeLaBarra.EstaCorriendo())
        {
            Tye.SelloDeConexion.Borrar();
        }

        if (BarraDelEntorno.Lanzar() is { } error)
        {
            Barra.Informar($"No se pudo abrir la barra del entorno: {error}", "estado-error");
        }
    }

    /// <summary>Levanta el front; sin <paramref name="compilar"/>, con lo último compilado (<c>--no-build</c>).</summary>
    private async Task LevantarFront(bool compilar)
    {
        try
        {
            await Servicio.Front.LevantarAsync(Servicio.ComandoDelFront(compilar));
            if (Servicio.Front.Estado == EstadoDelFront.Ajeno)
            {
                Barra.Informar($"El front ya está arriba, {Servicio.Front.Detalle}.", "estado-neutro");
            }
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudo levantar el front: {ex.Message}", "estado-error");
        }
    }

    /// <summary>
    /// Reinicia el front, compilando o no. Si lo levantó otro, primero pide confirmación para cortarlo; la confirmación
    /// levanta como se pidió (<c>_reiniciarCompilando</c>).
    /// </summary>
    private async Task ReiniciarFront(bool cortarAjeno, bool compilar)
    {
        _confirmandoCortarFront = false;
        try
        {
            var comando = Servicio.ComandoDelFront(compilar);
            await Servicio.Front.RevisarAsync(comando.Url);
            if (Servicio.Front.Estado == EstadoDelFront.Ajeno && !cortarAjeno)
            {
                _reiniciarCompilando = compilar;
                _confirmandoCortarFront = true;
                return;
            }
            _avisoUi = null;
            await Servicio.Front.ReiniciarAsync(comando, cortarAjeno);
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudo reiniciar el front: {ex.Message}", "estado-error");
        }
    }

    private async Task DetenerFront()
    {
        await Servicio.Front.DetenerAsync(Servicio.Configuracion().UrlBase);
        Barra.Informar("Front detenido.", "estado-neutro");
    }

    // ── Casos ───────────────────────────────────────────────────────────────────────────────────────────────────────

    private void CargarCasos()
    {
        try
        {
            var configuracion = Servicio.Configuracion();
            var catalogo = Servicio.Catalogo();
            _ultimos = Servicio.Repositorio.UltimosResultados();
            _nodos = NodoDeCasos.Armar(configuracion.Casos, catalogo, _ultimos);
            if (_abiertas.Count == 0)
            {
                foreach (var nodo in _nodos.Where(n => !n.EsCaso && n.Nivel == 0))
                {
                    _abiertas.Add(nodo.Pedido);
                }
            }
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudieron leer los casos: {ex.Message}", "estado-error");
        }
    }

    /// <summary>El nodo de la carpeta elegida, si lo elegido es una carpeta.</summary>
    private NodoDeCasos? CarpetaElegida() =>
        _pedido is null or "todos" ? null : _nodos.FirstOrDefault(n => !n.EsCaso && n.Pedido.Equals(_pedido, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Los casos que corre la carpeta: los suyos y los de sus subcarpetas, en el orden del árbol. Con «Sólo repetibles»,
    /// sólo los que no graban, igual que la corrida.
    /// </summary>
    private List<NodoDeCasos> CasosDeLaCarpeta(NodoDeCasos carpeta) =>
        _nodos.Where(n => n.EsCaso && (!_repetibles || n.Repetible) && n.Ancestros.Contains(carpeta.Ruta, StringComparer.OrdinalIgnoreCase)).ToList();

    /// <summary>
    /// Si el caso graba, dicho como corre ahora: con «Sólo repetibles» y una marca <c>graba</c> antes de su <c>hasta</c>,
    /// frena ahí; sin «Sólo repetibles», graba.
    /// </summary>
    private string DescribirGrabacion(NodoDeCasos caso) => (caso.Graba, caso.MarcaGraba) switch
    {
        (false, _) => "repetible",
        (true, { } marca) when _repetibles => $"frena antes de grabar ({marca})",
        (true, { } marca) => $"graba: {marca}",
        _ => "graba",
    };

    /// <summary>La subcarpeta del caso dentro de la carpeta elegida; null si está directamente en ella.</summary>
    private static string? SubcarpetaDelCaso(NodoDeCasos carpeta, NodoDeCasos caso) =>
        caso.Ruta.Length > carpeta.Ruta.Length + 1 ? caso.Ruta[(carpeta.Ruta.Length + 1)..] : null;

    /// <summary>La descripción (Markdown) tiene más para leer que la breve que se muestra al lado del nombre.</summary>
    private static bool HayDescripcionCompleta(NodoDeCasos caso) =>
        caso.Descripcion is { } descripcion && DocumentosDeCasos.HayMasQueLaBreve(descripcion);

    /// <summary>Abre el lector con el Markdown del archivo (el de una carpeta) o, sin archivo, con el texto (la descripción del caso).</summary>
    private void Leer(string titulo, string? archivo, string? texto)
    {
        try
        {
            var markdown = archivo is not null ? File.ReadAllText(archivo) : texto ?? string.Empty;
            _lectura = new Lectura(titulo, archivo, DocumentosDeCasos.AHtml(markdown));
            _enfocarLector = true;
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudo leer {archivo}: {ex.Message}", "estado-error");
        }
    }

    private void TeclaEnElLector(KeyboardEventArgs e)
    {
        if (e.Key == "Escape")
        {
            _lectura = null;
        }
    }

    private IEnumerable<NodoDeCasos> NodosVisibles()
    {
        if (_filtro.Length > 0)
        {
            // Las carpetas también: filtrando por un item (USER198207) aparece su carpeta para correrla entera.
            return _nodos.Where(n => n.Nombre.Contains(_filtro, StringComparison.OrdinalIgnoreCase)
                || (n.EsCaso && n.Ruta.Contains(_filtro, StringComparison.OrdinalIgnoreCase)));
        }
        // Un nodo se ve si todas sus carpetas de arriba están abiertas.
        return _nodos.Where(n => n.Ancestros.All(_abiertas.Contains));
    }

    /// <summary>La lista de casos flota debajo del filtro: se abre al escribir o con la lupa, sin correr la pantalla.</summary>
    private void AlternarLista() => _listaAbierta = !_listaAbierta;

    private void Filtrar(ChangeEventArgs e)
    {
        _filtro = e.Value?.ToString() ?? string.Empty;
        _listaAbierta = true;
    }

    private void TeclaEnElFiltro(KeyboardEventArgs e)
    {
        if (e.Key == "Escape")
        {
            _listaAbierta = false;
        }
        else if (e.Key is "ArrowDown" or "Enter")
        {
            _listaAbierta = true;
        }
    }

    /// <summary>Elegir cierra la lista; abrir o cerrar una carpeta (la flecha) la deja abierta.</summary>
    private void ElegirDeLaLista(string pedido, NodoDeCasos? nodo)
    {
        Elegir(pedido, nodo);
        _listaAbierta = false;
    }

    private void Alternar(string carpeta)
    {
        if (!_abiertas.Remove(carpeta))
        {
            _abiertas.Add(carpeta);
        }
    }

    private void Elegir(string pedido, NodoDeCasos? nodo)
    {
        _pedido = pedido;
        _detalle = nodo is { EsCaso: true } ? nodo : null;
        _plan = null;
        _confirmandoCorrer = null;
        CargarTramos();
    }

    // ── Tramos ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    private void CargarTramos()
    {
        _confirmandoTramo = null;
        _confirmandoTodos = false;
        try
        {
            _tramos = _detalle?.Archivo is { } archivo ? Servicio.TramosDelCaso(archivo) : [];
            _primeraMarca = _detalle?.Archivo is { } delCaso ? Servicio.PrimeraMarcaDelCaso(delCaso) : null;
        }
        catch (Exception ex)
        {
            _tramos = [];
            _primeraMarca = null;
            Barra.Informar($"No se pudieron leer los tramos: {ex.Message}", "estado-error");
        }
    }

    private void PedirTramo(TramoDelCaso tramo)
    {
        if (tramo.Graba)
        {
            _confirmandoTramo = tramo;
            return;
        }
        CorrerTramo(tramo);
    }

    /// <summary>
    /// «Correr lo repetible» de un caso con tramos: el caso entero, desde el principio, con «Sólo repetibles». Frena bien en
    /// la primera marca <c>graba</c>, así que no graba y no pide confirmación. Aprueba las marcas <c>hasta</c> que pasa.
    /// </summary>
    private void CorrerLoRepetible()
    {
        if (_tramos.Count > 0)
        {
            CorrerTramo(_tramos[^1], seguir: false, soloRepetibles: true);
        }
    }

    /// <summary>
    /// Corre el caso elegido hasta el tramo, sin tocar el <c>hasta</c> de su archivo. Con <paramref name="seguir"/>, si la
    /// pestaña quedó parada en una marca anterior de este caso, sigue desde ahí; «Correr todos» empieza siempre de cero.
    /// </summary>
    private void CorrerTramo(TramoDelCaso tramo, bool seguir = true, bool soloRepetibles = false)
    {
        _confirmandoTramo = null;
        _confirmandoTodos = false;
        if (_detalle is null)
        {
            return;
        }
        var pedido = _detalle.Pedido;
        var desde = seguir && _detalle.Archivo is { } archivo ? Servicio.DesdeDondeSigue(archivo, tramo.Hasta) : null;
        var tramoPedido = new TramoPedido(tramo.Hasta, desde);
        var opciones = new OpcionesDeCorrida(_lento, _aislado, soloRepetibles, 1, tramoPedido);
        // Se queda en la lista de tramos: los que se vuelven a correr se blanquean y el spinner arranca en el primero.
        // Lo que pasa en el browser se ve en el panel en vivo.
        _tramosPedidos = _detalle.Archivo is { } delPedido ? (delPedido, tramoPedido) : null;
        _ = Task.Run(async () =>
        {
            try
            {
                await Servicio.CorrerAsync([pedido], opciones);
            }
            catch (Exception ex)
            {
                await InvokeAsync(() => Barra.Informar(ex.Message, "estado-error"));
            }
            await InvokeAsync(() =>
            {
                _tramosPedidos = null;
                CargarCasos();
                CargarTramos();
                StateHasChanged();
            });
        });
    }

    /// <summary>Cómo está un tramo dentro de la tanda de tramos en curso.</summary>
    private enum TramoEnLaTanda { Fuera, Paso, Corriendo, Pendiente }

    /// <summary>
    /// La tanda de tramos de este caso que está corriendo (o pedida y arrancando): lo pedido y el caso en curso, que es
    /// null mientras arranca. Null si no hay ninguna.
    /// </summary>
    private (TramoPedido Pedido, CasoEnCurso? Caso)? TandaDeTramos()
    {
        if (_detalle?.Archivo is not { } archivo)
        {
            return null;
        }
        if (Servicio.Tanda is { Fin: null, Tramo: { } pedido, Casos: [var caso] } && MismoArchivo(caso.Archivo, archivo))
        {
            return (pedido, caso);
        }
        return _tramosPedidos is { } pedidos && MismoArchivo(pedidos.Archivo, archivo) ? (pedidos.Pedido, null) : null;
    }

    private static bool MismoArchivo(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Los que se vuelven a correr van del siguiente a la marca de donde sigue (o del primero) hasta el pedido. De esos,
    /// los que ya pasaron en esta corrida, el primero que no pasó (el que corre) y los que esperan su turno.
    /// </summary>
    private TramoEnLaTanda EnLaTanda(TramoDelCaso tramo, (TramoPedido Pedido, CasoEnCurso? Caso) tanda)
    {
        static bool Igual(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        var desde = tanda.Pedido.Desde is { } marca ? IndiceDelTramo(t => Igual(t.Hasta, marca)) + 1 : 0;
        var hasta = IndiceDelTramo(t => Igual(t.Hasta, tanda.Pedido.Hasta));
        var indice = IndiceDelTramo(t => ReferenceEquals(t, tramo));
        if (hasta < 0 || indice < desde || indice > hasta)
        {
            return TramoEnLaTanda.Fuera;
        }
        var pasados = tanda.Caso?.TramosPasados ?? [];
        bool Paso(TramoDelCaso t) => t.Hasta is { } h && pasados.Contains(h, StringComparer.OrdinalIgnoreCase);
        if (Paso(tramo))
        {
            return TramoEnLaTanda.Paso;
        }
        var corriendo = desde;
        while (corriendo < hasta && Paso(_tramos[corriendo]))
        {
            corriendo++;
        }
        return indice == corriendo ? TramoEnLaTanda.Corriendo : TramoEnLaTanda.Pendiente;
    }

    private int IndiceDelTramo(Func<TramoDelCaso, bool> condicion)
    {
        for (var i = 0; i < _tramos.Count; i++)
        {
            if (condicion(_tramos[i]))
            {
                return i;
            }
        }
        return -1;
    }

    private static string NombreDelTramo(TramoDelCaso tramo) => tramo.Hasta ?? "hasta el final";

    // El último de los tramos del principio que no graban: hasta ahí se puede correr todo sin grabar.
    private TramoDelCaso? UltimoQueNoGraba() => _tramos.TakeWhile(t => !t.Graba).LastOrDefault();

    private static (string Texto, string Clase) TextoDelTramo(TramoDelCaso tramo) => tramo.Estado switch
    {
        EstadoDelTramo.Aprobado when tramo.FalloDespues => ($"aprobado el {tramo.Aprobacion!.Fecha.ToLocalTime():dd/MM HH:mm} · después {(tramo.Ultimo!.Resultado == "CORTADO" ? "se cortó" : "falló")} el {tramo.Ultimo.Fecha.ToLocalTime():dd/MM HH:mm}{(tramo.Ultimo.Paso is { } pasoDespues ? $" en «{pasoDespues}»" : "")}", "estado-advertencia"),
        EstadoDelTramo.Aprobado => ($"aprobado el {tramo.Aprobacion!.Fecha.ToLocalTime():dd/MM HH:mm}", "estado-exito"),
        EstadoDelTramo.Fallo when tramo.Ultimo!.Resultado == "CORTADO" => ($"cortado el {tramo.Ultimo.Fecha.ToLocalTime():dd/MM HH:mm}", "estado-advertencia"),
        EstadoDelTramo.Fallo => ($"falló el {tramo.Ultimo!.Fecha.ToLocalTime():dd/MM HH:mm}{(tramo.Ultimo.Paso is { } paso ? $" en «{paso}»" : "")}", "estado-error"),
        EstadoDelTramo.Cambio => ("pasó, pero cambiaron sus pasos: volver a correrlo", "estado-advertencia"),
        _ => ("sin correr", "estado-neutro"),
    };

    private OpcionesDeCorrida Opciones => new(_lento, _aislado, _repetibles, _paralelo, Excluidos: ExcluidosDeLaCarpeta());

    /// <summary>
    /// Los destildados que tocan a la carpeta elegida (una copia: la tanda corre en otro hilo). Con un caso o con la regresión
    /// no hay lista, así que no se excluye nada.
    /// </summary>
    private HashSet<string>? ExcluidosDeLaCarpeta() =>
        CarpetaElegida() is { } carpeta
        && CasosDeLaCarpeta(carpeta).Where(c => c.Archivo is { } a && _excluidos.Contains(a)).Select(c => c.Archivo!).ToHashSet(StringComparer.OrdinalIgnoreCase) is { Count: > 0 } excluidos
            ? excluidos
            : null;

    private void AlternarExcluido(string archivo)
    {
        if (!_excluidos.Remove(archivo))
        {
            _excluidos.Add(archivo);
        }
        _plan = null;
        _confirmandoCorrer = null;
    }

    /// <summary>Tilda todos los casos de la carpeta o, si ya están todos, los destilda.</summary>
    private void AlternarTodos(List<NodoDeCasos> casos)
    {
        var archivos = casos.Where(c => c.Archivo is not null).Select(c => c.Archivo!).ToList();
        if (archivos.Any(_excluidos.Contains))
        {
            _excluidos.ExceptWith(archivos);
        }
        else
        {
            _excluidos.UnionWith(archivos);
        }
        _plan = null;
        _confirmandoCorrer = null;
    }

    /// <summary>Con una carpeta elegida y todos sus casos destildados no hay nada que correr.</summary>
    private bool NadaTildado() =>
        CarpetaElegida() is { } carpeta && CasosDeLaCarpeta(carpeta) is { Count: > 0 } casos && casos.All(c => c.Archivo is { } a && _excluidos.Contains(a));

    // Un caso con marcas «hasta» se corre desde la lista de tramos («Correr todos» llega hasta el final): Correr y el plan sobran.
    private bool PorTramos => _detalle is not null && _tramos.Count > 0;

    private void VerPlan()
    {
        if (_pedido is null)
        {
            return;
        }
        _plan = Servicio.Planear([_pedido], Opciones);
    }

    private void PedirCorrer()
    {
        if (_pedido is null || NadaTildado())
        {
            return;
        }
        var plan = Servicio.Planear([_pedido], Opciones);
        var graban = plan.Pasos.Count(p => p.Graba);
        if (graban > 0)
        {
            _confirmandoCorrer = (graban, plan.Pasos.Count);
            return;
        }
        Correr();
    }

    private void Correr()
    {
        _confirmandoCorrer = null;
        var pedido = _pedido!;
        _solapa = "vivo";
        _ = Task.Run(async () =>
        {
            try
            {
                await Servicio.CorrerAsync([pedido], Opciones);
            }
            catch (Exception ex)
            {
                await InvokeAsync(() => Barra.Informar(ex.Message, "estado-error"));
            }
            await InvokeAsync(() =>
            {
                CargarCasos();
                CargarTramos();
                StateHasChanged();
            });
        });
    }

    private static string ClaseDe(string? resultado) => resultado switch
    {
        "OK" => "estado-exito",
        "FALLO" => "estado-error",
        "DEFECTO" => "estado-advertencia",
        "CORTADO" => "estado-advertencia",
        "corriendo" => "estado-advertencia",
        _ => "estado-neutro",
    };

    private static string DescribirUltimo(ResultadoDeCaso? ultimo) =>
        ultimo is null ? "nunca corrió" : $"{ultimo.Resultado} {ultimo.Fecha?.ToLocalTime():dd/MM HH:mm}";

    // ── Historial ───────────────────────────────────────────────────────────────────────────────────────────────────

    private void CargarHistorial() => _corridas = Servicio.Repositorio.CorridasRecientes();

    // Clic en una fila: la despliega debajo; clic de nuevo, la cierra.
    private void AlternarCorrida(string corrida)
    {
        if (_corridaElegida == corrida)
        {
            _corridaElegida = null;
            _resultados = [];
            _resultadoElegido = null;
            return;
        }
        ElegirCorrida(corrida);
    }

    private void AlternarResultado(ResultadoDeCaso resultado)
    {
        if (_resultadoElegido == resultado)
        {
            _resultadoElegido = null;
            return;
        }
        ElegirResultado(resultado);
    }

    private void ElegirCorrida(string corrida)
    {
        _corridaElegida = corrida;
        _resultados = Servicio.Repositorio.ResultadosDe(corrida);
        _resultadoElegido = null;
        _capturas = [];
    }

    private void VerResultadoDeLaTanda(string corrida, string caso)
    {
        _solapa = "historial";
        CargarHistorial();
        ElegirCorrida(corrida);
        if (_resultados.FirstOrDefault(r => r.Caso == caso) is { } resultado)
        {
            ElegirResultado(resultado);
        }
    }

    private void ElegirResultado(ResultadoDeCaso resultado)
    {
        _resultadoElegido = resultado;
        var carpeta = CarpetaDe(resultado);
        _capturas = RegistroDePasos.Leer(carpeta)
            .SelectMany(e => e.Capturas.Select(c => (e, new CapturaDelRegistro(c, Path.Combine(carpeta, c)))))
            .Where(x => File.Exists(x.Item2.Ruta))
            .ToList();
        _desdeElUltimoOk = resultado.Resultado is "FALLO" or "DEFECTO" ? Servicio.Repositorio.DesdeElUltimoOk(resultado) : null;
        _consola = ConsolaDe(Leer(Path.Combine(carpeta, "errores.txt")));
        var notificaciones = Leer(Path.Combine(carpeta, "notificaciones.txt"))?.Trim();
        var vacias = notificaciones is not null && notificaciones.StartsWith("(sin notificaciones", StringComparison.Ordinal);
        _notificaciones = vacias ? null : notificaciones;
        _sinNotificaciones = vacias ? notificaciones!.Trim('(', ')') : null;
    }

    /// <summary>
    /// De errores.txt, sólo las líneas de consola. Paso y motivo ya están en el recuadro de la falla; el archivo los
    /// repite porque es lo que se adjunta al TP o a soporte. Null si la consola vino vacía.
    /// </summary>
    private static string? ConsolaDe(string? errores)
    {
        if (errores is null) return null;
        var marca = errores.IndexOf("Consola:", StringComparison.Ordinal);
        var consola = marca < 0 ? errores : errores[(marca + "Consola:".Length)..];
        return string.IsNullOrWhiteSpace(consola) ? null : consola.Trim();
    }

    private string CarpetaDe(ResultadoDeCaso resultado) => Path.Combine(Servicio.CarpetaDeResultados, resultado.Corrida, resultado.Caso);

    private static string? Leer(string archivo) => File.Exists(archivo) ? File.ReadAllText(archivo) : null;

    private void AbrirCarpetaDelCaso()
    {
        if (_resultadoElegido is not null)
        {
            Abrir(CarpetaDe(_resultadoElegido));
        }
    }

    private async Task Exportar()
    {
        var destino = await Dialogos.ElegirDondeGuardar("Exportar el historial", "Historial (*.jsonl)|*.jsonl", "historial.jsonl");
        if (destino is null)
        {
            return;
        }
        try
        {
            var lineas = Servicio.Repositorio.ExportarJsonl(destino);
            Barra.Informar($"Exportadas {lineas} líneas a {destino}.", "estado-exito");
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudo exportar: {ex.Message}", "estado-error");
        }
    }

    // ── Defectos e instalación ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Registrar defecto desde una fila de En vivo: el camino y los items salen del archivo del caso.</summary>
    private void RegistrarDefectoDe(TandaEnCurso tanda, CasoEnCurso caso)
    {
        Caso? delArchivo = null;
        try
        {
            delArchivo = Caso.Leer(caso.Archivo);
        }
        catch (Exception)
        {
            // Sin el archivo (lo movieron o no valida) se propone igual, sin camino: la carpeta queda en Infraestructura.
        }
        var item = delArchivo is { Items.Count: > 0 } ? string.Join(", ", delArchivo.Items) : Caso.ItemDe(caso.Carpeta);
        AbrirNuevoDefecto(tanda.Corrida, caso.Nombre, caso.Carpeta, delArchivo?.Camino, item, caso.Paso, caso.Motivo, DateTime.Now, caso);
    }

    /// <summary>Registrar defecto desde un resultado de Historial y fallas.</summary>
    private void RegistrarDefectoDe(ResultadoDeCaso resultado) =>
        AbrirNuevoDefecto(resultado.Corrida, resultado.Caso, resultado.Carpeta, resultado.Camino, resultado.Item, resultado.Paso, resultado.Motivo,
            resultado.Fecha?.ToLocalTime() ?? DateTime.Now, null);

    private void AbrirNuevoDefecto(string corrida, string caso, string carpeta, string? camino, string? item, string? paso, string? motivo, DateTime fecha, CasoEnCurso? deLaTanda)
    {
        try
        {
            var propuesta = Servicio.ProponerDefecto(corrida, caso, carpeta, camino, item, paso, motivo, fecha);
            var (estado, detalle) = propuesta.Estado.Split(" · ", 2) is [var e, var d] ? (e, d) : (propuesta.Estado, "");
            _nuevoDefecto = new FormularioDeDefecto
            {
                Numero = Alertas.ProximoNumero(Alertas.Registro(Servicio.Configuracion())),
                Origen = $"{caso} · corrida {corrida}",
                Motivo = motivo,
                DeLaTanda = deLaTanda,
                Carpeta = propuesta.Carpeta,
                Estado = estado,
                DetalleDelEstado = detalle,
                SeDetectaPor = propuesta.SeDetectaPor ?? "",
                Sintoma = propuesta.Sintoma,
                ComoSeReproduce = propuesta.ComoSeReproduce,
                EncontradoEn = propuesta.EncontradoEn,
            };
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudo armar el defecto: {ex.Message}", "estado-error");
        }
    }

    /// <summary>Crear rodeo desde una fila de En vivo: el camino sale del archivo del caso.</summary>
    private void CrearRodeoDe(TandaEnCurso tanda, CasoEnCurso caso)
    {
        string? camino = null;
        try
        {
            camino = Caso.Leer(caso.Archivo).Camino;
        }
        catch (Exception)
        {
            // Sin el caso no hay camino donde buscar el paso: el formulario lo dice.
        }
        AbrirNuevoRodeo(tanda.Corrida, caso.Nombre, camino, caso.Motivo);
    }

    /// <summary>Crear rodeo desde un resultado de Historial y fallas.</summary>
    private void CrearRodeoDe(ResultadoDeCaso resultado) => AbrirNuevoRodeo(resultado.Corrida, resultado.Caso, resultado.Camino, resultado.Motivo);

    private void AbrirNuevoRodeo(string corrida, string caso, string? camino, string? motivo)
    {
        try
        {
            var propuesta = camino is null
                ? new RodeoPropuesto(null, null, [], [], null, "[]")
                : Servicio.ProponerRodeo(corrida, caso, camino, motivo);
            _nuevoRodeo = new FormularioDeRodeo
            {
                Origen = $"{caso} · corrida {corrida}",
                Motivo = motivo,
                Propuesta = propuesta,
                Defecto = propuesta.Defecto ?? propuesta.Abiertos.FirstOrDefault()?.Numero ?? "",
                Rodeo = propuesta.Rodeo,
            };
        }
        catch (Exception ex)
        {
            Barra.Informar($"No se pudo armar el rodeo: {ex.Message}", "estado-error");
        }
    }

    private void GuardarRodeo()
    {
        if (_nuevoRodeo is not { PasoElegido: { } paso } formulario)
        {
            return;
        }
        try
        {
            Servicio.CrearRodeo(paso, formulario.Defecto, formulario.Rodeo);
            _nuevoRodeo = null;
            CargarCasos();
            CargarTramos();
            Barra.Informar($"Rodeo de {formulario.Defecto} agregado en «{formulario.Propuesta.Paso}» ({Path.GetFileName(paso.Archivo)}). Vale desde la próxima corrida, mientras el defecto no esté corregido.", "estado-exito");
        }
        catch (Exception ex)
        {
            formulario.Error = ex.Message;
        }
    }

    private void GuardarDefecto()
    {
        if (_nuevoDefecto is not { } formulario)
        {
            return;
        }
        try
        {
            var defecto = Servicio.RegistrarDefecto(new DefectoNuevo(
                formulario.Titulo,
                formulario.Carpeta,
                formulario.DetalleDelEstado.Trim().Length > 0 ? $"{formulario.Estado} · {formulario.DetalleDelEstado.Trim()}" : formulario.Estado,
                formulario.SeDetectaPor.Trim().Length > 0 ? formulario.SeDetectaPor.Trim() : null,
                formulario.Sintoma,
                formulario.ComoSeReproduce,
                formulario.EncontradoEn));
            _nuevoDefecto = null;
            // Lo que ya corrió queda como corrió: la fila no cambia a DEFECTO, pero dice con qué número quedó.
            formulario.DeLaTanda?.Alertas.Add($"Registrado como {defecto.Numero}: desde la próxima corrida, esta falla cuenta como DEFECTO mientras no esté corregido.");
            CargarDefectos();
            Barra.Informar($"Registrado {defecto.Numero} en {defecto.Archivo}. Falta completar origen, alcance, propuesta y los textos para Facundo Piriz y el TP.", "estado-exito");
            var archivo = Path.Combine(Servicio.CarpetaDelRepo, defecto.Archivo);
            Leer($"{defecto.Numero} · {defecto.Titulo}", archivo, null);
        }
        catch (Exception ex)
        {
            formulario.Error = ex.Message;
        }
    }

    private void CargarDefectos()
    {
        var configuracion = Servicio.Configuracion();
        _ultimos = Servicio.Repositorio.UltimosResultados();
        var registro = Alertas.Registro(configuracion);
        var porDefecto = BuscadorDeCasos.Todos(configuracion.Casos)
            .Select(a => { try { return Caso.Leer(a); } catch { return null; } })
            .OfType<Caso>()
            .Where(c => c.DefectoConocido is not null)
            .GroupBy(c => c.DefectoConocido!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Nombre).ToList(), StringComparer.OrdinalIgnoreCase);
        _defectos = registro.OrderBy(d => d.Numero).Select(d => (d, porDefecto.GetValueOrDefault(d.Numero) ?? [])).ToList();
        _proximoDefecto = Alertas.ProximoNumero(registro);
    }

    /// <summary>Usa la última revisión si los requisitos no cambiaron; si cambiaron (o falló), revisa de nuevo.</summary>
    private async Task RevisarInstalacionSiCambio()
    {
        try
        {
            _instalacion = await Task.Run(() => ChequeoDeInstalacion.Recordada(Servicio));
        }
        catch (Exception ex)
        {
            _instalacion = new(false, $"No se pudo calcular la huella de los requisitos: {ex.Message}");
            return;
        }
        // Con una tanda corriendo no se arranca la revisión: usa el browser de pruebas. Queda "sin revisar" hasta la próxima.
        if (_instalacion.Ok != true && !Servicio.Ocupado)
        {
            await RevisarInstalacion();
        }
        await InvokeAsync(StateHasChanged);
    }

    private async Task RevisarInstalacion()
    {
        if (_revisandoInstalacion)
        {
            return;
        }
        _revisandoInstalacion = true;
        await InvokeAsync(StateHasChanged);
        try
        {
            _chequeos = await ChequeoDeInstalacion.RevisarAsync(Servicio);
            var fallan = _chequeos.Where(c => c.Ok == false).ToList();
            _instalacion = fallan.Count == 0
                ? ChequeoDeInstalacion.Recordada(Servicio)
                : new(false, string.Join(" · ", fallan.Select(c => $"{c.Nombre}: {c.Detalle}")));
        }
        catch (Exception ex)
        {
            _instalacion = new(false, $"No se pudo revisar la instalación: {ex.Message}");
        }
        finally
        {
            _revisandoInstalacion = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private static void Abrir(string ruta)
    {
        try
        {
            Process.Start(new ProcessStartInfo(ruta) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Sin programa asociado: no hay nada más que hacer desde acá.
        }
    }

    public async ValueTask DisposeAsync()
    {
        Servicio.Cambio -= AlCambio;
        Servicio.Aviso -= AlAviso;
        Ventana.Cambio -= AlCambio;
        Servicio.PantallaAbierta = false;
        _referencia?.Dispose();
        Barra.Limpiar();
        await Task.CompletedTask;
    }
}

/// <summary>Una captura del registro de pasos, como data URL para mostrarla en la página.</summary>
public sealed record CapturaDelRegistro(string Archivo, string Ruta)
{
    private string? _url;

    public string Momento => Archivo.Split('-', '.') is { Length: >= 2 } partes ? partes[1] : "";

    // Se lee una vez: el carrusel la dibuja grande y en miniatura, y vuelve a dibujar con cada flecha.
    public string Url => _url ??= $"data:image/png;base64,{Convert.ToBase64String(File.ReadAllBytes(Ruta))}";
}

/// <summary>Un nodo del árbol de casos: una carpeta o un caso.</summary>
public sealed class NodoDeCasos
{
    public required string Nombre { get; init; }

    /// <summary>Lo que se pide al correr: la ruta de la carpeta desde Casos\, o el nombre del caso.</summary>
    public required string Pedido { get; init; }

    public required string Ruta { get; init; }

    /// <summary>El archivo del caso (sólo en los casos).</summary>
    public string? Archivo { get; init; }

    public int Nivel { get; init; }
    public bool EsCaso { get; init; }
    public IReadOnlyList<string> Ancestros { get; init; } = [];
    public int Cantidad { get; set; }
    public string? Camino { get; init; }
    public string? Descripcion { get; init; }
    public string? Cp { get; init; }
    /// <summary>Corrido hasta su <c>hasta</c> puede grabar (<see cref="ZonaQueGraba.PuedeGrabar"/>).</summary>
    public bool Graba { get; init; }

    /// <summary>La primera marca <c>graba</c> antes de su <c>hasta</c>: donde frena con «Sólo repetibles».</summary>
    public string? MarcaGraba { get; init; }

    /// <summary>Corre con «Sólo repetibles» (<see cref="ZonaQueGraba.CorreConSoloRepetibles"/>), igual que la tanda.</summary>
    public bool Repetible { get; init; }

    public string? Problema { get; init; }
    public bool CaminoBorrador { get; init; }
    public ResultadoDeCaso? Ultimo { get; init; }

    /// <summary>El Markdown de una carpeta que se lee desde la pantalla: su <c>COBERTURA.md</c> (o <c>README.md</c>).</summary>
    public string? Documento { get; init; }

    public static List<NodoDeCasos> Armar(string carpetaDeCasos, CatalogoDeCaminos catalogo, IReadOnlyDictionary<string, ResultadoDeCaso> ultimos)
    {
        var nodos = new List<NodoDeCasos>();
        var carpetas = new Dictionary<string, NodoDeCasos>(StringComparer.OrdinalIgnoreCase);
        foreach (var archivo in BuscadorDeCasos.Todos(carpetaDeCasos).OrderBy(a => a, StringComparer.OrdinalIgnoreCase))
        {
            var partes = BuscadorDeCasos.Carpetas(carpetaDeCasos, archivo);
            for (var i = 0; i < partes.Length; i++)
            {
                var ruta = string.Join(Path.DirectorySeparatorChar, partes[..(i + 1)]);
                if (!carpetas.TryGetValue(ruta, out var carpeta))
                {
                    carpeta = new NodoDeCasos
                    {
                        Nombre = partes[i],
                        Pedido = ruta,
                        Ruta = ruta,
                        Nivel = i,
                        Ancestros = Enumerable.Range(1, i).Select(n => string.Join(Path.DirectorySeparatorChar, partes[..n])).ToList(),
                        Documento = DocumentosDeCasos.DeLaCarpeta(Path.Combine(carpetaDeCasos, ruta)),
                    };
                    carpetas[ruta] = carpeta;
                    nodos.Add(carpeta);
                }
                carpeta.Cantidad++;
            }

            var nombre = Path.GetFileNameWithoutExtension(archivo);
            Caso? caso = null;
            string? problema;
            try
            {
                caso = Caso.Leer(archivo);
                var problemas = ValidadorDeCaso.Validar(caso, catalogo);
                problema = problemas.Count == 0 ? null : string.Join("; ", problemas);
            }
            catch (Exception ex)
            {
                problema = ex.Message;
            }
            var delCaso = caso is null ? null : catalogo.Caminos.GetValueOrDefault(caso.Camino);
            nodos.Add(new NodoDeCasos
            {
                Nombre = nombre,
                Pedido = nombre,
                Ruta = string.Join(Path.DirectorySeparatorChar, partes),
                Archivo = archivo,
                Nivel = partes.Length,
                EsCaso = true,
                Ancestros = Enumerable.Range(1, partes.Length).Select(n => string.Join(Path.DirectorySeparatorChar, partes[..n])).ToList(),
                Camino = caso?.Camino,
                Descripcion = caso?.Descripcion,
                Cp = caso is { Cp.Count: > 0 } ? string.Join(", ", caso.Cp) : null,
                Graba = caso is not null && ZonaQueGraba.PuedeGrabar(delCaso, catalogo, caso.Hasta, caso.Repetible, porTramos: false),
                MarcaGraba = caso is not null && delCaso is not null ? ZonaQueGraba.PrimeraMarca(delCaso, catalogo, caso.Hasta) : null,
                Repetible = caso is not null && ZonaQueGraba.CorreConSoloRepetibles(delCaso, catalogo, caso.Repetible),
                Problema = problema,
                CaminoBorrador = caso is not null && catalogo.Caminos.TryGetValue(caso.Camino, out var camino) && camino.Borrador,
                Ultimo = ultimos.GetValueOrDefault(nombre),
            });
        }
        return nodos;
    }
}
