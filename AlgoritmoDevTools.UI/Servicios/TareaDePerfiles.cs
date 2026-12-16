using System.Text;

using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

namespace AlgoritmoDevTools.UI.Servicios;

/// <summary>
/// Sigue la acción larga de dev.ps1 (db 30, db 31, db adopt) que corre desacoplada de DevTools: lee su log, calcula el
/// avance y avisa cuando termina. Es única para toda la aplicación, así la barra de estado la muestra desde cualquier
/// pantalla, y al abrir DevTools retoma la que haya quedado corriendo.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.Perfiles/README.referencia-tecnica-funcional-perfiles-de-desarrollo.md.</remarks>
public sealed class TareaDePerfiles : IDisposable
{
    /// <summary>Nombres de las acciones: identifican qué pantalla muestra la tarea (Migraciones o Perfiles).</summary>
    public const string AccionActualizar = "Actualizar la base";
    public const string AccionCrearBase = "Crear la base";
    public const string AccionPreparar = "Preparar la base";
    public const string AccionRestaurar = "Restaurar backup";

    private static readonly TimeSpan IntervaloDeSondeo = TimeSpan.FromMilliseconds(500);
    private readonly object _candado = new();
    private readonly StringBuilder _texto = new();
    private Timer? _sondeo;
    private long _posicion;
    private ErrorDeMigracion? _error;

    public TareaDePerfiles() => Reanudar();

    public event EventHandler? Cambio;

    /// <summary>Se dispara una sola vez, al detectar que la tarea terminó, con su código de salida.</summary>
    public event EventHandler<int>? Terminada;

    public EstadoDeEjecucion? Estado { get; private set; }

    public int? Codigo { get; private set; }

    public ProgresoDeMigracion? Progreso { get; private set; }

    public bool Corriendo => Estado is not null && Codigo is null;

    public string Texto
    {
        get
        {
            lock (_candado)
            {
                return _texto.ToString();
            }
        }
    }

    /// <summary>Texto corto para la barra de estado mientras corre.</summary>
    public string? Resumen => Corriendo
        ? $"{Estado!.Accion}: {Progreso?.TextoCorto ?? "iniciando"}{(PausaPedida ? " · se pausa al terminar el dominio" : string.Empty)}"
        : null;

    /// <summary>Se pidió pausar: el 31 se corta cuando arranque el dominio siguiente, así ninguno queda a medias.</summary>
    public bool PausaPedida { get; private set; }

    /// <summary>Se cortó por una pausa, entre dos dominios. Se reanuda con -FromDomain desde <see cref="DominioQueFallo"/>.</summary>
    public bool Pausada { get; private set; }

    /// <summary>Se cortó con Frenar, en el medio de un dominio. También se reanuda desde ese dominio.</summary>
    public bool Frenada { get; private set; }

    /// <summary>Terminó porque el usuario la cortó (pausa o frenar), no por un error.</summary>
    public bool Detenida => Pausada || Frenada;

    private int _pasoAlPedirPausa;

    /// <summary>
    /// Detener entre dominios sólo tiene sentido en un 31 que se puede retomar, que todavía no llegó a los objetos
    /// finales y al que le queda un dominio después del actual (en el último, o con -Domain, no hay dónde cortar).
    /// </summary>
    public bool PuedePausar => Corriendo && !PausaPedida && Estado?.Accion == AccionActualizar
        && Progreso?.Fase != LectorDeProgreso.FaseFinal && !EnElUltimoDominio && AccionesDePerfil.SoportaRetomar();

    /// <summary>El dominio en curso es el último de la corrida: no queda un "siguiente" donde cortar.</summary>
    public bool EnElUltimoDominio => Progreso is { Dominio: not null, Total: { } total } p && p.Paso >= total;

    public bool PuedeFrenar => Corriendo && Estado is { } estado && EjecucionDesacoplada.PuedeDetener(estado);

    /// <summary>Pide pausar: el corte se hace en <see cref="Sondear"/> cuando el log marca el dominio siguiente.</summary>
    public void PedirPausa()
    {
        if (!PuedePausar)
        {
            return;
        }
        PausaPedida = true;
        _pasoAlPedirPausa = Progreso?.Paso ?? Estado?.Previos ?? 0;
        Cambio?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Corta ya. Lo que EF estaba aplicando se revierte con su transacción; se reanuda desde ese dominio.</summary>
    public void Frenar()
    {
        if (PuedeFrenar && Estado is { } estado)
        {
            Frenada = true;
            EjecucionDesacoplada.Detener(estado);
        }
    }

    /// <summary>Avance de 0 a 100 para la barra de progreso; null mientras corre sin total conocido (adopt).</summary>
    public int? Porcentaje => Codigo == 0 ? 100 : Progreso?.Porcentaje ?? (Estado?.Total is > 0 ? 0 : null);

    /// <summary>Si la migración tiene una acción de migraciones (31 o 30), que se muestra en Migraciones.</summary>
    public bool EsDeMigraciones => Estado?.Accion is AccionActualizar or AccionCrearBase;

    /// <summary>Código del dominio en curso cuando la tarea falló: desde ahí se puede retomar el 31.</summary>
    public string? DominioQueFallo => Codigo is not null and not 0 ? Progreso?.Codigo : null;

    /// <summary>Por qué falló la tarea, leído de su log; null mientras corre o si terminó bien.</summary>
    public ErrorDeMigracion? Error => Codigo is not null and not 0 ? _error ??= LectorDeProgreso.InterpretarError(Texto.Split('\n')) : null;

    /// <summary>Se puede retomar el 31 que falló desde el dominio donde se cortó (dev.ps1 db 31 -FromDomain).</summary>
    public bool PuedeRetomar => HayQueRetomar && AccionesDePerfil.SoportaRetomar();

    /// <summary>
    /// Un 31 falló en un dominio conocido: el botón Retomar se muestra siempre, y se deshabilita si el dev.ps1 del
    /// checkout todavía no acepta -FromDomain (<see cref="PuedeRetomar"/>).
    /// </summary>
    public bool HayQueRetomar => !Corriendo && Estado?.Accion == AccionActualizar && DominioQueFallo is not null;

    /// <summary>Cuántos pasos recorre la migración según el catálogo: todos, los de un dominio o desde un dominio.</summary>
    public static int? PasosDeMigracion(IReadOnlyList<ContextoDeMigracion>? migraciones, string? dominio, string? desdeDominio)
    {
        if (migraciones is null)
        {
            return null;
        }
        if (!string.IsNullOrWhiteSpace(dominio))
        {
            return migraciones.Count(m => m.Codigo.Equals(dominio, StringComparison.OrdinalIgnoreCase));
        }
        var desde = string.IsNullOrWhiteSpace(desdeDominio)
            ? 0
            : migraciones.ToList().FindIndex(m => m.Codigo.Equals(desdeDominio, StringComparison.OrdinalIgnoreCase));
        return migraciones.Count - Math.Max(desde, 0);
    }

    /// <summary>Pasos de "Sólo faltantes": la suma de los contextos de cada dominio, como si fueran un -Domain por vez.</summary>
    public static int? PasosDeMigracion(IReadOnlyList<ContextoDeMigracion>? migraciones, IReadOnlyList<string> dominios) =>
        migraciones is null ? null : dominios.Sum(d => PasosDeMigracion(migraciones, d, null) ?? 0);

    /// <summary>Inicia una tarea nueva. Devuelve false si ya hay una corriendo.</summary>
    /// <param name="previos">Pasos ya hechos (al retomar): el avance arranca desde ahí y no desde cero.</param>
    /// <param name="lanzar">Otro lanzamiento en lugar de dev.ps1 (la restauración): recibe el log y devuelve el PID.</param>
    public bool Iniciar(string accion, string perfil, IReadOnlyList<string> argumentos, int? total, int previos = 0,
        Func<string, int>? lanzar = null)
    {
        if (Corriendo)
        {
            return false;
        }
        EjecucionDesacoplada.Descartar();
        lock (_candado)
        {
            _texto.Clear();
        }
        _posicion = 0;
        _error = null;
        Codigo = null;
        Progreso = null;
        PausaPedida = false;
        Pausada = false;
        Frenada = false;
        Estado = EjecucionDesacoplada.Iniciar(accion, perfil, argumentos, total, previos, lanzar);
        Programar();
        Cambio?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Olvida la tarea terminada (su log queda en disco). No hace nada si sigue corriendo.</summary>
    public void Olvidar()
    {
        if (!Corriendo && Estado is not null)
        {
            EjecucionDesacoplada.Descartar();
            Estado = null;
            Codigo = null;
            Progreso = null;
            Cambio?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose() => _sondeo?.Dispose();

    // Al arrancar DevTools: si quedó una tarea registrada, se relee su log desde el principio y se sigue sondeando.
    private void Reanudar()
    {
        Estado = EjecucionDesacoplada.Actual();
        if (Estado is not null)
        {
            Sondear(notificarFin: false);
            if (Codigo is null)
            {
                Programar();
            }
        }
    }

    private void Programar()
    {
        _sondeo?.Dispose();
        _sondeo = new Timer(_ => Sondear(notificarFin: true), null, IntervaloDeSondeo, IntervaloDeSondeo);
    }

    private void Sondear(bool notificarFin)
    {
        if (Estado is not { } estado)
        {
            return;
        }
        // El código se lee antes que el log: si ya terminó, la última lectura trae todo lo que escribió.
        var codigo = EjecucionDesacoplada.CodigoDeSalida(estado);
        var nuevo = EjecucionDesacoplada.LeerDesde(estado, ref _posicion);
        if (nuevo.Length > 0)
        {
            lock (_candado)
            {
                _texto.Append(nuevo);
            }
            Progreso = estado.Accion == AccionRestaurar
                ? LectorDeProgreso.InterpretarRestauracion(Texto.Split('\n'))
                : LectorDeProgreso.Interpretar(Texto.Split('\n'), estado.Total, estado.Previos);
            // Pausa pedida y ya arrancó el dominio siguiente: el anterior terminó entero, se corta acá y se reanuda
            // desde éste. Si en cambio llegó a los objetos finales, ya no hay dominio siguiente y se deja terminar.
            if (PausaPedida && codigo is null && Progreso is { Dominio: not null } enCurso && enCurso.Paso > _pasoAlPedirPausa)
            {
                Pausada = true;
                EjecucionDesacoplada.Detener(estado);
                codigo = EjecucionDesacoplada.CodigoDeSalida(estado);
            }
        }
        if (codigo is { } fin)
        {
            Codigo = fin;
            _sondeo?.Dispose();
            _sondeo = null;
            if (notificarFin)
            {
                Terminada?.Invoke(this, fin);
            }
        }
        if (nuevo.Length > 0 || codigo is not null)
        {
            Cambio?.Invoke(this, EventArgs.Empty);
        }
    }
}
