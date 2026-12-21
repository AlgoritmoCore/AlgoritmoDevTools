using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Actualizaciones;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

namespace AlgoritmoDevTools.UI.Paginas;

public partial class PlanesDeActualizacionPagina
{
    private readonly PlanesDeActualizacionService _comandos = new();
    private readonly CancellationTokenSource _vida = new();
    private readonly StringBuilder _salida = new();
    private readonly Dictionary<string, EdicionDeOperacion> _ediciones = [];
    private TagPublicado[] _tags = [];
    private ReferenciaSql[] _referencias = [];
    private OperacionDelPlan[] _operaciones = [];
    private ResultadoDeActualizacion? _preparacion;
    private (EstadoDeEjecucion Estado, string? Catalogo, int? Codigo, ResultadoDeActualizacion? Datos)? _baseParaInstalacion;
    private string? _errorAlIniciarBase;
    private ResultadoDeActualizacion? _sql;
    private CommitDelCheckout? _checkout;
    private ActaDePreparacion? _actaInstalacion;
    private HistorialDeEnsayos _instalacion = new(null, null), _salto = new(null, null);
    private EstadoDeEjecucion? _desacoplada;
    private (EtapaDeEnsayo[] Etapas, DateTime? Actualizado) _avance = ([], null);
    private CancellationTokenSource? _ejecucion;
    private string? _errorTags, _errorInventario, _remoto;
    private string? _errorCheckout, _errorActa, _rutaActa, _salidaInstalacion;
    private string? _servidorBuilding, _perfilServidorBuilding;
    private string? _rutaPlan, _detalle, _tituloSalto;
    private bool _planVersionable;
    private bool _confirmarDestino, _evidencia, _dialogo, _comparando;
    private bool _mostrarConfiguracion = true;
    private bool _agregarSaltoAGit = true, _agregarInstalacionAGit = true;
    private bool _conservarBaseSalto, _conservarBaseInstalacion, _ensayoIntegral;
    private bool _validarConCopiaLocal;
    private string _referenciaDeEnsayo = "";
    private string AlcanceDeEnsayo
    {
        get => _validarConCopiaLocal ? "integral-local" : _ensayoIntegral ? "integral" : "independent";
        set
        {
            _ensayoIntegral = value is "integral" or "integral-local";
            _validarConCopiaLocal = value == "integral-local";
        }
    }
    private const string OrigenCheckout = "checkout";
    private string _perfilInstalacion = "";
    private string _tag = "", _catalogoNuevo = "", _perfilSello = "", _perfilOrigen = "", _perfilDestino = "",
        _perfilEnsayo = "", _referencia = "", _versionDestino = "", _catalogoOrigen = "", _catalogoDestino = "",
        _agrupar = "phase", _posicion = "after", _filtroDecision = "";

    private static IEnumerable<PerfilDeDesarrollo> Perfiles => PerfilesService.Shared.Perfiles()
        .Where(perfil => perfil.Estado == EstadoDelPerfil.Configurado);
    // Sin PowerShell 7 todo lo que corre dev.ps1 fallaría: queda bloqueado hasta instalarlo desde AvisoPowerShell7.
    // Referencia: docs/handoff-devtools-consolidacion-sql.md, «PowerShell 7».
    private bool _hayPowerShell7 = true;
    private bool Ocupado => _ejecucion is not null || _desacoplada is not null || _dialogo || _consultandoContexto
        || !_hayPowerShell7;
    private string? ServidorBuilding => _perfilServidorBuilding == _perfilDestino ? _servidorBuilding : null;
    private bool PuedePreparar => !Ocupado && _confirmarDestino
        && (_tag == OrigenCheckout ? _checkout is not null : _tags.Any(t => t.Ref == _tag))
        && !string.IsNullOrWhiteSpace(_catalogoNuevo) && (_perfilSello.Length > 0 || ServidorBuilding is not null);
    private ReferenciaSql? OrigenSeleccionado => _referencias.FirstOrDefault(item => item.Database == _referencia && item.Status == "sealed");
    private string? MotivoParaNoGenerar => Publicada ? "La versión destino está publicada y su plan es de solo lectura."
        : _checkout is null || _checkout.Rama.Length == 0 ? "Seleccioná una rama en el checkout de Core y volvé a cargar la versión."
        : string.IsNullOrEmpty(_versionDestino) ? "Cargá la versión destino."
        : !Editable ? "Cargá la versión para verificar el remoto de Git. Si Git solicita acceso, completá la autenticación."
        : HayCambios ? "Guardá o descartá las decisiones pendientes del plan."
        : OrigenSeleccionado is null ? "Elegí una referencia de origen sellada."
        : _perfilDestino.Length == 0 ? "Elegí el perfil de la base candidata."
        : null;
    private bool PuedeGenerar => !Ocupado && MotivoParaNoGenerar is null;
    private bool PerfilDeInstalacionConfigurado => Perfiles.Any(perfil => perfil.Nombre == _perfilInstalacion);
    private bool PuedePrepararInstalacion => !Ocupado && Editable && PerfilDeInstalacionConfigurado;
    private string? MotivoParaNoGenerarInstalador => _checkout?.Rama.Length is not > 0
        ? "Seleccioná una rama de Core y volvé a cargar la versión."
        : !Editable ? "Usá Cargar versión para verificar el estado de publicación antes de ensayar."
        : _errorActa is not null ? _errorActa
        : _actaInstalacion is null || _rutaActa is null ? $"Cargá el acta de una referencia sellada de {_versionDestino}."
        : _actaInstalacion.Version != _versionDestino ? $"El acta cargada es de {_actaInstalacion.Version}. Elegí un acta de {_versionDestino}."
        : !ActaVigente ? "El checkout cambió desde que se preparó el acta. Prepará la referencia para el commit actual."
        : !PerfilDeInstalacionConfigurado ? "Elegí un perfil administrativo configurado."
        : null;
    private bool PuedeGenerarInstalador => !Ocupado && MotivoParaNoGenerarInstalador is null;
    private string? MotivoParaNoEnsayarInstalacion => !Editable ? "Cargá la versión para verificar su estado de publicación."
        : !PerfilDeInstalacionConfigurado ? "Elegí un perfil administrativo configurado."
        : _estadoEntrega?.Installation is not { Sha256: not null, SourceCommit: not null } ? "Generá install.sql para habilitar el ensayo."
        : _exclusionesModificadas ? "Volvé a generar el SQL para aplicar los cambios en los pasos automáticos."
        : null;
    private bool PuedeEnsayarInstalacion => !Ocupado && MotivoParaNoEnsayarInstalacion is null;
    private bool PuedeGuardarSql => !Ocupado && Editable && _planVersionable && !HayCambios
        && _sql is { DraftId: { } draft, Sha256: not null, Problems.Length: 0 } && draft != _draftGuardado;

    protected override async Task OnInitializedAsync()
    {
        _perfilSello = _perfilDestino = PerfilesService.Shared.Activo?.Nombre ?? "";
        _perfilEnsayo = _perfilInstalacion = _perfilDestino;
        _hayPowerShell7 = InstaladorDePowerShell7.Disponible();
        if (_hayPowerShell7)
        {
            await Iniciar();
        }
    }

    /// <summary>PowerShell 7 quedó instalado desde el aviso: carga lo que no pudo cargar al abrir.</summary>
    private async Task AlInstalarPowerShell7()
    {
        _hayPowerShell7 = true;
        await Iniciar();
    }

    private async Task Iniciar()
    {
        await ConsultarContexto(iniciar: true);
        if (_checkout is not null && PlanesDeActualizacionService.Actual(_versionDestino, _checkout.Rama, _checkout.Commit) is { } estado
            && (PlanesDeActualizacionService.EsPreparacion(estado.Accion)
                || _estadoEntrega?.ResetAt is not { } reinicio || new DateTimeOffset(estado.Inicio) > reinicio))
        {
            await Seguir(estado);
        }
    }

    private Task CargarTags() => ConsultarTags(sinInteraccion: false);

    private async Task ActualizarCheckout()
    {
        InvalidarConfirmacion();
        _errorCheckout = null;
        try { _checkout = await PlanesDeActualizacionService.LeerCheckout(_vida.Token); }
        catch (OperationCanceledException) when (_vida.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _checkout = null;
            _errorCheckout = "No se pudo leer HEAD y su version.json en el checkout de Core.";
        }
    }

    private Task ConsultarTags(bool sinInteraccion) => Ejecutar("Consultando tags publicados",
        sinInteraccion ? ["db", "list-upgrade-tags", "-NonInteractiveGit"] : ["db", "list-upgrade-tags"], datos =>
    {
        _remoto = datos.Remote;
        _errorTags = datos.Error;
        _tags = datos.Tags;
        InvalidarConfirmacion();
    });

    private Task CambiarOrigen()
    {
        _referencia = "";
        _referencias = [];
        return CargarReferencias();
    }

    private Task CambiarDestino()
    {
        if (_perfilSello.Length == 0) InvalidarConfirmacion();
        return _perfilOrigen.Length == 0 ? CargarReferencias() : Task.CompletedTask;
    }

    private Task CargarReferencias()
    {
        var origenAnterior = OrigenSeleccionado;
        var args = new List<string> { "db", "list-references" };
        var usaBuilding = _perfilOrigen.Length == 0;
        var perfilBuilding = _perfilDestino;
        if (!usaBuilding)
        {
            args.AddRange(["-Profile", _perfilOrigen, "-ProfileServer"]);
        }
        else if (_perfilDestino.Length > 0)
        {
            args.AddRange(["-Profile", _perfilDestino]);
        }
        return Ejecutar("Consultando referencias", args, datos =>
        {
            if (usaBuilding)
            {
                _servidorBuilding = datos.Server;
                _perfilServidorBuilding = perfilBuilding;
            }
            _errorInventario = datos.Error;
            _referencias = datos.References;
            if (origenAnterior is not null &&
                !_referencias.Any(item => item.Status == "sealed" && item.Server == origenAnterior.Server &&
                    item.Database == origenAnterior.Database && item.Version == origenAnterior.Version && item.Commit == origenAnterior.Commit))
            {
                _referencia = "";
            }
        });
    }

    private async Task Preparar(bool sellar)
    {
        if (!PuedePreparar) return;
        var tag = _tags.SingleOrDefault(item => item.Ref == _tag);
        var desde = tag?.Ref ?? _checkout!.Commit;
        _preparacion = null;
        _confirmarDestino = false;
        var usaBuilding = _perfilSello.Length == 0;
        var perfil = usaBuilding ? _perfilDestino : _perfilSello;
        var argumentos = new List<string> { "db", "30", "-From", desde,
            "-Database", _catalogoNuevo.Trim() };
        if (sellar) argumentos.Add("-Seal");
        if (usaBuilding) argumentos.Add("-Building");
        if (perfil.Length > 0) argumentos.AddRange(["-Profile", perfil]);
        if (tag is not null)
        {
            argumentos.AddRange(["-ExpectedCommit", tag.Commit]);
            if (_remoto is not null) argumentos.AddRange(["-Remote", _remoto]);
        }
        await IniciarDesacoplada(sellar ? PlanesDeActualizacionService.AccionPreparar : PlanesDeActualizacionService.AccionPrepararSinSello, perfil, argumentos);
    }

    private void InvalidarConfirmacion() => _confirmarDestino = false;

    private Task CambiarPerfilSello()
    {
        InvalidarConfirmacion();
        return _perfilSello.Length == 0 && ServidorBuilding is null ? ConsultarServidorBuilding() : Task.CompletedTask;
    }

    private Task ConsultarServidorBuilding()
    {
        var perfil = _perfilDestino;
        var args = new List<string> { "db", "list-references" };
        if (perfil.Length > 0) args.AddRange(["-Profile", perfil]);
        return Ejecutar("Consultando el servidor de building", args, datos =>
        {
            _servidorBuilding = datos.Server;
            _perfilServidorBuilding = perfil;
        });
    }

    private Task SellarPreparada()
    {
        if (_preparacion is not { Prepared: true, Sealed: false, Report: { } acta, Database: { } db,
            Commit: { } commit } preparacion || (!preparacion.Building && preparacion.Profile is null) || Ocupado)
        {
            return Task.CompletedTask;
        }
        var argumentos = new List<string> { "db", "seal-reference", "-From", commit, "-Database", db, "-PreparationReport", acta };
        if (preparacion.Building) argumentos.Add("-Building");
        if (preparacion.Profile is { } perfil) argumentos.AddRange(["-Profile", perfil]);
        if (preparacion is { SourceMode: "consolidation", Version: { } version })
            argumentos.AddRange(["-ToVersion", version, "-InteractiveGit"]);
        return IniciarDesacoplada(PlanesDeActualizacionService.AccionSellar, preparacion.Profile ?? "", argumentos);
    }

    private async Task PrepararInstalacionDelCheckout()
    {
        if (!PuedePrepararInstalacion || _checkout is not { } checkout) return;
        var intento = Guid.NewGuid().ToString("N")[..6];
        var catalogo = $"SccInstallReference_{_versionDestino.Replace('.', '_')}_{checkout.Commit[..8]}_{intento}";
        await IniciarDesacoplada(PlanesDeActualizacionService.AccionPrepararInstalacion, _perfilInstalacion,
            ["db", "30", "-From", checkout.Commit, "-ToVersion", _versionDestino, "-Database", catalogo,
                "-Profile", _perfilInstalacion, "-Seal"]);
    }

    private Task Generar() => GenerarPlan(false);

    private async Task GenerarPlan(bool usarCheckout)
    {
        if (!PuedeGenerar || (usarCheckout && !OtroCommitDisponible) || !await VerificarCheckoutAntesDeEscribir()) return;
        var destino = usarCheckout ? _checkout!.Commit : CommitParaPlan!;
        var origen = OrigenSeleccionado!;
        var catalogo = string.IsNullOrWhiteSpace(_catalogoOrigen) ? origen.Database : _catalogoOrigen.Trim();
        var args = new List<string> { "db", "plan-upgrade", "-From", origen.Commit ?? origen.Version!,
            "-ToVersion", _versionDestino, "-TargetCommit", destino, "-Profile", _perfilDestino, "-ReferenceDatabase", catalogo,
            "-InteractiveGit" };
        if (origen.Profile is { } perfil) args.AddRange(["-ReferenceProfile", perfil]);
        if (!string.IsNullOrWhiteSpace(_catalogoDestino)) args.AddRange(["-TargetDatabase", _catalogoDestino.Trim()]);
        _comparando = true;
        try
        {
            await Ejecutar("Comparando los esquemas", args, datos =>
            {
                _referenciaCambioAlComparar = datos.ErrorCode == "reference-changed";
                MostrarPlan(datos);
            });
            await ActualizarEntrega();
        }
        finally
        {
            _comparando = false;
        }
    }

    private async Task VolverACompararReferencia()
    {
        if (!PuedeVolverAComparar || _estadoEntrega is not { Source.Commit: { } origen, TargetCommit: { } destino } ||
            _huellaDelPlan is not { } huella || !await VerificarCheckoutAntesDeEscribir()) return;
        _comparando = true;
        try
        {
            await Ejecutar("Volviendo a comparar con la referencia actual",
                ["db", "plan-upgrade", "-From", origen, "-ToVersion", _versionDestino, "-TargetCommit", destino,
                    "-ReplanReference", "-ExpectedPlanSha256", huella, "-InteractiveGit"], datos =>
                {
                    if (datos.Path is null) return;
                    _referenciaCambioAlComparar = false;
                    MostrarPlan(datos);
                });
            await ActualizarEntrega();
        }
        finally { _comparando = false; }
    }

    private async Task Abrir()
    {
        if (Ocupado || HayCambios) return;
        var ruta = await ElegirArchivo("Elegí el plan de actualización", "Plan JSON|*.json");
        if (ruta is not null)
        {
            await Ejecutar("Abriendo el plan", ["db", "review-upgrade", "-Plan", ruta], MostrarPlan);
        }
    }

    private async Task ElegirSql(OperacionDelPlan operacion, string modo)
    {
        var ruta = await ElegirArchivo("Elegí el archivo SQL", "Archivos SQL|*.sql");
        if (ruta is null) return;
        Editar(operacion, Decision(operacion) with { Script = new(modo, _posicion, ruta) });
    }

    private async Task<string?> ElegirArchivo(string titulo, string filtro)
    {
        if (Ocupado) return null;
        _dialogo = true;
        try
        {
            return (await Dialogos.ElegirArchivos(titulo, filtro, RutasDeTrabajo.AlgoritmoCore)).FirstOrDefault();
        }
        finally
        {
            _dialogo = false;
        }
    }

    private void MostrarPlan(ResultadoDeActualizacion resultado)
    {
        if (resultado.Conflicts.Length > 0 || resultado.Path is null) return;
        if (resultado.TargetVersion != _versionDestino)
        {
            Barra.Informar($"El plan corresponde a la versión {resultado.TargetVersion}. Abrí esa versión para revisarlo.", "estado-error");
            return;
        }
        var mismoPlan = string.Equals(_rutaPlan, resultado.Path, StringComparison.OrdinalIgnoreCase);
        _rutaPlan = resultado.Path;
        _huellaDelPlan = PlanesDeActualizacionService.HuellaDeArchivo(_rutaPlan);
        _tituloSalto = resultado.Source is { } origen && resultado.TargetVersion is { } destino
            ? $"{origen.Version} → {destino}"
            : null;
        _planVersionable = string.Equals(Path.GetFullPath(_rutaPlan), RutaPlanOficial, StringComparison.OrdinalIgnoreCase);
        if (_comparando || !mismoPlan)
        {
            _mostrarConfiguracion = false;
        }
        _operaciones = resultado.Operations;
        _detalle = _operaciones.Any(item => item.Id == _detalle) ? _detalle : _operaciones.FirstOrDefault()?.Id;
        _ediciones.Clear();
        _sql = null;
        CargarPasosDelPlan(resultado);
    }

    private Task Recargar() => Ejecutar("Recargando el plan", ["db", "review-upgrade", "-Plan", _rutaPlan!], datos =>
    {
        var anteriores = _ediciones.Values.ToArray();
        var pasos = _pasosModificados ? _pasosSql.ToArray() : null;
        var catalogos = _catalogosModificados ? new Dictionary<string, bool>(_catalogosDelSalto) : null;
        var tokenPasos = _tokenPasos;
        var tokenCatalogos = _tokenCatalogos;
        MostrarPlan(datos);
        foreach (var edicion in anteriores)
        {
            if (_operaciones.Any(item => item.Id == edicion.Id && item.Token == edicion.Token))
            {
                _ediciones[edicion.Id] = edicion;
            }
        }
        if (pasos is not null)
        {
            _pasosSql = [.. pasos];
            _pasosModificados = true;
            _tokenPasos = tokenPasos;
        }
        if (catalogos is not null)
        {
            _catalogosDelSalto = catalogos;
            _catalogosModificados = true;
            _tokenCatalogos = tokenCatalogos;
        }
    });

    private Task DescartarCambios() => Ejecutar("Volviendo al plan guardado",
        ["db", "review-upgrade", "-Plan", _rutaPlan!], MostrarPlan);

    private static string Fase(OperacionDelPlan operacion) => operacion.Phase switch
    {
        < 0 => "Bajas",
        < 30 => "Esquemas, identidades y tipos",
        < 60 => "Tablas y columnas",
        < 70 => "Restricciones e índices",
        < 80 => "Módulos SQL",
        < 100 => "Relaciones y políticas",
        _ => "Permisos"
    };

    private static string Cambio(string accion) => accion switch { "add" => "Alta", "drop" => "Baja", _ => "Modificación" };
    private static string Estado(string estado) => estado switch { "new" => "Nueva", "needs-review" => "Cambió desde la revisión", _ => "Revisada" };
    private string Grupo(OperacionDelPlan item) => _agrupar == "family" ? item.Family : Fase(item);
    private EdicionDeOperacion Decision(OperacionDelPlan operacion) => _ediciones.GetValueOrDefault(operacion.Id)
        ?? new(operacion.Id, operacion.Token, operacion.Object, operacion.Included, operacion.Script);

    private void Editar(OperacionDelPlan operacion, EdicionDeOperacion edicion)
    {
        if (!Editable || Ocupado) return;
        _ediciones[operacion.Id] = edicion;
        _sql = null;
    }

    private void CambiarInclusion(OperacionDelPlan operacion, bool incluir)
    {
        var decision = Decision(operacion);
        if (decision.Include != incluir)
        {
            Editar(operacion, decision with { Include = incluir });
        }
    }

    private void CambiarInclusionDeTodas(bool incluir)
    {
        foreach (var operacion in _operaciones)
        {
            CambiarInclusion(operacion, incluir);
        }
    }

    private async Task Guardar()
    {
        if (!Editable || !HayCambios || _rutaPlan is null || !await VerificarCheckoutAntesDeEscribir()) return;
        await Ejecutar("Guardando el plan", ["db", "review-upgrade", "-Plan", _rutaPlan, "-InteractiveGit"], MostrarPlan,
            new EdicionDelPlan(_ediciones.Values.ToArray(),
                _tokenPasos, _pasosModificados ? _pasosSql.ToArray() : null,
                _tokenCatalogos, _catalogosModificados ? _catalogosDelSalto : null));
        await ActualizarEntrega();
    }

    private Task GenerarSqlDelPlan()
    {
        _sql = null;
        _reemplazarSql = false;
        var args = new List<string> { "db", "test-upgrade", "-Plan", _rutaPlan!, "-Preview" };
        if (Editable && _planVersionable) args.Add("-KeepDraft");
        return Ejecutar("Generando SQL del plan", args, datos => _sql = datos);
    }

    private async Task GuardarSqlDelPlan()
    {
        if (!PuedeGuardarSql || _sql is not { DraftId: { } draft, Sha256: { } hash } ||
            _rutaPlan is null || !await VerificarCheckoutAntesDeEscribir()) return;
        if (RequiereConfirmarReemplazo && !_reemplazarSql) return;
        var coincide = CoincideSqlDelPlanConCheckout;
        var args = new List<string> { "db", "test-upgrade", "-Plan", _rutaPlan, "-SaveDraft", draft, "-ExpectedSha256", hash,
            "-ExpectedCheckoutSha256", _estadoEntrega?.Sha256 ?? "absent", "-InteractiveGit" };
        if (_reemplazarSql) args.Add("-ReplaceEditedSql");
        _reemplazarSql = false;
        await Ejecutar("Guardando upgrade.sql", args, datos =>
        {
            if (datos is { Mode: "saved" })
            {
                _draftGuardado = draft;
                _guardadoSinReescribir = coincide;
            }
        });
        await ActualizarEntrega();
    }

    private async Task ElegirActa()
    {
        var ruta = await ElegirArchivo("Elegí el acta de preparación de la referencia sellada", "Acta JSON|*.json");
        if (ruta is not null) CargarActa(ruta);
    }

    private void CargarActa(string ruta)
    {
        _errorActa = null;
        try
        {
            var acta = PlanesDeActualizacionService.LeerActa(ruta);
            if (_actaInstalacion?.Version != acta.Version) _salidaInstalacion = null;
            _actaInstalacion = acta;
            _rutaActa = ruta;
            GuardarContexto();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            _actaInstalacion = null;
            _rutaActa = null;
            _errorActa = "No se pudo leer un acta de preparación válida.";
        }
    }

    private async Task ElegirSalidaInstalacion()
    {
        if (Ocupado || _actaInstalacion is not { } acta) return;
        _dialogo = true;
        try
        {
            var carpeta = await Dialogos.ElegirCarpeta("Elegí la carpeta donde crear la salida del ensayo", RutasDeTrabajo.AlgoritmoCore);
            if (carpeta is not null) _salidaInstalacion = Path.Combine(carpeta, acta.Version);
        }
        finally
        {
            _dialogo = false;
        }
    }

    private Task GenerarInstalador() => PrepararPaqueteInstalacion(generar: true);
    private Task EnsayarInstaladorAlternativo() => PrepararPaqueteInstalacion(generar: false);

    private Task PrepararPaqueteInstalacion(bool generar)
    {
        if (!PuedeGenerarInstalador || _actaInstalacion is not { } acta || _rutaActa is null)
            return Task.CompletedTask;
        var argumentos = new List<string> { "db", "build-install", "-From", acta.Commit, "-Profile", _perfilInstalacion,
            "-ReferenceDatabase", acta.Database, "-PreparationReport", _rutaActa, "-ExcludeCatalogs", ExclusionInstalacion };
        if (acta.SourceMode == "consolidation")
            argumentos.AddRange(["-ToVersion", _versionDestino]);
        if (generar)
        {
            argumentos.Add("-GenerateOnly");
            if (_estadoEntrega?.Installation.Sha256 is { } huella) argumentos.AddRange(["-ExpectedSha256", huella]);
            if (_estadoEntrega?.Installation.SqlEditado == true && !_reemplazarSqlInstalacion) return Task.CompletedTask;
            if (_reemplazarSqlInstalacion) argumentos.Add("-ReplaceEditedSql");
            _reemplazarSqlInstalacion = false;
        }
        else
        {
            if (_salidaInstalacion is null) return Task.CompletedTask;
            argumentos.AddRange(["-OutputDirectory", _salidaInstalacion, "-RepeatTrial"]);
            if (_conservarBaseInstalacion) argumentos.Add("-KeepTrialDatabase");
        }
        return IniciarDesacoplada(PlanesDeActualizacionService.AccionInstalar, _perfilInstalacion, argumentos);
    }

    private Task EnsayarInstalacion(bool reintentarGit = false)
    {
        if (!PuedeEnsayarInstalacion || _estadoEntrega?.Installation is not { Sha256: { } huella, SourceCommit: { } commit })
            return Task.CompletedTask;
        var argumentos = new List<string> { "db", "build-install", "-From", commit, "-ToVersion", _versionDestino,
            "-Profile", _perfilInstalacion, "-ExcludeCatalogs", ExclusionInstalacion };
        if (!reintentarGit)
        {
            argumentos.AddRange(["-UseCurrentSql", "-ExpectedSha256", huella]);
            if (ActaVigente && _rutaActa is not null)
                argumentos.AddRange(["-PreparationReport", _rutaActa]);
            if (_conservarBaseInstalacion) argumentos.Add("-KeepTrialDatabase");
        }
        if (reintentarGit || _agregarInstalacionAGit) argumentos.Add("-Stage");
        return IniciarDesacoplada(PlanesDeActualizacionService.AccionInstalar, _perfilInstalacion, argumentos);
    }

    private void CargarEntregas()
    {
        if (_checkout is null) return;
        var desde = _estadoEntrega?.ResetAt;
        _instalacion = PlanesDeActualizacionService.Historial(PlanesDeActualizacionService.AccionInstalar, _versionDestino, _checkout.Rama, _checkout.Commit, desde);
        _salto = PlanesDeActualizacionService.Historial(PlanesDeActualizacionService.AccionEnsayar, _versionDestino, _checkout.Rama, _checkout.Commit, desde);
    }

    private void AbrirCarpetaDe(string archivo)
    {
        if (Path.GetDirectoryName(archivo) is { } carpeta && Directory.Exists(carpeta))
            Dialogos.AbrirCarpeta(carpeta);
    }

    private async Task Ejecutar(string titulo, IReadOnlyList<string> args, Action<ResultadoDeActualizacion> aplicar,
        EdicionDelPlan? cambios = null, bool interrumpible = true)
    {
        if (Ocupado || _vida.IsCancellationRequested) return;
        using var cancelar = interrumpible
            ? CancellationTokenSource.CreateLinkedTokenSource(_vida.Token)
            : new CancellationTokenSource();
        _ejecucion = cancelar;
        _salida.Clear();
        Barra.Informar(titulo);
        try
        {
            var (codigo, datos) = await _comandos.Ejecutar(args, linea => _ = InvokeAsync(() =>
            {
                _salida.AppendLine(linea);
                StateHasChanged();
            }), cancelar.Token, cambios);
            if (!_vida.IsCancellationRequested && (datos is not null || codigo == 0)) aplicar(datos ?? new());
            Informar(codigo, datos);
        }
        catch (OperationCanceledException) { if (!_vida.IsCancellationRequested) Barra.Informar("Operación cancelada."); }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Barra.Informar($"No se pudo ejecutar dev.ps1. {ex.Message}", "estado-error");
        }
        finally
        {
            _ejecucion = null;
        }
    }

    private async Task IniciarDesacoplada(string accion, string perfil, IReadOnlyList<string> args)
    {
        if (!await VerificarCheckoutAntesDeEscribir()) return;
        var preparaInstalacion = accion == PlanesDeActualizacionService.AccionPrepararInstalacion;
        if (preparaInstalacion) _errorAlIniciarBase = null;
        try
        {
            if (accion is PlanesDeActualizacionService.AccionEnsayar or PlanesDeActualizacionService.AccionInstalar)
                args = [.. args, "-InteractiveGit"];
            await Seguir(_comandos.IniciarDesacoplado(accion, perfil, args, _versionDestino, _checkout?.Rama, _checkout?.Commit));
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            if (preparaInstalacion) _errorAlIniciarBase = $"No se pudo iniciar la preparación. {ex.Message}";
            if (accion == PlanesDeActualizacionService.AccionTraerReferencia) _resultadoCopia = (false, ex.Message);
            Barra.Informar(ex.Message, "estado-error");
        }
    }

    private async Task Seguir(EstadoDeEjecucion estado)
    {
        _desacoplada = estado;
        _avance = ([], null);
        var esPreparacion = PlanesDeActualizacionService.EsPreparacion(estado.Accion);
        var preparaInstalacion = estado.Accion == PlanesDeActualizacionService.AccionPrepararInstalacion;
        var catalogo = preparaInstalacion ? PlanesDeActualizacionService.CatalogoEnPreparacion(estado) : null;
        if (preparaInstalacion)
        {
            _preparacion = null;
            _baseParaInstalacion = (estado, catalogo, null, null);
        }
        _salida.Clear();
        var posicion = 0L;
        Barra.Informar(estado.Accion);
        try
        {
            while (!_vida.IsCancellationRequested)
            {
                var codigo = EjecucionDesacoplada.CodigoDeSalida(estado);
                _salida.Append(EjecucionDesacoplada.LeerDesde(estado, ref posicion));
                if (!esPreparacion && codigo is null)
                    _avance = PlanesDeActualizacionService.Progreso(estado);
                if (codigo is { } final)
                {
                    var datos = PlanesDeActualizacionService.Resultado(estado);
                    if (estado.Accion == PlanesDeActualizacionService.AccionTraerReferencia)
                    {
                        await AplicarResultadoDeCopia(estado, final, datos);
                        break;
                    }
                    if (esPreparacion)
                    {
                        if (preparaInstalacion || datos?.SourceMode == "consolidation" ||
                            (estado.Accion == PlanesDeActualizacionService.AccionPreparar && final == -1 && datos is null))
                        {
                            _baseParaInstalacion = (estado, datos?.Database ?? catalogo, final, datos);
                        }
                        if (datos is not null || estado.Accion != PlanesDeActualizacionService.AccionSellar)
                            _preparacion = datos;
                        if (final == 0 && datos is { Sealed: true, Report: { } acta })
                        {
                            if (!datos.Building && Perfiles.Any(perfil => perfil.Nombre == datos.Profile))
                                _perfilInstalacion = datos.Profile!;
                            if (datos.Version == _versionDestino) CargarActa(acta);
                        }
                    }
                    else
                    {
                        if (estado.Accion == PlanesDeActualizacionService.AccionEnsayar
                            && datos?.Stages.Any(etapa => etapa is { Stage: "generate", Status: "failed" }) == true)
                            _sql = null;
                        CargarEntregas();
                        if (estado.Accion == PlanesDeActualizacionService.AccionInstalar && datos?.ExcludeCatalogs == ExclusionInstalacion)
                            _exclusionesModificadas = false;
                    }
                    Informar(final, datos);
                    break;
                }
                StateHasChanged();
                await Task.Delay(500, _vida.Token);
            }
        }
        catch (OperationCanceledException) when (_vida.IsCancellationRequested) { }
        finally
        {
            _desacoplada = null;
            if (!_vida.IsCancellationRequested) StateHasChanged();
        }
        if (!_vida.IsCancellationRequested) await ActualizarEntrega();
    }

    private void Informar(int codigo, ResultadoDeActualizacion? datos)
    {
        if (datos?.Git is { Status: "failed" } git && datos.Trial?.Ok == true)
        {
            Barra.Informar($"Ensayo aprobado · pendiente de agregar a Git. {git.Error}", "estado-advertencia");
            return;
        }
        if (datos?.Git?.Status == "ok")
        {
            Barra.Informar("Agregado a Git", "estado-exito");
            return;
        }
        var mensaje = datos?.Conflicts is { Length: > 0 } conflictos
            ? $"El plan cambió en {string.Join(", ", conflictos)}. Volvé a abrir el plan para revisar esos objetos."
            : datos?.Error ?? (codigo switch
            {
                0 => "Operación completada.",
                -1 => "La operación se interrumpió antes de devolver un resultado.",
                _ => "Revisá el resultado y la salida de dev.ps1."
            });
        Barra.Informar(mensaje, codigo == 0 ? "estado-exito" : "estado-error");
    }

    private void Cancelar()
    {
        _ejecucion?.Cancel();
        if (_desacoplada is { } estado) EjecucionDesacoplada.Detener(estado);
    }

    public async ValueTask DisposeAsync()
    {
        _vida.Cancel();
        await LiberarSeguimientoDeVentana();
        _vida.Dispose();
        Barra.Limpiar();
    }
}
