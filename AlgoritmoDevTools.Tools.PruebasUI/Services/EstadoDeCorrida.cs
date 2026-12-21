namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>Qué está haciendo la herramienta: una sola cosa a la vez (correr, login o grabar).</summary>
public enum Actividad
{
    Libre,

    /// <summary>La tanda levanta el back o el front que no corren, antes de abrir el browser (<see cref="PreparadorDelEntorno"/>).</summary>
    PreparandoElEntorno,
    Arrancando,
    Corriendo,
    EsperandoLogin,
    Login,
    Grabando,
}

/// <summary>
/// Opciones de una tanda: modo lento, aislado, sólo repetibles y cuántas pestañas en paralelo. Con <paramref name="Tramo"/>
/// los casos corren hasta ese tramo en lugar del <c>hasta</c> de su archivo (correr por tramos). <paramref name="Excluidos"/>
/// son archivos de caso que la tanda deja afuera aunque el pedido los incluya (los destildados de la carpeta).
/// </summary>
public sealed record OpcionesDeCorrida(bool Lento = false, bool Aislado = false, bool SoloRepetibles = false, int Paralelo = 1, TramoPedido? Tramo = null, IReadOnlySet<string>? Excluidos = null);

/// <summary>
/// Hasta dónde corre el caso al correrlo por tramos: <paramref name="Hasta"/> null es el caso entero (sin <c>hasta</c>).
/// Con <paramref name="Desde"/> sigue en la pestaña que dejó parada el tramo anterior en esa marca, sin rehacer lo de arriba.
/// </summary>
public sealed record TramoPedido(string? Hasta, string? Desde = null);

/// <summary>Un caso de la tanda en curso, como lo muestra la pantalla.</summary>
public sealed class CasoEnCurso
{
    public required string Nombre { get; init; }
    public required string Archivo { get; init; }
    public required string Carpeta { get; init; }
    public int Ola { get; init; }
    public bool Graba { get; init; }

    /// <summary>esperando · corriendo · OK · FALLO · DEFECTO (la falla de un defecto registrado y abierto) · CORTADO.</summary>
    public string Estado { get; set; } = "esperando";
    public string? Paso { get; set; }
    public string? Motivo { get; set; }
    public string? DesdeElUltimoOk { get; set; }
    public List<string> Alertas { get; } = [];
    public double Segundos { get; set; }
    public int? Pestania { get; set; }

    /// <summary>Las marcas <c>hasta</c> que ya pasó en esta corrida, copiadas en cada paso (la pantalla mueve el spinner de tramo con esto).</summary>
    public IReadOnlyList<string> TramosPasados { get; set; } = [];
}

/// <summary>La tanda que está corriendo (o la última que corrió), para la sección Corrida en vivo.</summary>
public sealed class TandaEnCurso
{
    public required string Corrida { get; init; }
    public required string Pedido { get; init; }
    public required List<CasoEnCurso> Casos { get; init; }

    /// <summary>El tramo pedido, si la tanda corre por tramos (para marcar en la pantalla cuál está corriendo).</summary>
    public TramoPedido? Tramo { get; init; }

    public List<string> Avisos { get; } = [];
    public DateTime Inicio { get; } = DateTime.Now;
    public DateTime? Fin { get; set; }
    public string? Codigo { get; set; }

    public int Ok => Casos.Count(c => c.Estado == "OK");
    public int Fallas => Casos.Count(c => c.Estado == "FALLO");

    /// <summary>Los que fallaron por un defecto registrado que sigue abierto: no son fallas nuevas.</summary>
    public int Defectos => Casos.Count(c => c.Estado == "DEFECTO");
}
