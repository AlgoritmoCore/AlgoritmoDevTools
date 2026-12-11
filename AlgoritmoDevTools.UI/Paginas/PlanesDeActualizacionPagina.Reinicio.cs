using AlgoritmoDevTools.Integrations.SoftCerealCore.Actualizaciones;

namespace AlgoritmoDevTools.UI.Paginas;

public partial class PlanesDeActualizacionPagina
{
    private bool _mostrarReinicio, _aplicandoReinicio;
    private bool _conservarPlanReinicio = true;
    private VistaDeReinicio? _vistaReinicio;
    private string? _errorReinicio, _respaldoReinicio;

    private bool PuedeConfirmarReinicio => Editable && !Ocupado && (_conservarPlanReinicio || !HayCambios)
        && _vistaReinicio is { Changes.Length: > 0 } vista && CoincideConElCheckout(vista);

    private bool CoincideConElCheckout(VistaDeReinicio vista) => vista.Version == _versionDestino
        && vista.Branch == _checkout?.Rama && vista.Head == _checkout?.Commit
        && vista.KeepPlan == _conservarPlanReinicio;

    private async Task AbrirReinicio()
    {
        if (!Editable || Ocupado) return;
        CerrarReinicio();
        _respaldoReinicio = null;
        _mostrarReinicio = true;
        await PrevisualizarReinicio();
    }

    private void CerrarReinicio()
    {
        _mostrarReinicio = false;
        _vistaReinicio = null;
        _errorReinicio = null;
        _conservarPlanReinicio = true;
    }

    private IReadOnlyList<string> ArgumentosDeReinicio(string? token = null)
    {
        List<string> args = ["db", "reset-preparation", "-Version", _versionDestino, "-InteractiveGit"];
        if (!_conservarPlanReinicio) args.Add("-DiscardPlan");
        if (token is not null) args.AddRange(["-ConfirmToken", token]);
        return args;
    }

    private async Task PrevisualizarReinicio()
    {
        if (!_mostrarReinicio || !Editable || Ocupado) return;
        _vistaReinicio = null;
        _errorReinicio = "No se pudo verificar qué archivos se verán afectados. Revisá la salida de dev.ps1.";
        await Ejecutar("Consultando los cambios del reinicio", ArgumentosDeReinicio(), datos =>
        {
            if (datos is { Ok: true, Reset: { } vista } && CoincideConElCheckout(vista))
            {
                _vistaReinicio = vista;
                _errorReinicio = null;
            }
            else
                _errorReinicio = datos.Error ?? "La vista previa no coincide con el checkout actual. Volvé a cargar la versión.";
        });
    }

    private async Task ConfirmarReinicio()
    {
        if (!PuedeConfirmarReinicio || _vistaReinicio is not { } vista || !await VerificarCheckoutAntesDeEscribir())
            return;
        VistaDeReinicio? aplicado = null;
        _vistaReinicio = null;
        _errorReinicio = "No se pudo confirmar el resultado del reinicio. Revisá la salida de dev.ps1.";
        _aplicandoReinicio = true;
        try
        {
            await Ejecutar("Reiniciando la preparación de la versión", ArgumentosDeReinicio(vista.Token), datos =>
            {
                if (datos is { Ok: true, Reset: { AppliedAt: not null } reinicio })
                    aplicado = reinicio;
                else if (datos.Error is not null)
                    _errorReinicio = datos.Error;
            }, interrumpible: false);
        }
        finally { _aplicandoReinicio = false; }

        if (aplicado?.AppliedAt is not { } aplicadoEn || _vida.IsCancellationRequested) return;
        CerrarReinicio();
        _respaldoReinicio = aplicado.Backup;
        LimpiarPreparacionSql();
        if (_estadoEntrega is not null) _estadoEntrega = _estadoEntrega with { ResetAt = aplicadoEn };
        CargarEntregas();
        if (aplicado.KeepPlan)
            await ActualizarEntrega();
        else
        {
            _rutaPlan = _tituloSalto = _detalle = _huellaDelPlan = null;
            _planVersionable = false;
            _operaciones = [];
            CargarPasosDelPlan(new());
            await ConsultarContexto(iniciar: false);
        }
    }

    private void LimpiarPreparacionSql()
    {
        _sql = null;
        _sqlDelCheckout = _sqlDeInstalacion = _draftGuardado = null;
        _reemplazarSql = _reemplazarSqlInstalacion = _guardadoSinReescribir = _exclusionesModificadas = false;
        _avance = ([], null);
        _vistaReinicio = null;
    }
}
