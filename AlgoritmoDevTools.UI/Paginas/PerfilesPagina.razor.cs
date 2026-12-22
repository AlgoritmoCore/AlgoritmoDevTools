using System.Text.RegularExpressions;

using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Integrations.SoftCerealCore;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;
using AlgoritmoDevTools.Tools.Perfiles.Services;
using AlgoritmoDevTools.UI.Servicios;
using Microsoft.AspNetCore.Components;

namespace AlgoritmoDevTools.UI.Paginas;

/// <remarks>Referencia: AlgoritmoDevTools.Tools.Perfiles/README.referencia-tecnica-funcional-perfiles-de-desarrollo.md.</remarks>
public partial class PerfilesPagina : IDisposable
{
    [Inject]
    private SavedConnectionsRepository Conexiones { get; set; } = default!;

    [Inject]
    private BarraDeEstado Barra { get; set; } = default!;

    [Inject]
    private TareaDePerfiles Tarea { get; set; } = default!;

    /// <summary>La salida muestra la tarea desacoplada (db adopt o db 30) en lugar de la salida en vivo de esta pantalla.</summary>
    private bool _fuenteTarea;

    /// <summary>Qué hacer cuando termine la tarea lanzada desde esta pantalla: mensajes y perfil a verificar.</summary>
    private (string Exito, string Error, string? Perfil)? _alTerminar;

    /// <summary>Qué acción con SQL espera confirmación.</summary>
    private enum AccionConSql { Ninguna, Eliminar }

    private readonly PerfilesService _perfiles = PerfilesService.Shared;
    private IReadOnlyList<PerfilDeDesarrollo> _lista = [];
    private IReadOnlyList<ResultadoDeVerificacion> _verificacion = [];
    private string? _verificado;
    private SalidaEnVivo _salida = default!;

    private AccionConSql _confirmando;
    private string? _perfilAEliminar;

    private bool _powerShell7Instalado;
    private bool _mostrandoEliminar;
    private bool _mostrandoAlta;
    /// <summary>La salida de dev.ps1 arranca oculta: se despliega con el ojo.</summary>
    private bool _mostrandoSalida;
    private bool _mostrandoVerificacion = true;
    private bool _mostrandoConexiones;
    private bool _confiarEnCertificado = true;
    private bool _administrarConWindows = true;

    private List<SavedConnection> _conexiones = [];
    private int _conexionElegidaId;
    private SavedConnection? _editando;
    private int _editandoId;
    private bool _eliminandoConexion;
    private bool _probando;
    private string _estadoPrueba = string.Empty;
    private string _claseEstadoPrueba = "estado-neutro";

    private List<string> _bases = [];
    private string _baseElegida = string.Empty;
    private bool _basesHabilitadas;
    private bool _cargandoBases;
    private bool _baseNueva;
    private string _nombreBaseNueva = string.Empty;
    private string? _errorDeBases;

    /// <summary>Valor del combo que pide escribir el nombre de un catálogo que todavía no existe (para crearlo con el 30).</summary>
    private const string OpcionBaseNueva = "__base-nueva__";

    private PerfilDeDesarrollo? Activo => _lista.FirstOrDefault(p => p.Activo);

    private bool Ocupado => _salida.Corriendo || Tarea.Corriendo;

    private string TextoDeSalida => _fuenteTarea && Tarea.Estado is not null ? Tarea.Texto : _salida.Texto;

    private bool SalidaEnCurso => _salida.Corriendo || (_fuenteTarea && Tarea.Corriendo);

    /// <summary>Los perfiles que se pueden eliminar: todos menos el que está en uso (dev.ps1 lo rechaza).</summary>
    private IEnumerable<PerfilDeDesarrollo> OtrosPerfiles => _lista.Where(p => !p.Activo);

    /// <summary>Perfiles que pueden quedar en uso al borrar el activo.</summary>
    private IEnumerable<PerfilDeDesarrollo> Reemplazos => OtrosPerfiles.Where(p => p.Estado == EstadoDelPerfil.Configurado);

    /// <summary>El perfil configurado que sigue al indicado en la lista; después del último, vuelve al primero.</summary>
    private string? SiguienteDe(string? nombre)
    {
        var indice = _lista.ToList().FindIndex(p => string.Equals(p.Nombre, nombre, StringComparison.OrdinalIgnoreCase));
        return _lista.Skip(indice + 1).Concat(_lista.Take(Math.Max(indice, 0)))
            .FirstOrDefault(p => !p.Activo && p.Estado == EstadoDelPerfil.Configurado)?.Nombre;
    }

    private bool EliminaElActivo => string.Equals(_perfilAEliminar, Activo?.Nombre, StringComparison.OrdinalIgnoreCase);

    private string? _reemplazo;

    protected override async Task OnInitializedAsync()
    {
        _salida = new SalidaEnVivo(() => InvokeAsync(StateHasChanged));
        _perfiles.Cambio += AlCambiarLosPerfiles;
        Tarea.Cambio += AlCambiarLaTarea;
        Tarea.Terminada += AlTerminarLaTarea;
        // Crear desde cero (db 30) y preparar (db adopt) se lanzan desde acá y siguen aunque se cambie de herramienta o
        // se cierre DevTools: al volver se muestra dónde quedaron y, si todavía corren, al terminar se verifica el perfil.
        _fuenteTarea = Tarea.Estado?.Accion is TareaDePerfiles.AccionPreparar or TareaDePerfiles.AccionCrearBase or TareaDePerfiles.AccionRestaurar;
        if (_fuenteTarea && Tarea.Corriendo && Tarea.Estado is { } enCurso)
        {
            _alTerminar = ($"{enCurso.Accion}: terminó bien.", $"{enCurso.Accion}: terminó con error, revisá la salida.", enCurso.Perfil);
        }
        _perfiles.Observar();
        Recargar();
        if (_lista.Count == 0)
        {
            await PreseleccionarDelPerfilEnUso();
        }
    }

    private void AlCambiarLosPerfiles(object? sender, EventArgs e) => _ = InvokeAsync(() =>
    {
        Recargar();
        StateHasChanged();
    });

    private void Recargar()
    {
        _lista = _perfiles.Perfiles();
        _conexiones = Conexiones.GetAll();
    }

    // --- Acciones sin SQL -----------------------------------------------------

    /// <summary>Elegir un perfil en el combo es ponerlo en uso.</summary>
    private async Task CambiarPerfil(ChangeEventArgs e)
    {
        var nombre = e.Value?.ToString();
        if (!string.IsNullOrEmpty(nombre) && !string.Equals(nombre, Activo?.Nombre, StringComparison.OrdinalIgnoreCase))
        {
            await Usar(nombre);
        }
    }

    private void AlternarEliminar()
    {
        _mostrandoEliminar = !_mostrandoEliminar;
        _mostrandoAlta = false;
    }

    /// <summary>El alta se ve al pedirla, o siempre que todavía no haya ningún perfil.</summary>
    private bool MostrandoAlta => _mostrandoAlta || _lista.Count == 0;

    private async Task AlternarAlta()
    {
        _mostrandoAlta = !_mostrandoAlta;
        _mostrandoEliminar = false;
        _mostrandoConexiones = false;
        // El + abre el alta común; crear desde cero y restaurar entran por sus botones (AbrirAltaEn).
        _baseNueva = false;
        _restaurar = false;
        _confirmandoDesdeCero = false;
        _confirmandoReemplazo = false;
        if (_mostrandoAlta && _conexionElegidaId == 0)
        {
            await PreseleccionarDelPerfilEnUso();
        }
    }

    /// <summary>Las conexiones guardadas se ven al pedirlas con el botón de al lado de las bases, o si todavía no hay una elegida.</summary>
    private bool MostrandoConexiones => _mostrandoConexiones || ConexionActual() is null || _restaurar || _baseNueva;

    private void AlternarConexiones() => _mostrandoConexiones = !_mostrandoConexiones;

    private static string DescribirEnUso(PerfilDeDesarrollo perfil) =>
        perfil.Estado != EstadoDelPerfil.Configurado
            ? $"El perfil está {PerfilesService.DescribirEstado(perfil.Estado)}: revisá su configuración en AlgoritmoCore/Dev/Config/profiles/{perfil.Nombre}."
            : perfil.Aprovisionado
                ? "Listo: tiene los usuarios SQL de cada dominio. Reiniciá Tye, las APIs y la UI si estaban corriendo con otro perfil."
                : "Le faltan los usuarios SQL de cada dominio: preparalo abajo como base restaurada, o creá la base desde cero.";

    private async Task Usar(string nombre)
    {
        var resultado = await Ejecutar(linea => _perfiles.Acciones.UsarAsync(nombre, linea));
        Terminar(resultado, $"Perfil {nombre} seleccionado. Reiniciá Tye, sidecars y UI si estaban corriendo.");
    }

    private Task Verificar(string nombre) => Verificar(nombre, continuar: false);

    /// <param name="continuar">Agrega la verificación a la salida de la acción anterior (30, 31 o adopt) en lugar de borrarla.</param>
    private async Task Verificar(string nombre, bool continuar)
    {
        _verificacion = [];
        _mostrandoVerificacion = true;
        _verificado = nombre;
        // El log queda como lo dejó el usuario (oculto por defecto); la tabla de verificación se ve igual.
        var resultado = await Ejecutar(linea => _perfiles.Acciones.VerificarAsync(nombre, linea), continuar);
        _verificacion = resultado is null ? [] : AccionesDePerfil.InterpretarVerificacion(resultado.StdOut);
        var fallidas = _verificacion.Count(v => !v.Aprobada);
        Informar(
            resultado?.ExitCode == 0
                ? $"{_verificacion.Count} conexiones verificadas en {nombre}."
                : $"{nombre}: {fallidas} de {_verificacion.Count} conexiones fallaron. Revisá el detalle.",
            resultado?.ExitCode == 0 ? "estado-exito" : "estado-error");
    }

    // --- Conexiones guardadas y base (mismo circuito que el Secrets Manager anterior) -----------------

    private SavedConnection? ConexionActual() =>
        _conexionElegidaId == 0 ? null : _conexiones.FirstOrDefault(c => c.Id == _conexionElegidaId);

    // "localhost, 1433" y "localhost,1433" son el mismo servidor: las conexiones guardadas suelen llevar el espacio.
    private static bool MismoServidor(string? a, string? b) =>
        string.Equals(a?.Replace(" ", string.Empty), b?.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase);

    /// <summary>Al entrar, deja elegidas la conexión y la base del perfil en uso, si alguna conexión guardada apunta a ese servidor.</summary>
    private async Task PreseleccionarDelPerfilEnUso()
    {
        if (Activo is { } activo)
        {
            var candidatas = _conexiones.Where(c => MismoServidor(c.Server, activo.Servidor)).ToList();
            var conexion = candidatas.FirstOrDefault(c => string.Equals(c.BaseEfectiva, activo.Catalogo, StringComparison.OrdinalIgnoreCase))
                ?? candidatas.FirstOrDefault();
            if (conexion is not null)
            {
                _conexionElegidaId = conexion.Id;
                await CargarBases(conexion, activo.Catalogo);
            }
        }
        if (_conexionElegidaId == 0 && _conexiones.FirstOrDefault() is { } primera)
        {
            _conexionElegidaId = primera.Id;
            await CargarBases(primera);
        }
    }

    private async Task CambiarConexion(ChangeEventArgs e)
    {
        _conexionElegidaId = int.TryParse(e.Value?.ToString(), out var id) ? id : 0;
        _eliminandoConexion = false;
        // Cargar las bases reinicia el combo: al crear desde cero o restaurar, el modo se conserva.
        _modoPendiente ??= _restaurar ? OpcionRestaurar : _baseNueva ? OpcionBaseNueva : null;
        if (ConexionActual() is { } conexion)
        {
            _mostrandoConexiones = false;
            await CargarBases(conexion);
        }
        else
        {
            _bases = [];
            _baseElegida = string.Empty;
            _basesHabilitadas = false;
            _baseNueva = false;
            _errorDeBases = null;
            AplicarModoPendiente();
        }
    }

    private async Task CargarBases(SavedConnection conexion, string? basePreferida = null)
    {
        var deseada = string.IsNullOrWhiteSpace(basePreferida) ? conexion.BaseEfectiva : basePreferida;
        _bases = [];
        _baseNueva = false;
        _restaurar = false;
        _basesHabilitadas = false;
        _errorDeBases = null;
        _cargandoBases = true;
        StateHasChanged();

        var resultado = await Task.Run(() => SQLService.TryGetDatabases(
            new SQLService.ConnectionData(conexion.Server, conexion.User, conexion.Password, conexion.UseIntegratedSecurity)));
        _cargandoBases = false;

        if (resultado.IsSuccess)
        {
            _bases = resultado.Databases.Order(StringComparer.OrdinalIgnoreCase).ToList();
            _baseElegida = _bases.FirstOrDefault(b => b.Equals(deseada, StringComparison.OrdinalIgnoreCase)) ?? _bases.FirstOrDefault() ?? string.Empty;
            _basesHabilitadas = true;
            AplicarModoPendiente();
        }
        else
        {
            // Sin conexión al servidor queda la última base conocida, para no perder el dato.
            _bases = string.IsNullOrWhiteSpace(deseada) ? [] : [deseada];
            _baseElegida = deseada;
            // En la barra va corto; el detalle del proveedor SQL queda debajo del combo.
            _errorDeBases = resultado.Error;
            Informar($"No se pudo conectar a {conexion.Server} para listar las bases.", "estado-advertencia");
            AplicarModoPendiente();
        }
    }

    private void CambiarBase(ChangeEventArgs e)
    {
        var valor = e.Value?.ToString() ?? string.Empty;
        _baseNueva = valor == OpcionBaseNueva;
        _restaurar = valor == OpcionRestaurar;
        _errorDeRestauracion = null;
        _confirmandoDesdeCero = false;
        if (!_baseNueva && !_restaurar)
        {
            _baseElegida = valor;
        }
    }

    private string CatalogoElegido => _baseNueva ? _nombreBaseNueva.Trim() : _restaurar ? _nombreRestaurada.Trim() : _baseElegida;

    private bool PuedeUsarBase => ConexionActual() is not null && !_cargandoBases && !string.IsNullOrWhiteSpace(CatalogoElegido);

    /// <summary>Perfil que ya apunta al servidor y la base elegidos, si hay uno.</summary>
    private PerfilDeDesarrollo? PerfilDeLaBase => ConexionActual() is { } conexion
        ? _lista.FirstOrDefault(p => p.Estado == EstadoDelPerfil.Configurado
            && MismoServidor(p.Servidor, conexion.Server)
            && string.Equals(p.Catalogo, CatalogoElegido, StringComparison.OrdinalIgnoreCase))
        : null;

    private string EtiquetaDeCrear => PerfilDeLaBase switch
    {
        { Activo: true } => "Ya está en uso",
        not null => "Usar perfil existente",
        _ => "Crear perfil"
    };

    /// <summary>
    /// Pone en uso la base elegida: si ya hay un perfil para ese servidor y catálogo, lo selecciona; si no, lo crea
    /// con el nombre del catálogo y la credencial de la conexión guardada.
    /// </summary>
    private async Task UsarBase()
    {
        if (ConexionActual() is not { } conexion || string.IsNullOrWhiteSpace(CatalogoElegido))
        {
            return;
        }
        var catalogo = CatalogoElegido;
        var existente = PerfilDeLaBase;
        if (existente is { Activo: true })
        {
            Informar($"{catalogo} ya está en uso con el perfil {existente.Nombre}.", "estado-neutro");
        }
        else if (existente is not null)
        {
            await Usar(existente.Nombre);
            // Una base nueva con un perfil que ya apuntaba a ese catálogo: igual hay que crearla.
            if (_baseNueva)
            {
                _mostrandoAlta = false;
                CrearBaseRecienCreada(existente.Nombre);
            }
        }
        else
        {
            // Administration prepara y migra la base: necesita ser sysadmin. Una credencial SQL de uso diario
            // (softcereal) no alcanza, así que por defecto se administra con el usuario de Windows.
            var integrada = conexion.UseIntegratedSecurity || _administrarConWindows;
            var datos = new AltaDePerfil(
                NombreLibre(catalogo), AltaDePerfil.NormalizarServidor(conexion.Server), catalogo, integrada,
                integrada ? null : conexion.User, integrada ? null : conexion.Password,
                _confiarEnCertificado);
            var resultado = await Ejecutar(linea => _perfiles.Acciones.CrearPerfilAsync(datos, linea));
            Terminar(resultado, $"Perfil {datos.Nombre} creado y en uso.");
            if (resultado?.ExitCode == 0)
            {
                _mostrandoAlta = false;
                // Una base nueva todavía no existe: se crea con db 30, que ya deja los usuarios por dominio. Una que
                // existe (o se acaba de restaurar) se prepara con db adopt.
                if (_baseNueva)
                {
                    CrearBaseRecienCreada(datos.Nombre);
                }
                else
                {
                    PrepararRecienCreado(datos.Nombre);
                }
            }
        }
        if (!_baseNueva)
        {
            Conexiones.UpdateLastDataBase(conexion.Id, catalogo);
        }
    }

    /// <summary>
    /// Deja aprovisionado el perfil recién creado: corre db adopt sobre su base y después lo verifica, todo en la
    /// misma salida. Con Tye corriendo no lo hace y lo avisa: dev.ps1 lo rechazaría.
    /// </summary>
    private void PrepararRecienCreado(string perfil)
    {
        if (PerfilesService.TyeEnEjecucion)
        {
            Informar($"Perfil {perfil} creado, pero sin preparar: detené Tye y volvé a crearlo para que se prepare.", "estado-advertencia");
            return;
        }
        IniciarTarea(TareaDePerfiles.AccionPreparar, AccionesDePerfil.ArgumentosDeAdoptar(), null, perfil,
            $"Perfil {perfil} creado y preparado.",
            $"Perfil {perfil} creado, pero la base no se pudo preparar: la cuenta de Administration tiene que ser sysadmin. Revisá la salida.");
    }

    /// <summary>Nombre de perfil válido para dev.ps1 a partir del catálogo, sin chocar con uno existente.</summary>
    private string NombreLibre(string catalogo)
    {
        var limpio = Regex.Replace(catalogo.ToLowerInvariant(), "[^a-z0-9_-]", "-").Trim('-', '_');
        var raiz = limpio.Length == 0 ? "perfil" : limpio[..Math.Min(limpio.Length, 58)];
        var nombre = raiz;
        for (var i = 2; _lista.Any(p => p.Nombre.Equals(nombre, StringComparison.OrdinalIgnoreCase)) || !LectorDePerfiles.EsNombreValido(nombre); i++)
        {
            nombre = $"{raiz}-{i}";
        }
        return nombre;
    }

    private void NuevaConexion()
    {
        _eliminandoConexion = false;
        if (_editando is not null && _editandoId == 0)
        {
            _editando = null;
        }
        else
        {
            _editandoId = 0;
            _editando = new SavedConnection();
            _estadoPrueba = string.Empty;
        }
    }

    private void ModificarConexion()
    {
        if (ConexionActual() is not { } conexion)
        {
            return;
        }
        _eliminandoConexion = false;
        if (_editando is not null && _editandoId == conexion.Id)
        {
            _editando = null;
        }
        else
        {
            _editandoId = conexion.Id;
            _editando = new SavedConnection
            {
                Server = conexion.Server,
                DataBase = conexion.DataBase,
                User = conexion.User,
                Password = conexion.Password,
                UseIntegratedSecurity = conexion.UseIntegratedSecurity
            };
            _estadoPrueba = string.Empty;
        }
    }

    private void AlternarEliminarConexion()
    {
        _eliminandoConexion = !_eliminandoConexion;
        _editando = null;
    }

    private async Task ProbarConexion()
    {
        if (_editando is null)
        {
            return;
        }
        _probando = true;
        _estadoPrueba = "Probando conexión...";
        _claseEstadoPrueba = "estado-neutro";
        StateHasChanged();
        var editando = _editando;
        var resultado = await Task.Run(() => SQLService.TryGetDatabases(
            new SQLService.ConnectionData(editando.Server, editando.User, editando.Password, editando.UseIntegratedSecurity)));
        _probando = false;
        _estadoPrueba = resultado.IsSuccess ? "Conexión establecida correctamente." : resultado.Error ?? "No se pudo conectar.";
        _claseEstadoPrueba = resultado.IsSuccess ? "estado-exito" : "estado-error";
    }

    private async Task GuardarConexion()
    {
        if (_editando is null)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(_editando.Server))
        {
            _estadoPrueba = "Falta el servidor.";
            _claseEstadoPrueba = "estado-advertencia";
            return;
        }
        if (_editandoId == 0)
        {
            Conexiones.Add(_editando);
        }
        else
        {
            Conexiones.Update(_editandoId, _editando);
        }
        var servidor = _editando.Server;
        _editando = null;
        Recargar();
        Informar("Conexión guardada.", "estado-exito");

        // La recién guardada queda elegida y con sus bases cargadas, lista para elegir la base.
        if ((_editandoId == 0 ? _conexiones.LastOrDefault(c => c.Server == servidor) : ConexionActual()) is { } guardada)
        {
            _conexionElegidaId = guardada.Id;
            await CargarBases(guardada);
        }
    }

    private void EliminarConexion()
    {
        _eliminandoConexion = false;
        if (ConexionActual() is { } conexion)
        {
            Conexiones.Delete(conexion.Id);
            _conexionElegidaId = 0;
            _bases = [];
            _basesHabilitadas = false;
            _baseNueva = false;
            Recargar();
            Informar("Conexión eliminada.", "estado-neutro");
        }
    }

    // --- Acciones con SQL ------------------------------------------------------

    private void Pedir(AccionConSql accion, string? perfil = null)
    {
        _perfilAEliminar = perfil;
        _reemplazo = SiguienteDe(perfil);
        if (accion != AccionConSql.Eliminar && PerfilesService.TyeEnEjecucion)
        {
            Informar("Detené Tye, APIs, sidecars y UI antes de tocar la base: dev.ps1 lo exige.", "estado-advertencia");
            _confirmando = AccionConSql.Ninguna;
        }
        else
        {
            _confirmando = accion;
        }
    }

    private async Task Confirmar()
    {
        var accion = _confirmando;
        _confirmando = AccionConSql.Ninguna;
        switch (accion)
        {
            case AccionConSql.Eliminar when _perfilAEliminar is { } nombre:
                await EliminarPerfil(nombre);
                break;
        }
    }

    /// <summary>
    /// Lanza db adopt o db 30 desacoplado de DevTools: sigue aunque se cierre la aplicación. Al terminar, si esta
    /// pantalla sigue abierta, informa y verifica el perfil (los dos dejan las identidades scc_* en él).
    /// </summary>
    private void IniciarTarea(string accion, IReadOnlyList<string> argumentos, int? total, string? perfil, string exito,
        string error = "dev.ps1 terminó con error: revisá la salida.")
    {
        if (Tarea.Iniciar(accion, perfil ?? string.Empty, argumentos, total))
        {
            _fuenteTarea = true;
            _verificacion = [];
            _alTerminar = (exito, error, perfil);
        }
        else
        {
            Informar("Ya hay una tarea de dev.ps1 corriendo: esperá a que termine.", "estado-advertencia");
        }
    }

    private void AlCambiarLaTarea(object? sender, EventArgs e) => _ = InvokeAsync(() =>
    {
        // La preparación que lanza la restauración arranca sola, quizás con esta pantalla recién abierta: se adopta
        // para mostrar su avance y verificar el perfil al terminar.
        if (!_fuenteTarea && Tarea.Corriendo && Tarea.Estado is { Accion: TareaDePerfiles.AccionPreparar or TareaDePerfiles.AccionCrearBase or TareaDePerfiles.AccionRestaurar } enCurso)
        {
            _fuenteTarea = true;
            _alTerminar ??= ($"{enCurso.Accion}: terminó bien.", $"{enCurso.Accion}: terminó con error, revisá la salida.", enCurso.Perfil);
        }
        StateHasChanged();
    });

    private void AlTerminarLaTarea(object? sender, int codigo) => _ = InvokeAsync(async () =>
    {
        if (_alTerminar is { } fin)
        {
            _alTerminar = null;
            // La salida de la tarea pasa a la salida de la pantalla, para que la verificación se agregue debajo.
            _salida.Reemplazar(Tarea.Texto);
            _fuenteTarea = false;
            _perfiles.NotificarCambio();
            Recargar();
            MenuContextualPerfiles.Sincronizar(_lista);
            Informar(codigo == 0 ? fin.Exito : $"{fin.Error} {Tarea.Error?.Resumen}".TrimEnd(), codigo == 0 ? "estado-exito" : "estado-error");
            if (codigo == 0 && fin.Perfil is { Length: > 0 } perfil)
            {
                await Verificar(perfil, continuar: true);
            }
        }
        StateHasChanged();
    });

    /// <summary>
    /// dev.ps1 rechaza borrar el perfil activo: si es el que está en uso, primero pone en uso el reemplazo elegido
    /// (dev.ps1 use) y recién después lo borra (dev.ps1 profiles remove).
    /// </summary>
    private async Task EliminarPerfil(string nombre)
    {
        var activo = EliminaElActivo;
        var reemplazo = _reemplazo;
        if (activo && reemplazo is null)
        {
            Informar("Es el único perfil configurado: creá o elegí otro antes de borrarlo.", "estado-advertencia");
            return;
        }
        var cambio = activo ? await Ejecutar(linea => _perfiles.Acciones.UsarAsync(reemplazo!, linea)) : null;
        if (activo && cambio?.ExitCode != 0)
        {
            Terminar(cambio, string.Empty);
            return;
        }
        Terminar(
            await Ejecutar(linea => _perfiles.Acciones.EliminarAsync(nombre, linea), continuar: activo),
            activo
                ? $"Perfil {nombre} eliminado; quedó en uso {reemplazo}. Reiniciá Tye, sidecars y UI si estaban corriendo."
                : $"Perfil {nombre} eliminado. La base y los usuarios SQL se conservan.");
    }

    /// <summary>Corre una acción de dev.ps1 en la salida en vivo. No la despliega: eso lo decide el usuario con el ojo.</summary>
    private Task<ProcessRunner.ProcessResult?> Ejecutar(
        Func<Action<string, bool>, Task<ProcessRunner.ProcessResult>> accion, bool continuar = false)
    {
        return _salida.Ejecutar(accion, continuar);
    }

    private void Terminar(ProcessRunner.ProcessResult? resultado, string exito)
    {
        _perfiles.NotificarCambio();
        Recargar();
        MenuContextualPerfiles.Sincronizar(_lista);
        Informar(resultado?.ExitCode == 0 ? exito : "dev.ps1 terminó con error: revisá la salida.",
            resultado?.ExitCode == 0 ? "estado-exito" : "estado-error");
    }


    private static string Estado(PerfilDeDesarrollo perfil) =>
        perfil.Estado != EstadoDelPerfil.Configurado ? PerfilesService.DescribirEstado(perfil.Estado)
        : perfil.Aprovisionado ? "aprovisionado"
        : "sin identidades";

    private void Informar(string texto, string clase) => Barra.Informar(texto, clase);

    public void Dispose()
    {
        _perfiles.Cambio -= AlCambiarLosPerfiles;
        Tarea.Cambio -= AlCambiarLaTarea;
        Tarea.Terminada -= AlTerminarLaTarea;
        Barra.Limpiar();
    }
}
