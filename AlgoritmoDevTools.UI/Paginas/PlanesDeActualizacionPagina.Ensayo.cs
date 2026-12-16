using System.Text.Json;
using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Actualizaciones;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace AlgoritmoDevTools.UI.Paginas;

public partial class PlanesDeActualizacionPagina
{
    private enum Seccion { Plan, Ensayo, Preparacion }

    private static readonly (string Id, string Etiqueta)[] Catalogos =
        [("authorization", "Catálogo de autorización"), ("roles", "Roles iniciales"), ("resources", "Catálogo de recursos")];
    private static readonly (string Id, string Etiqueta)[] CatalogosDelSalto =
        [.. Catalogos, ("roleGrants", "Permisos de funciones nuevas")];
    private sealed record CopiaDeReferencia(string Plan, string HuellaPlan, string Perfil, string Servidor,
        string? CatalogoSolicitado, ConexionDeReferencia Origen, string VersionOrigen)
    {
        public string Destino => CatalogoSolicitado ?? Origen.Database;
    }

    private Seccion _seccion;
    private CopiaDeReferencia? _confirmacionCopia;
    private string? _ultimaCopiaAplicada;
    private (bool Ok, string Mensaje)? _resultadoCopia;
    private bool CopiaEnCurso => _desacoplada?.Accion == PlanesDeActualizacionService.AccionTraerReferencia;
    private EstadoDeConsolidacion? _estadoEntrega;
    private string _versionConsulta = "";
    private string? _raizAtendida;
    private string? _draftGuardado;
    private bool _prepararActualizador = true, _prepararInstalador = true, _reemplazarSqlInstalacion;
    private bool _guardadoSinReescribir;
    private bool _referenciaCambioAlComparar;
    private string? _errorEstado, _sqlDelCheckout, _sqlDeInstalacion, _tokenPasos, _tokenCatalogos, _pasoVisto, _sqlPaso, _huellaDelPlan;
    private bool _consultandoContexto, _reemplazarSql, _pasosModificados, _catalogosModificados, _exclusionesModificadas;
    private List<PasoSqlGeneral> _pasosSql = [];
    private Dictionary<string, bool> _catalogosDelSalto = [];
    private HashSet<string> _exclusionesInstalacion = [];
    [Inject] private IJSRuntime Js { get; set; } = default!;
    private DotNetObjectReference<PlanesDeActualizacionPagina>? _alVolver;
    private string? _idAlVolver;

    private bool Editable => _estadoEntrega?.Publication.Status == "unpublished" && _checkout?.Rama.Length > 0;
    private bool Publicada => _estadoEntrega?.Publication.Status == "published";
    private bool HayCambios => _ediciones.Count != 0 || _pasosModificados || _catalogosModificados;
    private string? CommitDestino => _estadoEntrega?.TargetCommit
        ?? (_checkout?.Version == _versionDestino ? _checkout?.Commit : _tags.FirstOrDefault(tag => tag.Version == _versionDestino)?.Commit)
        ?? (_actaInstalacion?.Version == _versionDestino ? _actaInstalacion?.Commit : null);
    private string? RutaPlanOficial => _estadoEntrega?.Plan;
    private string? CommitParaPlan => _estadoEntrega?.TargetCommit ?? _checkout?.Commit;
    private bool OtroCommitDisponible => _checkout is { } actual && actual.Version == _versionDestino
        && _estadoEntrega?.PuedeRegenerarConCheckout(actual) == true;
    private bool ActaVigente => _actaInstalacion is { } acta && acta.Version == _versionDestino
        && (acta.SourceMode != "consolidation" || string.Equals(acta.Commit, _checkout?.Commit, StringComparison.OrdinalIgnoreCase));
    private bool PuedeUsarSqlActual => !Ocupado && Editable && !HayCambios
        && _estadoEntrega is { Sha256: not null } && File.Exists(RutaPlanOficial);
    private bool CoincideSqlDelPlanConCheckout => _estadoEntrega?.Sha256 is { } huella
        && string.Equals(huella, _sql?.Sha256, StringComparison.OrdinalIgnoreCase);
    private bool RequiereConfirmarReemplazo => _estadoEntrega?.SqlEditado == true && !CoincideSqlDelPlanConCheckout;
    private bool ReferenciaCambio => _referenciaCambioAlComparar
        || (_estadoEntrega is { PlanSha256: { } plan, Trial: { PlanSha256: { } ensayado, Result: { } resultado } }
            && string.Equals(plan, ensayado, StringComparison.OrdinalIgnoreCase)
            && (resultado.ErrorCode == "reference-changed" || resultado.Message == "La huella del origen ya no coincide con el plan."));
    private bool SqlDeUnPlanAnterior => _estadoEntrega is { Sha256: not null, PlanSha256: { } plan, GeneratedPlanSha256: { } generado }
        && !string.Equals(plan, generado, StringComparison.OrdinalIgnoreCase);
    private bool PuedeVolverAComparar => !Ocupado && Editable && _planVersionable && !HayCambios && _huellaDelPlan is not null
        && _estadoEntrega is { Source.Commit: not null, TargetCommit: not null };
    private string ExclusionInstalacion => _exclusionesInstalacion.Count == 0 ? "none"
        : string.Join(",", Catalogos.Select(item => item.Id).Where(_exclusionesInstalacion.Contains));

    private Task CambiarVersion() => ConsultarContexto(iniciar: false, autenticarGit: true);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        _alVolver = DotNetObjectReference.Create(this);
        try { _idAlVolver = await Js.InvokeAsync<string>("algPlanesDeActualizacion.alVolver", _alVolver); }
        catch (JSException) { _alVolver.Dispose(); _alVolver = null; }
    }

    [JSInvokable]
    public Task VolverAConsolidacion() => InvokeAsync(async () =>
    {
        if (_vida.IsCancellationRequested || Ocupado || _seccion != Seccion.Ensayo) return;
        if (HayCambios) await ActualizarEntrega();
        else await ConsultarContexto(iniciar: false);
        if (!_vida.IsCancellationRequested) StateHasChanged();
    });

    private async ValueTask LiberarSeguimientoDeVentana()
    {
        try
        {
            if (_idAlVolver is not null) await Js.InvokeVoidAsync("algPlanesDeActualizacion.quitar", _idAlVolver);
        }
        catch (JSException) { }
        finally { _alVolver?.Dispose(); }
    }

    private async Task ConsultarContexto(bool iniciar, bool autenticarGit = false)
    {
        if (Ocupado || HayCambios) return;
        _consultandoContexto = true;
        _errorEstado = null;
        var ramaAnterior = _checkout?.Rama;
        var commitAnterior = _checkout?.Commit;
        var versionAnterior = _versionDestino;
        var raiz = RutasDeTrabajo.AlgoritmoCore;
        var cambioDeRaiz = !string.Equals(_raizAtendida, raiz, StringComparison.OrdinalIgnoreCase);
        try
        {
            await ActualizarCheckout();
            if (_checkout is null || !RaizActual(raiz)) return;
            var version = iniciar || cambioDeRaiz || string.IsNullOrWhiteSpace(_versionConsulta) || ramaAnterior != _checkout.Rama
                ? PlanesDeActualizacionService.Seleccion(_checkout.Rama)?.Version ?? _checkout.Version
                : _versionConsulta.Trim();
            if (!Version.TryParse(version, out var numero) || numero.Major is < 1000 or > 9999
                || numero.Minor > 99 || numero.Build is < 0 or > 99 || numero.Revision >= 0 || numero.ToString() != version)
            {
                _errorEstado = "Ingresá una versión con el formato 2026.30.3.";
                return;
            }

            _versionDestino = _versionConsulta = version;
            if (version != versionAnterior || cambioDeRaiz || ramaAnterior != _checkout.Rama || commitAnterior != _checkout.Commit)
            {
                _estadoEntrega = null;
                _referenciaCambioAlComparar = false;
                _confirmacionCopia = null;
                _resultadoCopia = null;
                _rutaPlan = _tituloSalto = _detalle = _sqlDelCheckout = _sqlDeInstalacion = _rutaActa = _salidaInstalacion = null;
                _errorActa = null;
                _sql = _preparacion = null;
                _baseParaInstalacion = null;
                _errorAlIniciarBase = null;
                _actaInstalacion = null;
                _operaciones = [];
                _exclusionesInstalacion.Clear();
                _exclusionesModificadas = _reemplazarSql = false;
                _reemplazarSqlInstalacion = false;
                _conservarBaseSalto = _conservarBaseInstalacion = false;
                CerrarReinicio();
                _respaldoReinicio = null;
                CargarPasosDelPlan(new());
                _mostrarConfiguracion = true;
                _catalogoNuevo = _referencia = "";
                _raizAtendida = raiz;
                if (cambioDeRaiz) { _tags = []; _referencias = []; }
                var seleccion = PlanesDeActualizacionService.Seleccion(_checkout.Rama, version);
                var perfil = PerfilesDeDesarrolloSeleccionado;
                _perfilEnsayo = seleccion?.PerfilEnsayo ?? perfil;
                _referenciaDeEnsayo = seleccion?.ReferenciaDeEnsayo ?? "";
                _ultimaCopiaAplicada = seleccion?.UltimaCopiaAplicada;
                _ensayoIntegral = seleccion?.EnsayoIntegral ?? false;
                _validarConCopiaLocal = _ensayoIntegral && (seleccion?.ValidarConCopiaLocal ?? false);
                _perfilInstalacion = seleccion?.PerfilInstalacion ?? perfil;
                _prepararActualizador = seleccion?.PrepararActualizador ?? true;
                _prepararInstalador = seleccion?.PrepararInstalador ?? true;
                if (seleccion?.Acta is { } acta) CargarActa(acta);
            }
            CargarEntregas();
            await LeerEntrega(raiz, autenticarGit);
        }
        finally { _consultandoContexto = false; }

        if (_vida.IsCancellationRequested || !RaizActual(raiz)) return;
        var rutaActual = _rutaPlan ?? RutaPlanOficial;
        var huellaActual = PlanesDeActualizacionService.HuellaDeArchivo(rutaActual);
        if (rutaActual is not null && huellaActual is not null && (_rutaPlan is null || huellaActual != _huellaDelPlan))
        {
            await Ejecutar("Cargando el plan de la versión", ["db", "review-upgrade", "-Plan", rutaActual], MostrarPlan);
        }
        else if (huellaActual is null) { _sql = null; _planVersionable = false; }
        if (_seccion == Seccion.Plan && _referencias.Length == 0 && !Publicada)
            await CargarReferencias();
        GuardarContexto();
    }

    private static string PerfilesDeDesarrolloSeleccionado =>
        AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles.PerfilesService.Shared.Activo?.Nombre ?? "";

    private static bool RaizActual(string raiz) => string.Equals(raiz, RutasDeTrabajo.AlgoritmoCore, StringComparison.OrdinalIgnoreCase);

    private static DateTime? LeerFechaDeModificacion(string ruta)
    {
        var archivo = new FileInfo(ruta);
        return archivo.Exists ? archivo.LastWriteTime : null;
    }

    private async Task ActualizarEntrega()
    {
        if (Ocupado || _checkout is null || string.IsNullOrEmpty(_versionDestino) || _vida.IsCancellationRequested) return;
        _consultandoContexto = true;
        try { await LeerEntrega(RutasDeTrabajo.AlgoritmoCore); }
        finally { _consultandoContexto = false; }
    }

    private async Task LeerEntrega(string raiz, bool autenticarGit = false)
    {
        var version = _versionDestino;
        var rama = _checkout?.Rama;
        _errorEstado = null;
        var consola = new System.Text.StringBuilder();
        try
        {
            var (codigo, estado) = await _comandos.ConsultarEntrega(version, linea => consola.AppendLine(linea), _vida.Token, autenticarGit);
            if (_vida.IsCancellationRequested || !RaizActual(raiz) || version != _versionDestino || rama != _checkout?.Rama) return;
            if (codigo != 0 || estado?.Publication is null || estado.Installation is null)
            {
                _estadoEntrega = null;
                _errorEstado = consola.Length > 0 ? consola.ToString().Trim() : "Core no devolvió el estado de la entrega.";
                return;
            }
            if (estado.Version != version || estado.Branch != rama)
            {
                _estadoEntrega = null;
                _errorEstado = "El checkout cambió. Volvé a cargar la versión.";
                return;
            }
            // El refresco silencioso puede descubrir un tag. Si Git necesita interacción,
            // las escrituras vuelven a comprobar la publicación con autenticación habilitada.
            if (!autenticarGit && estado.Publication.Status == "unknown" && _estadoEntrega?.Publication is { Status: "unpublished" } confirmada)
            {
                _errorEstado = "No se pudo volver a verificar el remoto en segundo plano. Core volverá a verificarlo antes de escribir.";
                estado = estado with { Publication = confirmada };
            }
            if (!string.Equals(_estadoEntrega?.Sha256, estado.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                _sqlDelCheckout = null;
                _reemplazarSql = false;
                if (!string.Equals(_sql?.Sha256, estado.Sha256, StringComparison.OrdinalIgnoreCase))
                    _draftGuardado = null;
            }
            if (!string.Equals(_estadoEntrega?.Installation.Sha256, estado.Installation.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                _sqlDeInstalacion = null;
                _reemplazarSqlInstalacion = false;
            }
            var nuevoReinicio = _estadoEntrega?.ResetAt != estado.ResetAt;
            _estadoEntrega = estado;
            if (nuevoReinicio)
            {
                LimpiarPreparacionSql();
                CargarEntregas();
            }
            if (!_exclusionesModificadas)
                _exclusionesInstalacion = (estado.Installation.ExcludeCatalogs ?? "none")
                    .Split(',').Where(id => Catalogos.Any(catalogo => catalogo.Id == id)).ToHashSet();
        }
        catch (OperationCanceledException) when (_vida.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _estadoEntrega = null;
            _errorEstado = ex.Message;
        }
    }

    private void GuardarContexto()
    {
        if (_checkout is null || string.IsNullOrEmpty(_versionDestino) || !RaizActual(_raizAtendida ?? "")) return;
        try { PlanesDeActualizacionService.GuardarSeleccion(new(_checkout.Rama, _versionDestino, _rutaActa, _perfilInstalacion, _perfilEnsayo,
            _prepararActualizador, _prepararInstalador, _referenciaDeEnsayo, _ensayoIntegral, _ultimaCopiaAplicada, _validarConCopiaLocal)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Barra.Informar("No se pudo guardar la selección de la versión.", "estado-advertencia");
        }
    }

    private async Task MostrarPreparacion()
    {
        _seccion = Seccion.Preparacion;
        var checkoutDeLaVersion = _checkout?.Version == _versionDestino;
        if (checkoutDeLaVersion) _tag = OrigenCheckout;
        else if (_tags.FirstOrDefault(item => item.Version == _versionDestino) is { } tag) _tag = tag.Ref;
        if (_tags.Length == 0)
        {
            await ConsultarTags(sinInteraccion: true);
            if (!checkoutDeLaVersion && _tags.FirstOrDefault(item => item.Version == _versionDestino) is { } publicado)
                _tag = publicado.Ref;
        }
        if (_perfilSello.Length == 0 && ServidorBuilding is null) await ConsultarServidorBuilding();
    }

    private async Task MostrarRevision()
    {
        _seccion = Seccion.Plan;
        if (_rutaPlan is null && RutaPlanOficial is { } plan && File.Exists(plan))
            await Ejecutar("Cargando el plan de la versión", ["db", "review-upgrade", "-Plan", plan], MostrarPlan);
        if (_referencias.Length == 0 && !Publicada) await CargarReferencias();
    }

    private void MostrarEnsayo() => _seccion = Seccion.Ensayo;

    private async Task<bool> VerificarCheckoutAntesDeEscribir()
    {
        if (Ocupado || _checkout is null || _vida.IsCancellationRequested) return false;
        _consultandoContexto = true;
        try
        {
            if (RaizActual(_raizAtendida ?? "") && await PlanesDeActualizacionService.LeerCheckout(_vida.Token) == _checkout)
                return true;
            _errorEstado = "El checkout cambió. Volvé a cargar la versión antes de continuar.";
            _estadoEntrega = null;
        }
        catch (OperationCanceledException) when (_vida.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _errorEstado = "No se pudo confirmar la rama y el commit del checkout.";
        }
        finally { _consultandoContexto = false; }
        return false;
    }

    private async Task VerSqlDelCheckout()
    {
        if (Ocupado || _estadoEntrega is not { Sha256: not null } estado) return;
        _sqlDelCheckout = await LeerSql(estado.Path);
    }

    private async Task VerSqlDeInstalacion()
    {
        if (Ocupado || _estadoEntrega?.Installation is not { Sha256: not null } estado) return;
        _sqlDeInstalacion = await LeerSql(estado.Path);
    }

    private async Task VerPaso(PasoSqlGeneral paso)
    {
        if (Ocupado) return;
        _pasoVisto = paso.Path;
        _sqlPaso = await LeerSql(Path.Combine(RutasDeTrabajo.AlgoritmoCore, paso.Path));
    }

    private async Task<string?> LeerSql(string ruta)
    {
        try { return await File.ReadAllTextAsync(ruta, _vida.Token); }
        catch (OperationCanceledException) when (_vida.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Barra.Informar("No se pudo leer el archivo SQL.", "estado-error");
            return null;
        }
    }

    private CopiaDeReferencia? CopiaSolicitada()
    {
        if (!MostrarReferenciaDeEnsayo || !PuedeUsarSqlActual ||
            _estadoEntrega is not { PlanSha256: { } huella, Source: { Endpoint: { } origen } source })
            return null;

        var perfil = Perfiles.FirstOrDefault(p => p.Nombre == _perfilEnsayo);
        if (perfil?.Servidor is not { } servidor || !PlanesDeActualizacionService.EsServidorDeReferenciaLocal(servidor))
            return null;

        var nombre = _referenciaDeEnsayo.Trim();
        return new(_estadoEntrega.Plan, huella, perfil.Nombre, servidor, nombre.Length == 0 ? null : nombre,
            origen, source.Version);
    }

    private void MostrarConfirmacionCopia()
    {
        _confirmacionCopia = CopiaSolicitada();
    }

    private void CerrarConfirmacionCopia()
    {
        _confirmacionCopia = null;
    }

    private async Task TraerReferencia()
    {
        if (_confirmacionCopia is not { } copia) return;
        _confirmacionCopia = null;
        if (copia != CopiaSolicitada())
        {
            _resultadoCopia = (false, "Cambió el plan, el perfil o el destino. Volvé a confirmar la copia.");
            return;
        }

        _resultadoCopia = null;
        var argumentos = PlanesDeActualizacionService.ArgumentosParaTraerReferencia(copia.Plan, copia.HuellaPlan,
            copia.Perfil, copia.Servidor, copia.CatalogoSolicitado);
        await IniciarDesacoplada(PlanesDeActualizacionService.AccionTraerReferencia, copia.Perfil, argumentos);
    }

    private async Task AplicarResultadoDeCopia(EstadoDeEjecucion estado, int codigo, ResultadoDeActualizacion? datos)
    {
        if (codigo == 0 && datos is { Ok: true, Database: { Length: > 0 } catalogo })
        {
            var log = Path.GetFileName(estado.Log);
            var yaAplicada = string.Equals(_ultimaCopiaAplicada, log, StringComparison.OrdinalIgnoreCase);
            var seleccionar = !yaAplicada && await SigueVigenteLaCopia(estado);
            if (_vida.IsCancellationRequested) return;
            if (seleccionar)
            {
                _perfilEnsayo = estado.Perfil;
                _referenciaDeEnsayo = catalogo;
                _ultimaCopiaAplicada = log;
                GuardarContexto();
            }

            var ubicacion = datos.Server is { Length: > 0 } servidor ? $"{servidor} / {catalogo}" : catalogo;
            var mensaje = seleccionar ? $"Referencia seleccionada para el ensayo · {ubicacion}"
                : yaAplicada ? $"Referencia copiada · {ubicacion}."
                : $"Referencia copiada · {ubicacion}. Se conservó la selección actual porque cambió el contexto del plan.";
            if (!string.IsNullOrWhiteSpace(datos.Message)) mensaje += $" {datos.Message}";
            _resultadoCopia = (true, mensaje);
        }
        else
        {
            _resultadoCopia = (false, datos?.Error ?? datos?.Message ??
                "La copia no devolvió un resultado correcto. Revisá la salida de dev.ps1.");
        }

        var (ok, resumen) = _resultadoCopia.Value;
        Barra.Informar(resumen, ok ? "estado-exito" : "estado-error");
    }

    private async Task<bool> SigueVigenteLaCopia(EstadoDeEjecucion estado)
    {
        if (_checkout is not { } esperado || !RaizActual(_raizAtendida ?? "") || _estadoEntrega is not { } entrega)
            return false;
        try
        {
            return await PlanesDeActualizacionService.LeerCheckout(_vida.Token) == esperado
                && RaizActual(_raizAtendida ?? "") && _estadoEntrega == entrega && _checkout == esperado
                && PlanesDeActualizacionService.HuellaDeArchivo(entrega.Plan) is { } huella
                && PlanesDeActualizacionService.CopiaDeReferenciaVigente(estado, _versionDestino, esperado.Rama,
                    esperado.Commit, entrega.Plan, huella);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private bool MostrarReferenciaDeEnsayo => !_ensayoIntegral || _validarConCopiaLocal;
    private bool PerfilDeEnsayoLocal => PlanesDeActualizacionService.EsServidorDeReferenciaLocal(
        Perfiles.FirstOrDefault(p => p.Nombre == _perfilEnsayo)?.Servidor);
    private string? NombreCopiaLocal => string.IsNullOrWhiteSpace(_referenciaDeEnsayo)
        ? _estadoEntrega?.Source?.Endpoint?.Database : _referenciaDeEnsayo.Trim();
    private bool PuedeEnsayarConSeleccion => PuedeUsarSqlActual &&
        (!_validarConCopiaLocal || (PerfilDeEnsayoLocal && !string.IsNullOrWhiteSpace(NombreCopiaLocal)));

    private Task EnsayarSqlDelCheckout()
    {
        if (!PuedeEnsayarConSeleccion) return Task.CompletedTask;
        var referencia = _validarConCopiaLocal ? NombreCopiaLocal : _ensayoIntegral ? null : _referenciaDeEnsayo;
        return EnsayarSqlDelCheckout(_agregarSaltoAGit, _estadoEntrega?.Sha256,
            _perfilEnsayo, referencia, _ensayoIntegral, _conservarBaseSalto);
    }

    private Task EnsayarSqlDelCheckout(bool agregarAGit, string? huella, string perfil, string? referencia, bool integral,
        bool conservarBase)
    {
        if (!PuedeUsarSqlActual || huella is null || _estadoEntrega is not { } estado) return Task.CompletedTask;
        var argumentos = PlanesDeActualizacionService.ArgumentosParaEnsayarSqlActual(estado.Plan, huella, perfil,
            agregarAGit, conservarBase, referencia, integral);
        return IniciarDesacoplada(PlanesDeActualizacionService.AccionEnsayar, perfil, argumentos);
    }

    private Task EnsayarPublicado(bool instalacion)
    {
        if (!Publicada || Ocupado) return Task.CompletedTask;
        var argumentos = new List<string> { "db", "test-published-delivery", "-Version", _versionDestino, "-Kind", instalacion ? "install" : "upgrade" };
        var perfil = instalacion ? _perfilInstalacion : _perfilEnsayo;
        if (perfil.Length > 0) argumentos.AddRange(["-Profile", perfil]);
        if (instalacion ? _conservarBaseInstalacion : _conservarBaseSalto) argumentos.Add("-KeepTrialDatabase");
        return IniciarDesacoplada(instalacion ? PlanesDeActualizacionService.AccionInstalar : PlanesDeActualizacionService.AccionEnsayar, perfil, argumentos);
    }

    private Task ReintentarSalto()
    {
        var ensayo = _estadoEntrega?.Trial;
        var huella = ensayo?.Sha256;
        var integral = ensayo?.Result.Scope != "independent";
        var argumentos = _salto.Ultimo is { PendienteDeGit: true, Datos.Sha256: { } huellaAnterior } ultimo
            && string.Equals(huella, huellaAnterior, StringComparison.OrdinalIgnoreCase)
            ? ultimo.Argumentos : null;
        if (argumentos is null)
        {
            var referenciaSeleccionada = integral
                ? _validarConCopiaLocal && PerfilDeEnsayoLocal ? NombreCopiaLocal : null
                : _referenciaDeEnsayo;
            if (integral && _validarConCopiaLocal && referenciaSeleccionada is null) return Task.CompletedTask;
            return EnsayarSqlDelCheckout(true, huella, _perfilEnsayo, referenciaSeleccionada, integral, false);
        }

        var perfil = PlanesDeActualizacionService.OpcionDeEnsayo(argumentos, "-Profile") ?? "";
        var referencia = PlanesDeActualizacionService.OpcionDeEnsayo(argumentos, "-TrialReference");
        return EnsayarSqlDelCheckout(true, huella, perfil, referencia, integral, false);
    }

    private void CargarPasosDelPlan(ResultadoDeActualizacion resultado)
    {
        _pasosSql = [.. resultado.DataSteps];
        _catalogosDelSalto = new(resultado.CatalogSteps);
        _tokenPasos = resultado.DataStepsToken;
        _tokenCatalogos = resultado.CatalogStepsToken;
        _pasoVisto = _sqlPaso = null;
        _pasosModificados = _catalogosModificados = false;
    }

    private bool CatalogoIncluidoEnSalto(string id) =>
        _catalogosDelSalto.GetValueOrDefault(id, id != "roleGrants" || _catalogosDelSalto.GetValueOrDefault("authorization", true));

    private void CambiarCatalogoDelSalto(string id, bool incluir)
    {
        _catalogosDelSalto[id] = incluir;
        _catalogosModificados = true;
        _sql = null;
    }

    private void CambiarCatalogoDeInstalacion(string id, bool incluir)
    {
        if (incluir) _exclusionesInstalacion.Remove(id);
        else _exclusionesInstalacion.Add(id);
        _exclusionesModificadas = ExclusionInstalacion != (_estadoEntrega?.Installation.ExcludeCatalogs ?? "none");
    }

    private async Task AgregarPaso(string fase)
    {
        var ruta = await ElegirArchivo("Elegí el SQL general del salto", "Archivos SQL|*.sql");
        if (ruta is null) return;
        _pasosSql.Add(new(ruta, fase));
        InvalidarPasos();
    }

    private void MoverPaso(int indice, int direccion)
    {
        var siguiente = indice + direccion;
        if (siguiente < 0 || siguiente >= _pasosSql.Count || _pasosSql[siguiente].Position != _pasosSql[indice].Position) return;
        (_pasosSql[indice], _pasosSql[siguiente]) = (_pasosSql[siguiente], _pasosSql[indice]);
        InvalidarPasos();
    }

    private void CambiarFase(int indice)
    {
        var paso = _pasosSql[indice];
        _pasosSql.RemoveAt(indice);
        _pasosSql.Add(paso with { Position = paso.Position == "before" ? "after" : "before" });
        InvalidarPasos();
    }

    private void QuitarPaso(int indice)
    {
        _pasosSql.RemoveAt(indice);
        InvalidarPasos();
    }

    private void InvalidarPasos()
    {
        _pasosModificados = true;
        _sql = null;
    }
}
