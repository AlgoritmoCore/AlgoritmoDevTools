using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>Cómo está un tramo de un caso al correrlo por tramos.</summary>
public enum EstadoDelTramo
{
    SinCorrer,
    Aprobado,
    Fallo,

    /// <summary>Pasó, pero después cambiaron sus pasos (o los bloques que usan): hay que volver a correrlo.</summary>
    Cambio,
}

/// <summary>
/// Un tramo de un caso: <paramref name="Hasta"/> es el nombre del <c>hasta</c> (null = el caso entero, hasta el final).
/// Se habilita cuando el anterior está aprobado. <paramref name="Ultimo"/> es la última corrida que llegó a él, dé lo que
/// dé; <paramref name="Aprobacion"/>, la última OK con sus pasos actuales (la que lo aprueba).
/// </summary>
public sealed record TramoDelCaso(int Numero, string? Hasta, bool Graba, EstadoDelTramo Estado, bool Habilitado, ResultadoDeTramo? Ultimo,
    ResultadoDeTramo? Aprobacion = null)
{
    /// <summary>Aprobado, pero una corrida posterior falló o se cortó en él: se avisa sin sacarle la aprobación.</summary>
    public bool FalloDespues => Aprobacion is not null && Ultimo is { Resultado: not "OK" } u && u.Fecha > Aprobacion.Fecha;
}

/// <summary>
/// La pestaña que quedó parada en la marca <see cref="Hasta"/> al correr un tramo, para que el tramo siguiente siga desde
/// ahí. <see cref="HuellaTramo"/> es la de los pasos hasta esa marca cuando quedó: si cambian, ya no se sigue.
/// </summary>
public sealed class TramoRetenido(string archivo, string hasta, string? huellaTramo, string corrida, DateTime fecha, Pestania pestania, NavegadorDePruebas navegador)
{
    public string Archivo { get; } = archivo;
    public string Hasta { get; } = hasta;
    public string? HuellaTramo { get; } = huellaTramo;

    /// <summary>La corrida con la que se resolvió <c>{corrida}</c>: el tramo que sigue la usa igual.</summary>
    public string Corrida { get; } = corrida;

    public DateTime Fecha { get; } = fecha;
    internal Pestania Pestania { get; } = pestania;
    internal NavegadorDePruebas Navegador { get; } = navegador;
}

public sealed partial class ServicioDePruebas
{
    private TramoRetenido? _retenido;

    /// <summary>La pestaña que dejó parada el último tramo corrido solo, o null.</summary>
    public TramoRetenido? Retenido => _retenido;

    /// <summary>
    /// Desde qué marca puede seguir el caso para llegar a <paramref name="hastaPedido"/> (null = el final) sin volver a
    /// empezar: la del tramo que dejó la pestaña, si es de este caso, está antes del pedido, sus pasos no cambiaron, se
    /// llega a ella sin entrar a un <c>si</c> o un <c>repetir</c> y la pestaña sigue abierta. Null corre desde el principio.
    /// </summary>
    public string? DesdeDondeSigue(string archivoDelCaso, string? hastaPedido)
    {
        var retenido = _retenido;
        if (retenido is null || !Path.GetFullPath(retenido.Archivo).Equals(Path.GetFullPath(archivoDelCaso), StringComparison.OrdinalIgnoreCase)
            || !retenido.Navegador.Vivo || !_pestanias.Contains(retenido.Pestania))
        {
            return null;
        }
        try
        {
            var caso = Caso.Leer(archivoDelCaso);
            var catalogo = Catalogo();
            if (!catalogo.Caminos.TryGetValue(caso.Camino, out var camino))
            {
                return null;
            }
            var orden = camino.TramosEnOrden;
            var desde = orden.FindIndex(t => t.Equals(retenido.Hasta, StringComparison.OrdinalIgnoreCase));
            var hasta = hastaPedido is null ? orden.Count : orden.FindIndex(t => t.Equals(hastaPedido, StringComparison.OrdinalIgnoreCase));
            return desde >= 0 && hasta > desde
                && Versiones.HuellaDelTramo(camino, catalogo, retenido.Hasta) == retenido.HuellaTramo
                && Interprete.SePuedeSeguirDesde(camino, catalogo, retenido.Hasta)
                ? retenido.Hasta : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Cierra la pestaña que dejó parada el último tramo, si hay una.</summary>
    public async Task SoltarTramoRetenidoAsync()
    {
        if (Interlocked.Exchange(ref _retenido, null) is not { } retenido)
        {
            return;
        }
        try
        {
            if (retenido.Navegador.Vivo)
            {
                await CerrarPestaniaAsync(retenido.Navegador, retenido.Pestania);
            }
        }
        catch (Exception)
        {
            // El browser se cerró en el medio.
        }
        Notificar();
    }

    /// <summary>
    /// Al empezar una tanda: la pestaña retenida si la tanda pidió seguir desde ella y todavía sirve. Si no, la cierra
    /// (una tanda nueva no la deja colgada) y, si se había pedido seguir, avisa que el caso corre desde el principio.
    /// </summary>
    private async Task<TramoRetenido?> TomarParaSeguirAsync(OpcionesDeCorrida opciones, Plan plan, NavegadorDePruebas navegador)
    {
        var pedido = opciones.Tramo?.Desde;
        var sirve = pedido is not null && plan.Pasos.Count == 1 && !opciones.Aislado && _retenido?.Navegador == navegador
            && pedido.Equals(DesdeDondeSigue(plan.Pasos[0].Archivo, opciones.Tramo!.Hasta), StringComparison.OrdinalIgnoreCase);
        if (sirve)
        {
            return Interlocked.Exchange(ref _retenido, null);
        }
        await SoltarTramoRetenidoAsync();
        if (pedido is not null)
        {
            Tanda!.Avisos.Add($"No se pudo seguir desde «{pedido}» (la pestaña se cerró o cambiaron los pasos de arriba): el caso corrió desde el principio.");
        }
        return null;
    }

    /// <summary>Después de un tramo corrido solo que llegó a su marca: la pestaña queda ahí para seguir. Devuelve si la retuvo.</summary>
    private bool Retener(Plan.Paso paso, OpcionesDeCorrida opciones, EjecucionDeCaso ejecucion, Pestania pestania, NavegadorDePruebas navegador, CatalogoDeCaminos catalogo)
    {
        if (opciones.Tramo is null || opciones.Aislado || Tanda!.Casos.Count != 1 || ejecucion.Alcanzado is not { } marca)
        {
            return false;
        }
        _retenido = new TramoRetenido(paso.Archivo, marca, Versiones.HuellaDelTramo(ejecucion.Camino, catalogo, marca),
            ejecucion.CorridaDelAmbito ?? ejecucion.Corrida, DateTime.Now, pestania, navegador);
        return true;
    }

    /// <summary>
    /// La primera marca <c>graba</c> del camino del caso, de punta a punta (sin mirar su <c>hasta</c>): donde frena
    /// «Correr lo repetible». Null si el camino no tiene marcas o el caso no se puede leer.
    /// </summary>
    public string? PrimeraMarcaDelCaso(string archivoDelCaso)
    {
        try
        {
            var caso = Caso.Leer(archivoDelCaso);
            var catalogo = Catalogo();
            return catalogo.Caminos.TryGetValue(caso.Camino, out var camino) ? ZonaQueGraba.PrimeraMarca(camino, catalogo, null) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Los tramos del camino del caso, en orden, más el caso entero al final, con lo que pasó la última vez que se corrió
    /// hasta cada uno. Un tramo queda aprobado si su última corrida dio OK y sus pasos no cambiaron desde entonces
    /// (<see cref="Versiones.HuellaDelTramo"/>). Vacío si el camino no tiene tramos o el caso no se puede leer.
    /// </summary>
    /// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
    public IReadOnlyList<TramoDelCaso> TramosDelCaso(string archivoDelCaso)
    {
        Caso caso;
        CatalogoDeCaminos catalogo;
        try
        {
            caso = Caso.Leer(archivoDelCaso);
            catalogo = Catalogo();
        }
        catch (Exception)
        {
            return [];
        }
        if (!catalogo.Caminos.TryGetValue(caso.Camino, out var camino) || camino.TramosEnOrden.Count == 0)
        {
            return [];
        }

        var historia = _repositorio.HistoriaPorTramo(caso.Nombre);
        var tramos = new List<TramoDelCaso>();
        var anteriorAprobado = true;
        foreach (var hasta in camino.TramosEnOrden.Cast<string?>().Append(null))
        {
            // Una falla posterior no le saca la aprobación: puede ser del entorno (la app no arrancó, la sesión venció) y,
            // si no, se ve en la advertencia. Sólo la pierde si cambian sus pasos.
            var filas = historia.GetValueOrDefault(hasta ?? "") ?? [];
            var huella = Versiones.HuellaDelTramo(camino, catalogo, hasta);
            var ultimo = filas.FirstOrDefault();
            var aprobacion = filas.FirstOrDefault(f => f.Resultado == "OK" && f.HuellaTramo == huella);
            var estado = (aprobacion, ultimo) switch
            {
                ({ }, _) => EstadoDelTramo.Aprobado,
                (null, null) => EstadoDelTramo.SinCorrer,
                (null, { Resultado: "OK" }) => EstadoDelTramo.Cambio,
                _ => EstadoDelTramo.Fallo,
            };
            var graba = ZonaQueGraba.PuedeGrabar(camino, catalogo, hasta, caso.Repetible, porTramos: true, sql: caso.Sql);
            tramos.Add(new TramoDelCaso(tramos.Count + 1, hasta, graba, estado, anteriorAprobado, ultimo, aprobacion));
            anteriorAprobado = estado == EstadoDelTramo.Aprobado;
        }
        return tramos;
    }

    /// <summary>
    /// Lo que deja una corrida en cada tramo: OK cada marca que el caso pasó, el resultado de la corrida en su propio
    /// <c>hasta</c> (o en el caso entero) y, si no anduvo, la falla en el primer tramo que no llegó a pasar. Los tramos de
    /// más adelante quedan como estaban: esta corrida no dice nada de ellos.
    /// </summary>
    /// <param name="frenoAntesDeGrabar">
    /// Terminó bien en una marca <c>graba</c> («Sólo repetibles»), antes de su <c>hasta</c>: sólo aprueba las marcas que
    /// pasó, no su propio <c>hasta</c>, al que no llegó.
    /// </param>
    internal static List<ResultadoDeTramo> ResultadosDeTramos(Caso caso, Camino camino, CatalogoDeCaminos catalogo,
        IReadOnlyList<string> pasados, string resultado, string? paso, string? motivo, bool frenoAntesDeGrabar = false)
    {
        var fecha = DateTime.UtcNow;
        ResultadoDeTramo Fila(string? hasta, string r, string? p, string? m) =>
            new(hasta, r, Versiones.HuellaDelTramo(camino, catalogo, hasta), fecha, p, m, "");

        var filas = pasados.Select(t => Fila(t, "OK", null, null)).ToList();
        if (resultado != "OK")
        {
            var fin = caso.Hasta is { } propio ? camino.TramosEnOrden.FindIndex(t => t.Equals(propio, StringComparison.OrdinalIgnoreCase)) : camino.TramosEnOrden.Count;
            var siguiente = camino.TramosEnOrden.Take(fin < 0 ? camino.TramosEnOrden.Count : fin)
                .FirstOrDefault(t => !pasados.Contains(t, StringComparer.OrdinalIgnoreCase));
            if (siguiente is not null)
            {
                filas.Add(Fila(siguiente, resultado, paso, motivo));
            }
        }
        if (!(resultado == "OK" && frenoAntesDeGrabar))
        {
            filas.Add(Fila(caso.Hasta, resultado, paso, motivo));
        }
        return filas;
    }
}
