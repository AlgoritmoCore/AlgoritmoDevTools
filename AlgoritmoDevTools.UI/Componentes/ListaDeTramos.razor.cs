using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.UI.Servicios;
using Microsoft.AspNetCore.Components;

namespace AlgoritmoDevTools.UI.Componentes;

/// <summary>
/// Los tramos de un caso (las marcas <c>hasta</c> de su camino) con su estado, y correr hasta cada uno. El panel de detalle
/// lo usa con <see cref="ConAcciones"/>; la grilla de casos, sin ellas, en cada caso abierto.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public partial class ListaDeTramos : IDisposable
{
    [Inject] private ServicioDePruebas Servicio { get; set; } = default!;
    [Inject] private BarraDeEstado Barra { get; set; } = default!;

    /// <summary>El archivo del caso.</summary>
    [Parameter, EditorRequired]
    public required string Archivo { get; set; }

    /// <summary>Lo que se pide al correr: el nombre del caso.</summary>
    [Parameter, EditorRequired]
    public required string Pedido { get; set; }

    /// <summary>El caso no se puede correr (tiene un problema): los botones quedan deshabilitados.</summary>
    [Parameter]
    public bool Bloqueado { get; set; }

    /// <summary>«Correr todos los tramos» y «Correr lo repetible», arriba de la lista.</summary>
    [Parameter]
    public bool ConAcciones { get; set; }

    [Parameter]
    public bool Lento { get; set; }

    [Parameter]
    public bool Aislado { get; set; }

    /// <summary>
    /// Cambia (otra referencia) cuando la página vuelve a leer los casos: los tramos se vuelven a leer. La página pasa sus
    /// últimos resultados, que se rearman en cada lectura.
    /// </summary>
    [Parameter]
    public object? Version { get; set; }

    /// <summary>Al terminar una corrida de tramos: la página vuelve a leer los casos y los resultados.</summary>
    [Parameter]
    public EventCallback AlTerminar { get; set; }

    private IReadOnlyList<TramoDelCaso> _tramos = [];

    // La primera marca «graba» del camino del caso: «Correr lo repetible» frena ahí. Null sin marcas.
    private string? _primeraMarca;
    private TramoDelCaso? _confirmandoTramo;

    // Los "sql" del caso que alcanza el tramo a confirmar: la confirmación los lista con su tramo.
    private IReadOnlyList<SqlDeTramo> _sqlDelTramo = [];
    private bool _confirmandoTodos;

    // Lo pedido desde el clic hasta que termina la tanda: cubre el arranque, cuando todavía no hay tanda en curso.
    private TramoPedido? _tramoPedido;

    private string? _archivoLeido;
    private object? _versionLeida;

    protected override void OnInitialized() => Servicio.Cambio += AlCambio;

    protected override void OnParametersSet()
    {
        if (_archivoLeido != Archivo || !ReferenceEquals(_versionLeida, Version))
        {
            _archivoLeido = Archivo;
            _versionLeida = Version;
            Cargar();
        }
    }

    private void AlCambio() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => Servicio.Cambio -= AlCambio;

    private void Cargar()
    {
        _confirmandoTramo = null;
        _confirmandoTodos = false;
        try
        {
            _tramos = Servicio.TramosDelCaso(Archivo);
            _primeraMarca = Servicio.PrimeraMarcaDelCaso(Archivo);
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
            _sqlDelTramo = SqlHasta(tramo);
            _confirmandoTramo = tramo;
            return;
        }
        CorrerTramo(tramo);
    }

    private IReadOnlyList<SqlDeTramo> SqlHasta(TramoDelCaso tramo)
    {
        try
        {
            var caso = Caso.Leer(Archivo);
            return SqlDeTramo.Alcanzadas(caso.Sql, Servicio.Catalogo().Caminos.GetValueOrDefault(caso.Camino), tramo.Hasta);
        }
        catch (Exception)
        {
            return [];
        }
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
    /// Corre el caso hasta el tramo, sin tocar el <c>hasta</c> de su archivo. Con <paramref name="seguir"/>, si la pestaña
    /// quedó parada en una marca anterior de este caso, sigue desde ahí; «Correr todos» empieza siempre de cero.
    /// </summary>
    private void CorrerTramo(TramoDelCaso tramo, bool seguir = true, bool soloRepetibles = false)
    {
        _confirmandoTramo = null;
        _confirmandoTodos = false;
        var pedido = Pedido;
        var desde = seguir ? Servicio.DesdeDondeSigue(Archivo, tramo.Hasta) : null;
        var tramoPedido = new TramoPedido(tramo.Hasta, desde);
        var opciones = new OpcionesDeCorrida(Lento, Aislado, soloRepetibles, 1, tramoPedido);
        // Se queda en la lista de tramos: los que se vuelven a correr se blanquean y el spinner arranca en el primero.
        // Lo que pasa en el browser se ve en el panel en vivo.
        _tramoPedido = tramoPedido;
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
            await InvokeAsync(async () =>
            {
                _tramoPedido = null;
                await AlTerminar.InvokeAsync();
                Cargar();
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
        if (Servicio.Tanda is { Fin: null, Tramo: { } pedido, Casos: [var caso] } && MismoArchivo(caso.Archivo, Archivo))
        {
            return (pedido, caso);
        }
        return _tramoPedido is { } pedidoPropio ? (pedidoPropio, null) : null;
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
}
