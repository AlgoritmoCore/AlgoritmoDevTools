using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Actualizaciones;

public sealed record TagPublicado(string Ref, string Version, string Commit);
public sealed record ReferenciaSql(string Server, string Database, string? Version, string Status, string Message, string? Commit, string? Profile);
public sealed record SqlPersonalizado(string Mode, string Position, string Path);
public sealed record EdicionDeOperacion(string Id, string Token, string Object, bool Include, SqlPersonalizado? Script);
public sealed record EvidenciaSql(string Family, string Object, string? Before, string? After, JsonElement Difference);
public sealed record DecisionDeCollation(string Policy, string Candidate);
public sealed record OperacionDelPlan(string Id, string Token, string Family, string Object, string Action, int Phase,
    string Status, bool Included, SqlPersonalizado? Script, string? Proposal, EvidenciaSql[] Evidence, string[] Problems,
    DecisionDeCollation? Collation = null);
public sealed record ProblemaDelPlan(string Object, string Message);
public sealed record BaseDeEnsayoConservada(string Server, string Database);
public sealed record DiagnosticoSql(string Code, string Message, string? Object, string? Expected, string? Actual, int? SqlNumber);
public sealed record ResultadoDeEnsayo(bool Ok, string Message, string? Database, string? Version, string? ErrorCode = null,
    BaseDeEnsayoConservada? RetainedDatabase = null, DiagnosticoSql? Diagnostic = null, string? Scope = null);
public sealed record ConexionDeReferencia(string Server, string Database);
public sealed record OrigenDelPlan(string Version, string? Commit = null, ConexionDeReferencia? Endpoint = null);
public sealed record CommitDelCheckout(string Version, string Commit, string Rama);
public sealed record ActaDePreparacion(string Version, string Commit, string Database, string Server, string? SourceMode = null);
public sealed record ArchivoEnsayado(string Path, string Sha256);
public sealed record ResultadoDeGit(bool Requested, string Status, string? Branch, ArchivoEnsayado[] Files, string? Error);
public sealed record EtapaDeEnsayo(int Sequence, string Stage, string Status, string Message, JsonElement Details);
public sealed record DiferenciaDeInstalacion(string Category, string Object, string Change, string? Detail);
public sealed record ValidacionDeInstalacion(bool Ok, string? SqlSha256, string? ReferenceDatabase,
    int DifferenceCount, DiferenciaDeInstalacion[] Differences);
public sealed record EnsayoRegistrado(EstadoDeEjecucion Estado, ResultadoDeActualizacion? Datos, int Codigo,
    string[]? Argumentos)
{
    public bool Aprobado => Datos?.Trial?.Ok == true || (Codigo == 0 && Datos?.Ok == true);
    public bool PendienteDeGit => Aprobado && Datos?.Git?.Status == "failed";

    public string? AlcanceDelFalloPrevioAlEnsayo(string? plan, string? huella)
    {
        if (Codigo == 0 || Datos is not { Trial: null, Error.Length: > 0 } ||
            Argumentos is null || !Argumentos.Contains("-UseCurrentSql", StringComparer.OrdinalIgnoreCase) ||
            string.IsNullOrEmpty(plan) || string.IsNullOrEmpty(huella))
            return null;

        var planSolicitado = PlanesDeActualizacionService.OpcionDeEnsayo(Argumentos, "-Plan");
        var huellaSolicitada = PlanesDeActualizacionService.OpcionDeEnsayo(Argumentos, "-ExpectedSha256");
        if (!string.Equals(plan, planSolicitado, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(huella, huellaSolicitada, StringComparison.OrdinalIgnoreCase))
            return null;

        return Argumentos.Contains("-Integral", StringComparer.OrdinalIgnoreCase) ? "integral" : "independent";
    }
}
public sealed record HistorialDeEnsayos(EnsayoRegistrado? Ultimo, EnsayoRegistrado? Entrega,
    BaseDeEnsayoConservada? UltimaBaseConservada = null);
public sealed record PasoSqlGeneral(string Path, string Position, string? Sha256 = null);
public sealed record PasoDeVersion(string Id, string Label, bool Included, string? Source, string? Commit, string? Sha256, string? Sql);
public sealed record EdicionDelPlan(IReadOnlyCollection<EdicionDeOperacion> Edits,
    string? DataStepsToken, IReadOnlyCollection<PasoSqlGeneral>? DataSteps,
    string? CatalogStepsToken, IReadOnlyDictionary<string, bool>? CatalogSteps);
public sealed record SeleccionDeConsolidacion(string Rama, string Version, string? Acta, string PerfilInstalacion, string PerfilEnsayo,
    bool PrepararActualizador = true, bool PrepararInstalador = true, string? ReferenciaDeEnsayo = null, bool EnsayoIntegral = false, string? UltimaCopiaAplicada = null, bool ValidarConCopiaLocal = false);

public sealed record PublicacionSql(string Status, string? Tag, string? Remote, string? Message);
public sealed record RevisionEnsayada(ResultadoDeEnsayo Result, string Sha256, string? Mode, string? StageError, string? PlanSha256 = null);
public sealed record InstalacionAcreditada(string Path, string Manifest, string? Sha256, string? ExcludeCatalogs,
    ResultadoDeActualizacion? Result, string? LastFailure, ResultadoDeGit? Git, ResultadoDeGit? Staged,
    bool Current, bool StagedCurrent, string? GeneratedSha256 = null, string? SourceCommit = null, PasoDeVersion[]? VersionSteps = null,
    ValidacionDeInstalacion? LastValidation = null)
{
    public bool SqlEditado => Sha256 is not null && !string.Equals(Sha256, GeneratedSha256, StringComparison.OrdinalIgnoreCase);
}
public sealed record EstadoDeConsolidacion(string Version, string Branch, string? TargetCommit, OrigenDelPlan? Source,
    PublicacionSql Publication, string Plan, string Path, string? Sha256, string? GeneratedSha256,
    RevisionEnsayada? Trial, bool Current, ResultadoDeGit? Git, ResultadoDeGit? Staged, bool StagedCurrent,
    InstalacionAcreditada Installation, string? PlanSha256 = null, string? GeneratedPlanSha256 = null,
    bool CollationMigrationRequired = false, DateTimeOffset? ResetAt = null, bool TargetRevisionCurrent = false)
{
    public bool PuedeRegenerarConCheckout(CommitDelCheckout checkout)
    {
        if (Publication.Status != "unpublished" || checkout.Version != Version || checkout.Rama != Branch
            || string.IsNullOrEmpty(TargetCommit)
            || string.Equals(TargetCommit, checkout.Commit, StringComparison.OrdinalIgnoreCase))
            return false;

        // Core examina todos los commits del rango. Un ensayo reciente por sí solo
        // no demuestra que el destino del plan siga representando el código actual.
        var instalacionVigente = Installation.Current
            && string.Equals(Installation.SourceCommit, TargetCommit, StringComparison.OrdinalIgnoreCase);
        var saltoVigente = Current && Trial?.Result?.Ok == true;
        return !TargetRevisionCurrent || !(instalacionVigente || saltoVigente);
    }

    public bool SqlEditado => Sha256 is not null && !string.Equals(Sha256, GeneratedSha256, StringComparison.OrdinalIgnoreCase);
}

public sealed record CambioDeReinicio(string Path, string? CheckoutAction, string? IndexAction, bool LocalState);
public sealed record VistaDeReinicio(string Version, string Branch, string Head, bool KeepPlan, string Token,
    CambioDeReinicio[] Changes, string? Backup, DateTimeOffset? AppliedAt);

public sealed class ResultadoDeActualizacion
{
    public VistaDeReinicio? Reset { get; init; }
    public TagPublicado[] Tags { get; init; } = [];
    public ReferenciaSql[] References { get; init; } = [];
    public OperacionDelPlan[] Operations { get; init; } = [];
    public string[] Conflicts { get; init; } = [];
    public ProblemaDelPlan[] Problems { get; init; } = [];
    public string? Error { get; init; }
    public string? Message { get; init; }
    public string? ErrorCode { get; init; }
    public string? Path { get; init; }
    public OrigenDelPlan? Source { get; init; }
    public string? TargetVersion { get; init; }
    public string? TargetCommit { get; init; }
    public string? Mode { get; init; }
    public string? SourceMode { get; init; }
    public string? DraftId { get; init; }
    public string? StageError { get; init; }
    public string? ExcludeCatalogs { get; init; }
    public PasoSqlGeneral[] DataSteps { get; init; } = [];
    public string? DataStepsToken { get; init; }
    public Dictionary<string, bool> CatalogSteps { get; init; } = [];
    public string? CatalogStepsToken { get; init; }
    public PasoDeVersion[] VersionSteps { get; init; } = [];
    public string? Version { get; init; }
    public string? Manifest { get; init; }
    public string? Plan { get; init; }
    public string? PlanSha256 { get; init; }
    public ArchivoEnsayado[] Scripts { get; init; } = [];
    public string? Report { get; init; }
    public string? Log { get; init; }
    public string? Profile { get; init; }
    public string? Server { get; init; }
    public string? Remote { get; init; }
    public string? Database { get; init; }
    public string? Commit { get; init; }
    public string? Sql { get; init; }
    public string? Sha256 { get; init; }
    public bool Prepared { get; init; }
    public bool Building { get; init; }
    public bool Sealed { get; init; }
    public bool Ok { get; init; }
    public ResultadoDeEnsayo? Trial { get; init; }
    public DiagnosticoSql? Diagnostic { get; init; }
    public ValidacionDeInstalacion? Validation { get; init; }
    public ResultadoDeGit? Git { get; init; }
    public EtapaDeEnsayo[] Stages { get; init; } = [];
}

public sealed class PlanesDeActualizacionService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
    private sealed record RegistroDeSeguimiento(EstadoDeEjecucion? Estado, string[]? Argumentos, string? Version, string? Rama, string? Head);
    private readonly LanzadorDevPs1 _lanzador = new();
    public const string AccionPreparar = "Preparar y sellar referencia";
    public const string AccionPrepararInstalacion = "Crear base para generar install.sql";
    public const string AccionPrepararSinSello = "Preparar base en escritura";
    public const string AccionSellar = "Sellar referencia preparada";
    public const string AccionEnsayar = "Ensayar plan de actualización";
    public const string AccionTraerReferencia = "Traer referencia a localhost";
    public const string AccionInstalar = "Generar y ensayar instalación";

    private static string CarpetaDeSeguimiento => Path.Combine(EjecucionDesacoplada.Carpeta, "sql",
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(RutasDeTrabajo.AlgoritmoCore).ToUpperInvariant()))));

    public static async Task<CommitDelCheckout> LeerCheckout(CancellationToken cancelacion)
    {
        var raiz = RutasDeTrabajo.AlgoritmoCore;
        return await Task.Run(() =>
        {
            var revision = ProcessRunner.RunProcess("git", ["rev-parse", "--verify", "HEAD"], raiz, cancelacion);
            var sha = revision.StdOut.Trim();
            if (revision.ExitCode != 0 || sha.Length == 0)
                throw new InvalidOperationException("No se pudo identificar el commit del checkout de Core.");
            var documento = ProcessRunner.RunProcess("git", ["show", $"{sha}:version.json"], raiz, cancelacion);
            using var json = JsonDocument.Parse(documento.ExitCode == 0 ? documento.StdOut : "{}");
            if (!json.RootElement.TryGetProperty("version", out var valor) || valor.GetString() is not { Length: > 0 } version)
                throw new InvalidOperationException("El commit del checkout de Core no tiene una versión válida.");
            var rama = ProcessRunner.RunProcess("git", ["branch", "--show-current"], raiz, cancelacion);
            return new CommitDelCheckout(version, sha, rama.StdOut.Trim());
        }, cancelacion);
    }

    public static ActaDePreparacion LeerActa(string ruta)
    {
        var acta = JsonSerializer.Deserialize<ActaDePreparacion>(File.ReadAllText(ruta), Json);
        if (acta is null || !Version.TryParse(acta.Version, out var version) || version.Build < 0 || version.Revision >= 0
            || string.IsNullOrWhiteSpace(acta.Commit)
            || string.IsNullOrWhiteSpace(acta.Server) || string.IsNullOrWhiteSpace(acta.Database))
            throw new InvalidOperationException("El archivo no contiene los datos de un acta de preparación.");
        return acta;
    }

    public Task<(int Codigo, ResultadoDeActualizacion? Datos)> Ejecutar(
        IReadOnlyList<string> argumentos, Action<string> consola, CancellationToken cancelacion,
        EdicionDelPlan? ediciones = null) => Ejecutar<ResultadoDeActualizacion>(argumentos, consola, cancelacion, ediciones);

    public Task<(int Codigo, EstadoDeConsolidacion? Datos)> ConsultarEntrega(string version, Action<string> consola,
        CancellationToken cancelacion, bool autenticarGit = false) =>
        Ejecutar<EstadoDeConsolidacion>(autenticarGit
            ? ["db", "delivery-status", "-Version", version, "-InteractiveGit"]
            : ["db", "delivery-status", "-Version", version], consola, cancelacion);

    public static IReadOnlyList<string> ArgumentosParaEnsayarSqlActual(string plan, string huella, string perfil, bool agregarAGit,
        bool conservarBase = false, string? referencia = null, bool integral = false)
    {
        var argumentos = new List<string> { "db", "test-upgrade", "-Plan", plan, "-UseCurrentSql", "-ExpectedSha256", huella };
        if (perfil.Length > 0) argumentos.AddRange(["-Profile", perfil]);
        if (integral) argumentos.Add("-Integral");
        if (!string.IsNullOrWhiteSpace(referencia)) argumentos.AddRange(["-TrialReference", referencia.Trim()]);
        if (agregarAGit) argumentos.Add("-Stage");
        if (conservarBase) argumentos.Add("-KeepTrialDatabase");
        return argumentos;
    }

    public static bool EsServidorDeReferenciaLocal(string? servidor) => servidor is not null
        && System.Text.RegularExpressions.Regex.IsMatch(servidor,
            @"\A(?:(?:tcp:)?(?:localhost|127\.0\.0\.1|\[::1\])(?:,\d{1,5})?|(?:\.|localhost)\\[a-zA-Z0-9_]{1,16})\z",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static IReadOnlyList<string> ArgumentosParaTraerReferencia(string plan, string huellaPlan, string perfil, string servidor, string? referencia)
    {
        var argumentos = new List<string>
        {
            "db", "copy-upgrade-reference", "-Plan", plan, "-Profile", perfil, "-ExpectedPlanSha256", huellaPlan, "-ExpectedServer", servidor
        };
        if (!string.IsNullOrWhiteSpace(referencia)) argumentos.AddRange(["-TrialReference", referencia.Trim()]);
        return argumentos;
    }

    public static string? OpcionDeEnsayo(IReadOnlyList<string>? argumentos, string opcion)
    {
        if (argumentos is null) return null;
        for (var indice = 0; indice < argumentos.Count - 1; indice++)
        {
            if (string.Equals(argumentos[indice], opcion, StringComparison.OrdinalIgnoreCase))
                return argumentos[indice + 1];
        }
        return null;
    }

    private async Task<(int Codigo, T? Datos)> Ejecutar<T>(
        IReadOnlyList<string> argumentos, Action<string> consola, CancellationToken cancelacion, EdicionDelPlan? ediciones = null)
    {
        var resultado = Path.Combine(Path.GetTempPath(), $"scc-upgrade-{Guid.NewGuid():N}.json");
        var lote = Path.Combine(Path.GetTempPath(), $"scc-upgrade-edit-{Guid.NewGuid():N}.json");
        try
        {
            var args = new List<string>(argumentos) { "-Result", resultado };
            if (ediciones is not null)
            {
                // En una edición por objeto, script=null retira el SQL personalizado guardado.
                var solicitud = new Dictionary<string, object> { ["edits"] = ediciones.Edits.Select(edicion => new
                {
                    edicion.Id, edicion.Token, edicion.Object, edicion.Include,
                    script = JsonSerializer.SerializeToElement(edicion.Script, Json)
                }).ToArray() };
                if (ediciones.DataSteps is not null && ediciones.DataStepsToken is not null)
                {
                    solicitud["dataSteps"] = ediciones.DataSteps;
                    solicitud["dataStepsToken"] = ediciones.DataStepsToken;
                }
                if (ediciones.CatalogSteps is not null && ediciones.CatalogStepsToken is not null)
                {
                    solicitud["catalogSteps"] = ediciones.CatalogSteps;
                    solicitud["catalogStepsToken"] = ediciones.CatalogStepsToken;
                }
                await File.WriteAllTextAsync(lote, JsonSerializer.Serialize(solicitud, Json), cancelacion);
                args.AddRange(["-Edit", lote]);
            }
            var ejecucion = await _lanzador.EjecutarAsync(args, (linea, _) => consola(linea), cancelacion,
                requierePowerShell7: true);
            return (ejecucion.ExitCode, File.Exists(resultado)
                ? JsonSerializer.Deserialize<T>(File.ReadAllText(resultado), Json)
                : default);
        }
        finally
        {
            File.Delete(lote);
            File.Delete(resultado);
        }
    }

    public EstadoDeEjecucion IniciarDesacoplado(string accion, string perfil, IReadOnlyList<string> argumentos,
        string? version = null, string? rama = null, string? head = null)
    {
        if (EjecucionDesacoplada.EnCurso() is not null)
        {
            throw new InvalidOperationException("Hay una operación de SQL en curso.");
        }
        var carpeta = CarpetaDeSeguimiento;
        Directory.CreateDirectory(carpeta);
        var esEnsayo = !EsPreparacion(accion);
        var estado = EjecucionDesacoplada.Iniciar(accion, perfil, argumentos, total: null,
            lanzar: log =>
            {
                var resultado = log + ".json";
                if (Path.Exists(resultado))
                    throw new IOException("Ya existe el archivo de resultado de la operación.");
                return LanzadorDevPs1.IniciarDesacoplado(
                    esEnsayo ? [.. argumentos, "-ProgressJson", "-Result", resultado] : [.. argumentos, "-Result", resultado],
                    log, capturarProgreso: esEnsayo, requierePowerShell7: true);
            },
            identificadorLog: $"-{Guid.NewGuid():N}");
        var registro = new RegistroDeSeguimiento(estado,
            esEnsayo || accion == AccionPrepararInstalacion ? argumentos.ToArray() : null, version, rama, head);
        File.WriteAllText(Path.Combine(carpeta, Path.GetFileName(estado.Log) + ".json"), JsonSerializer.Serialize(registro, Json));
        return estado;
    }

    public static bool EsPreparacion(string accion) => accion is AccionPreparar or AccionPrepararInstalacion or AccionPrepararSinSello or AccionSellar;

    public static EstadoDeEjecucion? Actual(string version, string rama, string head)
    {
        if (EjecucionDesacoplada.Actual() is not { } estado ||
            !(EsPreparacion(estado.Accion) || estado.Accion is AccionEnsayar or AccionInstalar or AccionTraerReferencia)) return null;
        try
        {
            var registro = LeerSeguimiento(estado);
            return registro is not null && registro.Version == version && registro.Rama == rama && registro.Head == head ? estado : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static bool CopiaDeReferenciaVigente(EstadoDeEjecucion estado, string version, string rama, string head,
        string plan, string huella)
    {
        try
        {
            var registro = LeerSeguimiento(estado);
            return registro is not null && registro.Version == version && registro.Rama == rama && registro.Head == head
                && string.Equals(OpcionDeEnsayo(registro.Argumentos, "-Plan"), plan, StringComparison.OrdinalIgnoreCase)
                && string.Equals(OpcionDeEnsayo(registro.Argumentos, "-ExpectedPlanSha256"), huella, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    public static string? CatalogoEnPreparacion(EstadoDeEjecucion estado)
    {
        try
        {
            if (LeerSeguimiento(estado)?.Argumentos is not { } argumentos) return null;
            var indice = Array.IndexOf(argumentos, "-Database");
            return indice >= 0 && indice + 1 < argumentos.Length ? argumentos[indice + 1] : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static RegistroDeSeguimiento? LeerSeguimiento(EstadoDeEjecucion estado)
    {
        var ruta = Path.Combine(CarpetaDeSeguimiento, Path.GetFileName(estado.Log) + ".json");
        return File.Exists(ruta) ? JsonSerializer.Deserialize<RegistroDeSeguimiento>(File.ReadAllText(ruta), Json) : null;
    }

    public static HistorialDeEnsayos Historial(string accion, string version, string rama, string head, DateTimeOffset? desde = null)
    {
        var carpeta = CarpetaDeSeguimiento;
        if (!Directory.Exists(carpeta)) return new(null, null);
        EnsayoRegistrado? ultimo = null;
        EnsayoRegistrado? entrega = null;
        BaseDeEnsayoConservada? ultimaBaseConservada = null;
        foreach (var archivo in Directory.EnumerateFiles(carpeta, "*.log.json").OrderByDescending(File.GetLastWriteTimeUtc))
        {
            try
            {
                var contenido = File.ReadAllText(archivo);
                var registro = JsonSerializer.Deserialize<RegistroDeSeguimiento>(contenido, Json);
                var estado = registro?.Estado ?? JsonSerializer.Deserialize<EstadoDeEjecucion>(contenido, Json);
                if (estado?.Accion != accion || EjecucionDesacoplada.CodigoDeSalida(estado) is not { } codigo) continue;
                if (registro is null || registro.Rama != rama || registro.Version != version || registro.Head != head) continue;
                if (desde is { } reinicio && new DateTimeOffset(estado.Inicio) <= reinicio) continue;
                if (registro.Argumentos?.Contains("-GenerateOnly", StringComparer.OrdinalIgnoreCase) == true) continue;
                if (entrega is not null && registro.Argumentos?.Contains("-KeepTrialDatabase", StringComparer.OrdinalIgnoreCase) != true) continue;
                var datos = Resultado(estado);
                var ensayo = new EnsayoRegistrado(estado, datos, codigo, registro?.Argumentos);
                ultimo ??= ensayo;
                if (ensayo.Aprobado) entrega ??= ensayo;
                ultimaBaseConservada ??= datos?.Trial?.RetainedDatabase;
                if (entrega is not null && ultimaBaseConservada is not null) break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Una entrada incompleta no impide retomar las demás.
            }
        }
        return new(ultimo, entrega, ultimaBaseConservada);
    }

    public static SeleccionDeConsolidacion? Seleccion(string rama, string? version = null) =>
        Selecciones().FirstOrDefault(item => item.Rama == rama && (version is null || item.Version == version));

    public static void GuardarSeleccion(SeleccionDeConsolidacion seleccion)
    {
        var ruta = Path.Combine(CarpetaDeSeguimiento, "seleccion.json");
        var otras = Selecciones().Where(item => item.Rama != seleccion.Rama || item.Version != seleccion.Version);
        Directory.CreateDirectory(CarpetaDeSeguimiento);
        var temporal = ruta + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporal, JsonSerializer.Serialize(otras.Prepend(seleccion), Json));
            File.Move(temporal, ruta, overwrite: true);
        }
        finally { File.Delete(temporal); }
    }

    private static SeleccionDeConsolidacion[] Selecciones()
    {
        try
        {
            var ruta = Path.Combine(CarpetaDeSeguimiento, "seleccion.json");
            return File.Exists(ruta) ? JsonSerializer.Deserialize<SeleccionDeConsolidacion[]>(File.ReadAllText(ruta), Json) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public static ResultadoDeActualizacion? Resultado(EstadoDeEjecucion estado)
    {
        try { return LeerResultado(estado.Log + ".json"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static string LeerRegistro(EstadoDeEjecucion estado)
    {
        var posicion = 0L;
        var salida = EjecucionDesacoplada.LeerDesde(estado, ref posicion);
        var diagnostico = LeerStderr(estado);
        return diagnostico.Length == 0 ? salida : salida + Environment.NewLine + diagnostico;
    }

    public static (EtapaDeEnsayo[] Etapas, DateTime? Actualizado) Progreso(
        EstadoDeEjecucion estado, ResultadoDeActualizacion? resultado = null)
    {
        if (resultado?.Stages is { Length: > 0 } etapas)
        {
            return (etapas, File.GetLastWriteTime(estado.Log + ".json"));
        }

        var avance = new Dictionary<string, EtapaDeEnsayo>();
        using var lineas = new StringReader(LeerStderr(estado));
        const string prefijo = "[ETAPA] ";
        while (lineas.ReadLine() is { } linea)
        {
            if (!linea.StartsWith(prefijo, StringComparison.Ordinal)) continue;
            try
            {
                var etapa = JsonSerializer.Deserialize<EtapaDeEnsayo>(linea[prefijo.Length..], Json);
                if (etapa is { Sequence: > 0, Stage.Length: > 0, Status.Length: > 0, Message.Length: > 0 }
                    && (!avance.TryGetValue(etapa.Stage, out var anterior) || etapa.Sequence > anterior.Sequence))
                {
                    avance[etapa.Stage] = etapa;
                }
            }
            catch (JsonException)
            {
                // El proceso puede estar escribiendo la última línea mientras se consulta el avance.
            }
        }
        return (avance.Values.OrderBy(etapa => etapa.Sequence).ToArray(),
            avance.Count == 0 ? null : File.GetLastWriteTime(estado.Log + ".stderr"));
    }

    private static string LeerStderr(EstadoDeEjecucion estado)
    {
        try
        {
            using var archivo = new FileStream(estado.Log + ".stderr", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var lector = new StreamReader(archivo, Encoding.UTF8);
            return lector.ReadToEnd();
        }
        catch (IOException) { return ""; }
    }

    public static string? ComprobarEntrega(ResultadoDeActualizacion datos, bool instalacion)
    {
        try
        {
            if (!Coincide(datos.Path, datos.Sha256)) return "El SQL ya no coincide con la huella del ensayo.";
            if (instalacion)
            {
                if (datos.Manifest is null || !File.Exists(datos.Manifest)) return "Falta el manifiesto de instalación.";
                using var json = JsonDocument.Parse(File.ReadAllText(datos.Manifest));
                var manifest = json.RootElement;
                var ensayo = manifest.GetProperty("trial");
                if (manifest.GetProperty("file").GetString() != Path.GetFileName(datos.Path)
                    || manifest.GetProperty("version").GetString() != datos.Version
                    || manifest.GetProperty("sourceCommit").GetString() != datos.Commit
                    || !MismaHuella(manifest.GetProperty("sha256").GetString(), datos.Sha256)
                    || !ensayo.GetProperty("ok").GetBoolean() || ensayo.GetProperty("version").GetString() != datos.Version
                    || !MismaHuella(ensayo.GetProperty("sha256").GetString(), datos.Sha256))
                    return "El manifiesto ya no coincide con la instalación ensayada.";
            }
            else
            {
                if (!Coincide(datos.Plan, datos.PlanSha256)) return "El plan ya no coincide con el que se ensayó.";
                foreach (var script in datos.Scripts)
                {
                    if (!Coincide(Path.Combine(RutasDeTrabajo.AlgoritmoCore, script.Path), script.Sha256))
                        return $"El archivo {script.Path} ya no coincide con el que se ensayó.";
                }
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return "No se pudo verificar el archivo de entrega o su documentación.";
        }
    }

    private static bool Coincide(string? ruta, string? sha)
    {
        if (ruta is null || sha is null || !File.Exists(ruta)) return false;
        using var archivo = File.OpenRead(ruta);
        return MismaHuella(Convert.ToHexString(SHA256.HashData(archivo)), sha);
    }

    private static bool MismaHuella(string? izquierda, string? derecha) =>
        izquierda is not null && string.Equals(izquierda, derecha, StringComparison.OrdinalIgnoreCase);

    public static string? HuellaDeArchivo(string? ruta)
    {
        try
        {
            if (ruta is null) return null;
            using var archivo = File.OpenRead(ruta);
            return Convert.ToHexString(SHA256.HashData(archivo));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static ResultadoDeActualizacion? LeerResultado(string ruta) =>
        File.Exists(ruta) ? JsonSerializer.Deserialize<ResultadoDeActualizacion>(File.ReadAllText(ruta), Json) : null;
}
