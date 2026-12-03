using AlgoritmoDevTools.Tools.PruebasUI.Services;
using AlgoritmoDevTools.UI.Servicios;
using Microsoft.AspNetCore.Components;

namespace AlgoritmoDevTools.UI.Componentes;

/// <summary>Las credenciales del login automático de Pruebas de pantalla: se guardan cifradas con DPAPI.</summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public partial class CredencialesDePruebas
{
    [Inject] private ServicioDePruebas Pruebas { get; set; } = default!;
    [Inject] private BarraDeEstado Barra { get; set; } = default!;

    /// <summary>Avisa que se guardaron o borraron, para que la pantalla que lo contiene se redibuje.</summary>
    [Parameter] public EventCallback Cambiaron { get; set; }

    /// <summary>
    /// Lo que muestra el campo de la contraseña cuando hay una guardada: se ve como puntos y no es la contraseña, que no
    /// sale del servicio. Si queda así al guardar, se conserva la guardada.
    /// </summary>
    private const string ClaveGuardada = "\u0001guardada\u0001";

    private string _usuario = "";
    private string _clave = "";
    private string _grupo = "";

    private (bool Hay, bool Fallaron) Estado => Pruebas.EstadoDeCredenciales();

    protected override void OnInitialized() => MostrarGuardadas();

    private void MostrarGuardadas()
    {
        if (Pruebas.CredencialesGuardadas() is { } guardadas)
        {
            _usuario = guardadas.Usuario;
            _grupo = guardadas.GrupoEconomico;
            _clave = ClaveGuardada;
        }
    }

    /// <summary>Al entrar al campo los puntos se van: lo que se escriba es la contraseña nueva, sin el relleno adelante.</summary>
    private void AlEntrarALaClave()
    {
        if (_clave == ClaveGuardada)
        {
            _clave = "";
        }
    }

    /// <summary>Si se sale sin escribir nada, vuelven los puntos de la guardada.</summary>
    private void AlSalirDeLaClave()
    {
        if (_clave.Length == 0 && Estado.Hay)
        {
            _clave = ClaveGuardada;
        }
    }

    /// <summary>Las guarda cifradas; la contraseña vuelve a mostrarse como puntos, sin el texto real.</summary>
    private async Task Guardar()
    {
        Pruebas.GuardarCredenciales(new Credenciales(_usuario.Trim(), _clave == ClaveGuardada ? "" : _clave, _grupo.Trim()));
        MostrarGuardadas();
        Barra.Informar("Credenciales guardadas, cifradas con tu usuario de Windows.", "estado-exito");
        await Cambiaron.InvokeAsync();
    }

    private async Task Borrar()
    {
        Pruebas.BorrarCredenciales();
        _usuario = _clave = _grupo = "";
        Barra.Informar("Credenciales borradas.", "estado-neutro");
        await Cambiaron.InvokeAsync();
    }
}
