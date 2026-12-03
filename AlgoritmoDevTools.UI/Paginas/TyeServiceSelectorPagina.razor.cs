using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Core.Theming;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;
using AlgoritmoDevTools.Tools.TyeServiceSelector.Services;
using AlgoritmoDevTools.Tools.TyeServiceSelector.Services.Entorno;
using AlgoritmoDevTools.UI;
using AlgoritmoDevTools.UI.Componentes;
using AlgoritmoDevTools.UI.Servicios;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace AlgoritmoDevTools.UI.Paginas;

public partial class TyeServiceSelectorPagina : IDisposable
{
    [Inject]
    private BarraDeEstado Barra { get; set; } = default!;

    [Inject]
    private IVentanaPrincipal Ventana { get; set; } = default!;

    [Inject]
    private ArranqueDeLaBarra BarraDelEntorno { get; set; } = default!;


    /// <summary>
    /// Servicios que siempre quedan tildados, con el motivo que se muestra al pasar el mouse. La
    /// casilla va deshabilitada: destildarlos deja un entorno que no sirve para nada. Sumar uno
    /// nuevo es agregarlo acá y en <c>Views/TyeServiceSelectorView.cs</c>, que tiene su propia copia.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> ServiciosObligatorios =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["seguridad"] = "Sin este servicio no levanta ninguno de los demás.",
            ["ui"] = "Es el front: sin él no hay pantalla desde donde usar lo que se levante.",
        };

    /// <summary>
    /// Servicio que la pantalla vuelve a tildar cada vez que arma la selección entera —"Desmarcar
    /// todos", aplicar un perfil—, porque casi todo circuito termina pasando por él. A diferencia
    /// de los obligatorios se puede destildar a mano, y al refrescar manda el archivo generado.
    /// </summary>
    private const string ServicioSugerido = "orquestador";

    private sealed class ServicioElegible
    {
        public required string Nombre { get; init; }
        public bool Activo { get; set; }
    }

    private List<ServicioElegible> _servicios = new();
    private IReadOnlyList<(string Nombre, string Servicios)> _escenarios = [];
    /// <summary>
    /// El escenario del combo. Arranca en el último elegido (se recuerda entre sesiones) sólo como propuesta: no se
    /// aplica solo, porque lo tildado al abrir es la selección guardada en el perfil.
    /// </summary>
    private string _escenarioElegido = ConfiguracionDevTools.Compartida.UltimoEscenario ?? string.Empty;
    private bool _ocupado;
    private RevisionDelEntorno? _revision;
    private CancellationTokenSource? _vigia;

    private readonly IProveedorDeEntorno _entorno = new ProveedorTye();

    /// <summary>Se tocó Levantar y el entorno todavía es asunto de esta pantalla.</summary>
    private bool _levantando;

    /// <summary>El panel contesta y no queda ninguno abajo: ya no hay nada que cancelar.</summary>
    private bool _todosArriba;

    private CancellationTokenSource? _miraElArranque;

    /// <summary>
    /// Si la barra está abierta, o sea si ya se está controlando el entorno desde ella. Sale del
    /// mutex de instancia única, el mismo que impide que se abra una segunda.
    /// </summary>
    private bool _barraAbierta;

    protected override void OnInitialized()
    {
        Releer();
        _escenarios = [.. LectorDeServiciosDev.Escenarios(ServiciosEnv), .. LectorDeServiciosDev.Grupos(ServiciosEnv)];
    }

    protected override async Task OnInitializedAsync() => await Revisar();

    private void Releer()
    {
        if (!File.Exists(TyeServiceToggler.MasterYamlPath))
        {
            _servicios = new List<ServicioElegible>();
            Informar($"No se encontró el maestro en {TyeServiceToggler.MasterYamlPath}.", "estado-error");
            return;
        }

        // Lo tildado sale de la selección guardada en el perfil activo, la misma que usa dev.ps1 run.
        var guardada = SeleccionDelPerfil();
        _servicios = TyeServiceToggler.ReadServices()
            .Where(s => EsSeleccionable(s.Name))
            .Select(s => new ServicioElegible { Nombre = s.Name, Activo = guardada is null || guardada.Contains(s.Name) || EsObligatorio(s.Name) })
            .ToList();

        if (_servicios.Count == 0)
        {
            Informar("No se encontraron servicios en la lista 'services:' del tye.yaml.", "estado-advertencia");
            return;
        }

        var activos = _servicios.Count(s => s.Activo);
        Informar(
            guardada is null
                ? $"{_servicios.Count} servicios — todos activos (el perfil no tiene una selección guardada)."
                : $"{_servicios.Count} servicios — {activos} activos (según el perfil {PerfilesService.Shared.Activo?.Nombre}).",
            "estado-neutro");
    }

    /// <summary>Servicios que guardó el perfil activo, o null cuando levanta todos.</summary>
    private static IReadOnlySet<string>? SeleccionDelPerfil()
    {
        var perfiles = PerfilesService.Shared;
        var activo = perfiles.Activo;
        var catalogo = perfiles.Catalogo();
        if (activo is null || catalogo is null)
        {
            return null;
        }
        var ids = LectorDeServiciosDev.Expandir(
            Path.Combine(RutasDeTrabajo.AlgoritmoCore, "Dev", "services.env"),
            perfiles.Lector.ServiciosTye(activo.Nombre),
            catalogo.Servicios());

        // tye.yaml nombra los servicios por app-id (cuentacorriente) y la selección los expande a id (cuenta-corriente).
        return ids?.SelectMany(id => catalogo.Servicios().Where(s => s.Id == id).SelectMany(s => new[] { s.Id, s.AppId }))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// La UI y su sidecar no se eligen: el preparador los conserva siempre como soporte externo y dev.ps1
    /// rechaza su nombre en la selección. Los sidecars tampoco: acompañan a su servicio.
    /// </summary>
    private static bool EsSeleccionable(string nombre) =>
        !nombre.EndsWith(TyeServiceToggler.DaprSuffix, StringComparison.OrdinalIgnoreCase)
        && PerfilesService.Shared.Catalogo()?.Servicios()
            .Any(s => s.PorDefecto && s.Tipo != "frontend"
                      && (s.Id.Equals(nombre, StringComparison.OrdinalIgnoreCase) || s.AppId.Equals(nombre, StringComparison.OrdinalIgnoreCase))) != false;

    /// <summary>Lo que se le pasa a <c>dev.ps1 tye services</c>: <c>all</c> si están todos tildados.</summary>
    private IReadOnlyList<string> Destinos() =>
        _servicios.All(s => s.Activo) ? ["all"] : _servicios.Where(s => s.Activo).Select(s => s.Nombre).ToList();

    /// <summary>Guarda la selección en el perfil activo con dev.ps1, que la valida. Devuelve el error, o null.</summary>
    private static async Task<string?> GuardarEnElPerfil(IReadOnlyList<string> destinos)
    {
        var resultado = await PerfilesService.Shared.Acciones.GuardarServiciosTyeAsync(destinos, null);
        if (resultado.ExitCode == 0)
        {
            return null;
        }
        var texto = string.IsNullOrWhiteSpace(resultado.StdErr) ? resultado.StdOut : resultado.StdErr;
        return texto.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).LastOrDefault(l => l.Length > 0)
            ?? $"dev.ps1 terminó con código {resultado.ExitCode}.";
    }

    private static bool EsObligatorio(string nombre) => ServiciosObligatorios.ContainsKey(nombre);

    /// <summary>Por qué el servicio no se puede destildar, o <c>null</c> si sí se puede.</summary>
    private static string? MotivoObligatorio(string nombre) =>
        ServiciosObligatorios.TryGetValue(nombre, out var motivo) ? motivo : null;

    private static bool EsSugerido(string nombre) =>
        string.Equals(nombre, ServicioSugerido, StringComparison.OrdinalIgnoreCase);

    /// <summary>Texto que se muestra al pasar el mouse por la casilla del servicio.</summary>
    private static string TituloDe(string nombre) =>
        MotivoObligatorio(nombre)
        ?? (EsSugerido(nombre)
            ? $"Sugerido: casi todo circuito termina pasando por '{nombre}'. Se puede destildar."
            : nombre);

    private void Alternar(ServicioElegible servicio, ChangeEventArgs e)
    {
        if (EsObligatorio(servicio.Nombre)) return;
        servicio.Activo = e.Value is true;
    }

    /// <summary>
    /// Al desmarcar sobreviven los obligatorios y el sugerido: la lista entera en blanco no es un
    /// punto de partida útil para ninguna combinación.
    /// </summary>
    private void MarcarTodos(bool valor)
    {
        foreach (var servicio in _servicios)
        {
            servicio.Activo = valor || EsObligatorio(servicio.Nombre) || EsSugerido(servicio.Nombre);
        }
    }

    // --- Escenarios ------------------------------------------------------

    /// <summary>
    /// Tilda los servicios de un escenario o grupo de <c>Dev/services.env</c>, expandido con las mismas reglas que
    /// dev.ps1. No guarda nada: para que dev.ps1 run lo use hay que guardarlo en el perfil.
    /// </summary>
    private void AplicarEscenario(ChangeEventArgs e)
    {
        _escenarioElegido = e.Value?.ToString() ?? string.Empty;
        var configuracion = ConfiguracionDevTools.Compartida;
        configuracion.UltimoEscenario = string.IsNullOrEmpty(_escenarioElegido) ? null : _escenarioElegido;
        configuracion.Guardar();
        var catalogo = PerfilesService.Shared.Catalogo();
        if (string.IsNullOrEmpty(_escenarioElegido) || catalogo is null)
        {
            return;
        }
        var ids = LectorDeServiciosDev.Expandir(ServiciosEnv, _escenarioElegido, catalogo.Servicios());
        var nombres = ids is null
            ? null
            : catalogo.Servicios().Where(s => ids.Contains(s.Id)).SelectMany(s => new[] { s.Id, s.AppId })
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var servicio in _servicios)
        {
            servicio.Activo = nombres is null || nombres.Contains(servicio.Nombre) || EsObligatorio(servicio.Nombre) || EsSugerido(servicio.Nombre);
        }
        Informar(
            $"Escenario '{_escenarioElegido}' aplicado — {_servicios.Count(s => s.Activo)} servicio(s) tildado(s). Tocá 'Guardar selección' para que dev.ps1 run lo use.",
            "estado-neutro");
    }

    private static string ServiciosEnv => Path.Combine(RutasDeTrabajo.AlgoritmoCore, "Dev", "services.env");

    // --- Levantar el entorno ------------------------------------------------

    /// <summary>
    /// Cómo está el entorno ahora: contra qué base se va a levantar y qué le falta. Se muestra en
    /// la pantalla, sin pedir confirmación: el dato sirve para enterarse, no para frenar a nadie.
    /// </summary>
    private sealed record RevisionDelEntorno(
        string? Servidor,
        string? BaseDeDatos,
        string? ErrorDeConexion,
        ResultadoDePrerrequisitos Prerrequisitos);

    /// <summary>
    /// Mira contra qué base se va a levantar y qué le falta al entorno. Corre sola al abrir la
    /// pantalla y después de destrabar algo: el dato está a la vista antes de apretar nada, que es
    /// lo que evita el ciclo completo cuando la conexión apuntaba a otro lado.
    /// </summary>
    private async Task Revisar()
    {
        // Lo que decide el botón (Levantar o Controlar) es barato: se mira antes que la revisión completa, que con
        // Docker, netsh y Python tarda unos segundos. Sin esto, al abrir con Tye corriendo el botón decía «Levantar»
        // hasta que terminaba todo.
        _entornoCorriendo = LanzadorDeTye.HayTyeCorriendo();
        _barraAbierta = ArranqueDeLaBarra.EstaCorriendo();
        StateHasChanged();

        try
        {
            // Las dos consultas levantan procesos (docker, netsh) o leen el perfil, así que
            // van fuera del hilo de la interfaz.
            var conexion = await Task.Run(ChequeoDePrerrequisitos.ConexionConfigurada);
            var prerrequisitos = await Task.Run(() => new ChequeoDePrerrequisitos().Revisar());

            // Barato: abre el mutex y lo cierra. Decide si el botón ofrece controlar o dejar de
            // hacerlo, así que se mira en cada vuelta de la revisión.
            _barraAbierta = ArranqueDeLaBarra.EstaCorriendo();

            _revision = new RevisionDelEntorno(conexion.Servidor, conexion.Base, conexion.Error, prerrequisitos);
            _entornoCorriendo = prerrequisitos.HayEntornoCorriendo;
        }
        catch (Exception ex)
        {
            Informar($"No se pudo revisar el entorno: {ex.Message}", "estado-error");
        }

        StateHasChanged();
        Vigilar();
    }

    /// <summary>
    /// Mientras falte algo —o mientras haya un entorno corriendo—, vuelve a mirar sola cada cinco
    /// segundos.
    ///
    /// <para>
    /// El remedio de casi todos los faltantes pasa por afuera de esta pantalla —abrir Docker
    /// Desktop y esperar a que arranque es el caso de todos los días—, así que una revisión que
    /// corre una sola vez al abrir deja el cartel viejo colgado: el usuario arregla lo que había
    /// que arreglar y la pantalla le sigue diciendo que está roto.
    /// </para>
    ///
    /// <para>
    /// Sólo mira mientras hay algo que mirar: cuando no falta nada se apaga, porque cada vuelta
    /// levanta un <c>docker ps</c>, un <c>netsh</c> y los user-secrets.
    /// </para>
    /// </summary>
    private void Vigilar()
    {
        // Mientras falte algo, porque el remedio pasa por afuera de esta pantalla; y mientras haya
        // entorno corriendo, porque si no se frena desde la barra el botón se queda diciendo
        // «Controlar» para siempre.
        // Con una migración en curso también se sigue mirando: Levantar se habilita solo cuando termina.
        var hayQueSeguirMirando = (_revision is not null
            && (!_revision.Prerrequisitos.Listo || _revision.Prerrequisitos.HayEntornoCorriendo))
            || EjecucionDesacoplada.EnCurso() is not null;

        if (!hayQueSeguirMirando)
        {
            Parar();
            return;
        }

        // Ya hay una mirando: Revisar() vuelve a pasar por acá en cada vuelta.
        if (_vigia is not null) return;

        _vigia = new CancellationTokenSource();
        var corte = _vigia.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                using var reloj = new PeriodicTimer(TimeSpan.FromSeconds(5));
                while (await reloj.WaitForNextTickAsync(corte))
                {
                    await InvokeAsync(Revisar);
                }
            }
            catch (OperationCanceledException)
            {
                // Se apagó porque ya no falta nada, o porque se cerró la pantalla.
            }
        }, corte);
    }

    private void Parar()
    {
        _vigia?.Cancel();
        _vigia?.Dispose();
        _vigia = null;
    }

    /// <summary>
    /// Corre el remedio del faltante con permisos de administrador y vuelve a revisar. El caso real
    /// es el de los puertos que Windows le reserva a Hyper-V: sin elevar, el comando contesta
    /// «Error de sistema 5» y el contenedor sigue sin arrancar.
    /// </summary>
    /// <summary>
    /// Corre el remedio de un faltante (instalar PyYAML, arrancar un contenedor de Dapr) y vuelve a revisar. Si falla,
    /// la barra de estado muestra la última línea de lo que dijo el comando.
    /// </summary>
    private async Task EjecutarRemedio(FaltanteDelEntorno faltante)
    {
        if (faltante.Comando is not { } comando)
        {
            return;
        }
        _ocupado = true;
        Informar($"Ejecutando: {faltante.Remedio}", "estado-neutro");
        StateHasChanged();
        try
        {
            var resultado = await Task.Run(() => ProcessRunner.RunProcess(comando.Ejecutable, comando.Argumentos));
            var detalle = (resultado.StdErr + "\n" + resultado.StdOut).Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
            Informar(resultado.ExitCode == 0
                    ? "Listo. Revisando de nuevo..."
                    : $"El comando terminó con error{(detalle is null ? string.Empty : $": {detalle}")}",
                resultado.ExitCode == 0 ? "estado-exito" : "estado-error");
        }
        catch (Exception ex)
        {
            Informar($"No se pudo ejecutar: {ex.Message}", "estado-error");
        }
        finally
        {
            _ocupado = false;
        }
        await Revisar();
    }

    private async Task Destrabar(FaltanteDelEntorno faltante)
    {
        _ocupado = true;
        Informar("Pidiendo permisos de administrador...", "estado-neutro");
        StateHasChanged();

        try
        {
            var resultado = await Task.Run(() => ArregloElevado.Ejecutar(faltante.Remedio));

            Informar(resultado switch
            {
                ResultadoDelArreglo.Hecho => "Listo. Revisando de nuevo...",
                ResultadoDelArreglo.Cancelado => "Se canceló el permiso, no se tocó nada.",
                _ => "El arreglo no funcionó. Probalo a mano en una consola de administrador."
            }, resultado == ResultadoDelArreglo.Hecho ? "estado-exito" : "estado-advertencia");

            if (resultado != ResultadoDelArreglo.Hecho) return;
        }
        finally
        {
            _ocupado = false;
        }

        await Revisar();
    }

    /// <summary>
    /// Guarda la selección en el perfil activo (<c>dev.ps1 tye services</c>) sin arrancar nada, para quien
    /// prefiera levantar con <c>dev.ps1 run</c> desde su consola.
    /// </summary>
    private async Task Generar()
    {
        if (_servicios.All(s => !s.Activo))
        {
            Informar("Tildá al menos un servicio antes de guardar.", "estado-advertencia");
            return;
        }

        _ocupado = true;
        StateHasChanged();
        try
        {
            var error = await GuardarEnElPerfil(Destinos());
            if (error is null)
            {
                Informar($"Selección guardada en el perfil {PerfilesService.Shared.Activo?.Nombre}. Arrancá con dev.ps1 run.", "estado-exito");
            }
            else
            {
                Informar($"dev.ps1 rechazó la selección: {error}", "estado-error");
            }
        }
        finally
        {
            _ocupado = false;
        }
    }

    /// <summary>
    /// Abre la barra, escribe el archivo, deja registrado con qué base se levanta y arranca tye en
    /// su propia consola. La ventana se minimiza recién cuando el panel contesta: antes de eso no se sabe si
    /// arrancó, y minimizar una ventana para que el usuario descubra solo que falló sería peor que
    /// no minimizarla.
    /// </summary>
    private async Task Levantar()
    {
        // Un segundo tye con los mismos servicios se pelea por los puertos y se pisa los
        // contenedores. Si ya hay uno, no se levanta nada: la barra se engancha al que está. Se
        // vuelve a preguntar acá en vez de confiar en el rótulo, porque entre el render y el clic
        // el entorno pudo haberse frenado.
        if (LanzadorDeTye.HayTyeCorriendo())
        {
            Controlar();
            return;
        }

        if (_servicios.All(s => !s.Activo))
        {
            Informar("Tildá al menos un servicio antes de levantar.", "estado-advertencia");
            return;
        }

        if (_revision?.Prerrequisitos.Bloqueante is { } bloqueante)
        {
            Informar($"No se puede levantar: {bloqueante.Que}", "estado-advertencia");
            return;
        }

        // El botón ya está deshabilitado, pero la migración pudo arrancar entre el render y el clic.
        if (EjecucionDesacoplada.EnCurso() is { } tarea)
        {
            Informar(EjecucionDesacoplada.MotivoParaNoLevantar(tarea), "estado-advertencia");
            return;
        }

        _ocupado = true;
        Informar($"Guardando la selección en el perfil y arrancando {ComandoDeArranque}...", "estado-neutro");
        StateHasChanged();

        // La barra sale con el clic, antes de generar nada: es lo único que el usuario tiene para
        // mirar mientras tye compila, y apareciendo al final el botón parece no haber hecho nada.
        // Si después algo falla, la barra dice «Sin entorno», que es la verdad.
        var errorDeLaBarra = BarraDelEntorno.Lanzar();

        try
        {
            var error = await GuardarEnElPerfil(Destinos());
            if (error is not null)
            {
                Informar($"dev.ps1 rechazó la selección: {error}", "estado-error");
                return;
            }

            SelloDeConexion.Escribir(_revision?.Servidor, _revision?.BaseDeDatos, PerfilesService.Shared.Activo?.Nombre);

            var proceso = new LanzadorDeTye().Levantar(SinCompilar);

            if (proceso is null)
            {
                Informar("No se pudo abrir dev.ps1 run. ¿El checkout de AlgoritmoCore tiene perfiles de desarrollo?", "estado-error");
                return;
            }

            if (errorDeLaBarra is not null)
            {
                // Que la barra no abra no impide que el entorno levante, pero hay que decirlo: si
                // se calla, parece que no pasó nada.
                Informar($"Tye arrancando, pero no se pudo abrir la barra: {errorDeLaBarra}", "estado-advertencia");
                return;
            }

            Informar("Tye arrancando en su propia consola. Seguilo en la barra.", "estado-exito");

            // La ventana ya no se minimiza sola. Mientras arranca, el botón ofrece cancelar, y eso
            // no sirve de nada con la ventana en la barra de tareas; cuando están todos arriba pasa
            // a «Cerrar» y se va cuando el usuario quiere.
            _levantando = true;
            MirarElArranque();
        }
        catch (Exception ex)
        {
            Informar($"Error al levantar: {ex.Message}", "estado-error");
        }
        finally
        {
            _ocupado = false;
        }
    }

    /// <summary>
    /// Hay un entorno corriendo, así que el botón controla en vez de levantar. Sale de la última
    /// revisión, que es lo que alcanza para el rótulo; la decisión de verdad la toma
    /// <see cref="Levantar"/> en el momento del clic.
    /// </summary>
    private bool HayQueControlar => _entornoCorriendo;

    /// <summary>Si hay un tye corriendo: se mira al empezar cada revisión y se confirma al terminarla.</summary>
    private bool _entornoCorriendo;

    /// <summary>Levantar con dev.ps1 run --no-build. Tildado por defecto; se recuerda entre sesiones.</summary>
    private static bool SinCompilar => ConfiguracionDevTools.Compartida.LevantarSinCompilar != false;

    private static void CambiarSinCompilar(ChangeEventArgs e)
    {
        var configuracion = ConfiguracionDevTools.Compartida;
        configuracion.LevantarSinCompilar = e.Value is true ? null : false;
        configuracion.Guardar();
    }

    /// <summary>Levantar sin --watch. Destildado por defecto; se recuerda entre sesiones.</summary>
    private static bool SinWatch => ConfiguracionDevTools.Compartida.LevantarSinWatch == true;

    private static void CambiarSinWatch(ChangeEventArgs e)
    {
        var configuracion = ConfiguracionDevTools.Compartida;
        configuracion.LevantarSinWatch = e.Value is true ? true : null;
        configuracion.Guardar();
    }

    /// <summary>La línea que se va a correr, para el mensaje de arranque.</summary>
    private static string ComandoDeArranque =>
        "dev.ps1 run" + (SinCompilar ? " --no-build" : string.Empty) + (LanzadorDeTye.ConWatch ? " --watch" : string.Empty);

    /// <summary>
    /// Engancha la barra al entorno que ya está corriendo, sin tocar nada más.
    ///
    /// <para>
    /// No hace falta nada del otro lado: la barra lee el estado de la API del panel y no de quien
    /// la lanzó, así que controla cualquier tye que conteste —reiniciar, bajar y subir servicios,
    /// frenar—. Engancharse es, literalmente, no levantar otro y abrirla.
    /// </para>
    ///
    /// <para>
    /// <b>No se genera el yaml ni se registra el perfil</b>, y <b>el sello de conexión se borra</b>.
    /// Ese entorno lo levantó otro —otra sesión de DevTools, o el usuario desde su consola— y con
    /// qué base arrancó no nos consta. Escribir el de la conexión configurada ahora sería afirmar
    /// lo que no sabemos; dejar el que había es peor todavía, porque es de otro momento y puede
    /// describir un entorno que ya no existe.
    /// </para>
    ///
    /// <para>
    /// <b>El caso que lo puso en evidencia</b>: se levantó contra una base, después se cambió a
    /// otra y se reiniciaron los servicios, y al cerrar y volver a abrir DevTools el Controlar
    /// heredaba el sello de la primera. La barra arrancaba en ámbar avisando de un desfase que ya
    /// estaba resuelto. Sin sello no hay nada que comparar: la barra muestra la base configurada
    /// sin afirmar que es contra la que corre el entorno, que es exactamente lo que sabemos.
    /// </para>
    ///
    /// <para>
    /// La consola de tye tampoco es nuestra, así que <c>PidDeTye</c> queda como esté. Al frenar la
    /// cierra igual el barrido por nombre, que es el caso que ese código ya contempla.
    /// </para>
    /// </summary>
    private void Controlar()
    {
        SelloDeConexion.Borrar();

        var error = BarraDelEntorno.Lanzar();

        if (error is not null)
        {
            Informar($"No se pudo abrir la barra: {error}", "estado-error");
            return;
        }

        Informar("Enganchada al entorno que ya estaba corriendo. Controlalo desde la barra.", "estado-exito");
        Ventana.Minimizar();
    }

    /// <summary>
    /// Qué ofrece el botón principal, que depende del momento: levantar, controlar lo que ya está
    /// corriendo, cancelar lo que se está levantando, o cerrar cuando terminó y acá no queda nada
    /// por hacer.
    /// </summary>
    private enum Principal { Levantar, Controlar, DejarDeControlar, Cancelar, Cerrar }

    private Principal QueOfrece =>
        _levantando ? (_todosArriba ? Principal.Cerrar : Principal.Cancelar)
        : HayQueControlar ? (_barraAbierta ? Principal.DejarDeControlar : Principal.Controlar)
        : Principal.Levantar;

    private string TextoDelPrincipal => QueOfrece switch
    {
        Principal.Controlar => "Controlar",
        Principal.DejarDeControlar => "Dejar de controlar",
        Principal.Cancelar => "Cancelar",
        Principal.Cerrar => "Cerrar",
        _ => "Levantar"
    };

    /// <summary>
    /// Levantar con un faltante que hace fallar dev.ps1 run seguro (Python o PyYAML) no tiene sentido: se deshabilita
    /// hasta que la revisión lo vea resuelto. Controlar, Cancelar y Cerrar no dependen de eso.
    /// </summary>
    private bool NoSePuedeLevantar => QueOfrece == Principal.Levantar
        && (_revision?.Prerrequisitos.Bloqueante is not null || TareaEnCurso is not null);

    /// <summary>
    /// Acción de dev.ps1 (31, 30, adopt, restaurar) corriendo: escribe en la base y exige Tye detenido, así que Levantar
    /// se deshabilita y su tooltip dice por qué. Se relee del disco: la tarea pudo lanzarse desde otra ventana.
    /// </summary>
    private EstadoDeEjecucion? TareaEnCurso => EjecucionDesacoplada.EnCurso();

    private string AyudaDelPrincipal => QueOfrece == Principal.Levantar && TareaEnCurso is { } tarea
        ? EjecucionDesacoplada.MotivoParaNoLevantar(tarea)
        : NoSePuedeLevantar
        ? $"No se puede levantar: {_revision!.Prerrequisitos.Bloqueante!.Que} Resolvelo con el comando de abajo (Ejecutar ▶)."
        : QueOfrece switch
    {
        Principal.Controlar => "Ya hay un entorno corriendo: abre la barra enganchada a esa instancia",
        Principal.DejarDeControlar => "Cierra la barra. El entorno sigue corriendo: no se frena ningún servicio",
        Principal.Cancelar => "Frena lo que se está levantando y cierra la barra",
        Principal.Cerrar => "El entorno está arriba: cierra esta ventana y seguilo desde la barra",
        _ => "Genera el archivo, arranca tye y abre la barra"
    };

    private async Task Accionar()
    {
        switch (QueOfrece)
        {
            case Principal.DejarDeControlar:
                DejarDeControlar();
                break;

            case Principal.Cancelar:
                Cancelar();
                break;

            case Principal.Cerrar:
                Ventana.Cerrar();
                break;

            default:
                await Levantar();
                break;
        }
    }

    /// <summary>
    /// Cierra la barra sin tocar el entorno.
    ///
    /// <para>
    /// Es la salida del modo «controlar»: se dejó de mirar, pero los servicios siguen corriendo.
    /// Hace falta que el botón lo diga, porque con el entorno arriba y la barra ya abierta lo único
    /// que ofrecía era «Controlar», que es lo que ya estaba hecho.
    /// </para>
    /// </summary>
    private void DejarDeControlar()
    {
        if (!ArranqueDeLaBarra.Cerrar())
        {
            Informar("No se encontró la barra para cerrarla.", "estado-advertencia");
            return;
        }

        _barraAbierta = false;
        Informar("Se cerró la barra. El entorno sigue corriendo.", "estado-neutro");
    }

    /// <summary>
    /// Aborta el levantado pidiéndole a la barra que frene, que es la que sabe hacerlo bien:
    /// espera a que bajen los servicios, cierra la consola de tye, barre los huérfanos y se cierra.
    /// Reimplementarlo acá sería tener dos frenados que se separan con el tiempo.
    /// </summary>
    private void Cancelar()
    {
        if (!ArranqueDeLaBarra.PedirQueFrene())
        {
            Informar("No se encontró la barra para frenar el entorno. Frenalo desde ella.", "estado-advertencia");
            return;
        }

        DejarDeMirarElArranque();
        Informar("Frenando el entorno. La barra muestra el avance y se cierra al terminar.", "estado-neutro");
    }

    /// <summary>
    /// Mientras se levanta, mira el panel cada tres segundos para saber cuándo están todos arriba:
    /// es lo que hace que el botón pase de «Cancelar» a «Cerrar».
    ///
    /// <para>
    /// Va por su cuenta y no colgado de <see cref="Revisar"/> porque son dos cosas de costo muy
    /// distinto: esto es un GET a localhost, y la revisión levanta un <c>docker ps</c>, un
    /// <c>netsh</c> y los user-secrets.
    /// </para>
    /// </summary>
    private void MirarElArranque()
    {
        if (_miraElArranque is not null) return;

        _miraElArranque = new CancellationTokenSource();
        var corte = _miraElArranque.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                using var reloj = new PeriodicTimer(TimeSpan.FromSeconds(3));
                var desde = DateTime.Now;
                var vioElEntorno = false;
                while (await reloj.WaitForNextTickAsync(corte))
                {
                    var estado = await _entorno.ObtenerEstadoAsync(corte);
                    var todos = estado.Vivo && estado.Servicios.Count > 0 && estado.Listos == estado.Servicios.Count;

                    // El entorno se bajó (frenado desde la barra, consola de tye cerrada) o nunca llegó a arrancar
                    // (dev.ps1 falló antes de abrir tye): el botón vuelve a «Levantar». Mientras dev.ps1 prepara,
                    // todavía no hay proceso de tye, así que recién se da por bajado si se lo vio corriendo o si
                    // pasaron cinco minutos sin verlo.
                    var hayTye = estado.Vivo || LanzadorDeTye.HayTyeCorriendo();
                    vioElEntorno |= hayTye;
                    if (!hayTye && (vioElEntorno || DateTime.Now - desde > TimeSpan.FromMinutes(5)))
                    {
                        await InvokeAsync(async () =>
                        {
                            DejarDeMirarElArranque();
                            await Revisar();
                            StateHasChanged();
                        });
                        return;
                    }

                    if (todos == _todosArriba) continue;

                    _todosArriba = todos;
                    await InvokeAsync(StateHasChanged);
                }
            }
            catch (OperationCanceledException)
            {
                // Se apagó porque el levantado terminó, se canceló, o se cerró la pantalla.
            }
        }, corte);
    }

    private void DejarDeMirarElArranque()
    {
        _miraElArranque?.Cancel();
        _miraElArranque?.Dispose();
        _miraElArranque = null;
        _levantando = false;
        _todosArriba = false;
    }

    private void Informar(string texto, string clase) => Barra.Informar(texto, clase);

    public void Dispose()
    {
        Parar();
        DejarDeMirarElArranque();
        Barra.Limpiar();
    }
}
