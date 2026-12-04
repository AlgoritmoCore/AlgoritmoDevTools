using System.Collections.Concurrent;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

/// <summary>Todo lo que necesita el intérprete para correr un caso: el caso, su camino, la pestaña y dónde dejar lo suyo.</summary>
public sealed class EjecucionDeCaso
{
    public required Caso Caso { get; init; }
    public required Camino Camino { get; init; }
    public required CatalogoDeCaminos Catalogo { get; init; }
    public required Actuador Actuador { get; init; }
    public required OpcionesDeLaApp App { get; init; }
    public required BaseLocal BaseLocal { get; init; }
    public required string Corrida { get; init; }

    /// <summary><c>Resultados\&lt;corrida&gt;\&lt;caso&gt;</c>: registro, capturas, notificaciones y descargas.</summary>
    public required string Carpeta { get; init; }

    public string PasoActual { get; private set; } = "abrir la app";

    /// <summary>Las descargas que llegaron mientras corría el caso, con su hora.</summary>
    public ConcurrentQueue<(string Archivo, DateTime Hora)> Descargas { get; } = new();

    public List<string> Notificaciones { get; } = [];

    /// <summary>Lo que AutoMapper informó al recargar la app con <c>esperar: arranque</c> (null si el caso no recargó).</summary>
    public IReadOnlyList<string>? MapeosDuplicados { get; set; }

    /// <summary>
    /// Se espera antes de cada paso: con el control manual tomado desde el panel en vivo, la tanda queda en pausa hasta
    /// que se suelte. Un paso que ya empezó (una espera, un reintento) sigue corriendo.
    /// </summary>
    public Func<CancellationToken, Task>? AntesDeCadaPaso { get; init; }

    /// <summary>
    /// Las marcas <c>hasta</c> que el caso pasó sin parar (no eran la pedida): los pasos de arriba de cada una anduvieron,
    /// así que en una sola pasada queda aprobado cada tramo hasta donde llegó.
    /// </summary>
    public List<string> TramosPasados { get; } = [];

    /// <summary>
    /// Seguir desde esta marca: la pestaña ya quedó ahí al correr el tramo anterior, así que los pasos de arriba no se
    /// vuelven a hacer (las marcas que atraviesa cuentan como pasadas). Null corre desde el principio.
    /// </summary>
    public string? Desde { get; init; }

    /// <summary>La corrida de <c>{corrida}</c> en las plantillas: al seguir un tramo es la del tramo que dejó la pestaña, así lo tipeado y lo verificado coinciden.</summary>
    public string? CorridaDelAmbito { get; init; }

    /// <summary>La marca <c>hasta</c> pedida, si el caso llegó a ella (null si terminó el camino o falló antes).</summary>
    public string? Alcanzado { get; internal set; }

    /// <summary>
    /// Con «Sólo repetibles»: el caso termina bien en la primera marca <c>graba</c> que encuentra, sin hacer lo que graba.
    /// </summary>
    public bool FrenarAntesDeGrabar { get; init; }

    /// <summary>El texto de la marca <c>graba</c> donde frenó el caso (null si no frenó en ninguna).</summary>
    public string? FrenoAntesDeGrabar { get; internal set; }

    /// <summary>
    /// Los defectos registrados en <c>Defectos\</c>: un paso con <c>siDefecto</c> usa su rodeo sólo si el defecto está
    /// registrado, sigue abierto y la falla del paso es la suya.
    /// </summary>
    public IReadOnlyList<Defecto> Defectos { get; init; } = [];

    /// <summary>Los rodeos que usó el caso, uno por paso: "DI-020 en «Elegir el Tipo Flete»".</summary>
    public List<string> Rodeos { get; } = [];

    /// <summary>Las carpetas de <c>.planes</c> del incidente del caso (<see cref="IncidenteDelCaso"/>), donde también se buscan los .sql.</summary>
    public IReadOnlyList<string> CarpetasDelIncidente { get; init; } = [];

    internal bool Saltando { get; set; }

    /// <summary>Los SQL del arranque ya corrieron, antes de abrir la app (<see cref="Interprete.SqlAlEmpezarAsync"/>).</summary>
    internal bool SqlAlEmpezarCorrido { get; set; }

    public event Action<string>? PasoCambiado;

    public void Paso(string nombre)
    {
        PasoActual = nombre;
        PasoCambiado?.Invoke(nombre);
    }
}

/// <summary>El caso llegó al tramo pedido en <c>hasta</c>: termina bien, sin seguir.</summary>
internal sealed class HastaAlcanzado(string tramo) : Exception($"Llegó hasta {tramo}.")
{
    public string Tramo { get; } = tramo;
}

/// <summary>Con «Sólo repetibles», el caso llegó a una marca <c>graba</c>: termina bien antes de grabar.</summary>
internal sealed class FrenoAntesDeGrabar(string queGraba) : Exception($"Frenó antes de grabar: {queGraba}.")
{
    public string QueGraba { get; } = queGraba;
}
