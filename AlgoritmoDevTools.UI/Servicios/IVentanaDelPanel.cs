namespace AlgoritmoDevTools.UI.Servicios;

/// <summary>Dónde se ve el panel en vivo de las pruebas de pantalla.</summary>
public enum EstadoDelPanel
{
    Incrustado,
    Separado,
    Oculto,
}

/// <summary>
/// El panel en vivo de Pruebas de pantalla: incrustado en la pantalla, separado en una ventana propia (que lo implementa
/// el Shell, porque abrir una ventana no lo puede hacer la interfaz HTML) u oculto. Cambiar de estado no toca la corrida:
/// el browser de pruebas no tiene ventana.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public interface IVentanaDelPanel
{
    EstadoDelPanel Estado { get; }

    event Action? Cambio;

    void Separar();

    void Acoplar();

    void Ocultar();
}
