using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>
/// Resultado de un chequeo de Seguridad: Ok null cuando no se pudo revisar (no es un error). Con
/// <paramref name="HayQueCompilar"/> el catálogo del código cambió y el Seguridad que corre tiene el de antes: «Actualizar
/// Seguridad» no lo arregla, porque publica en la base lo que compila el actualizador y no lo que tiene el API.
/// </summary>
public sealed record EstadoDeSeguridad(bool? Ok, string Detalle, bool HayQueCompilar = false);

/// <summary>Los permisos del usuario de las pruebas sobre lo publicado en la base local.</summary>
public sealed record PermisosDelUsuario(bool? Ok, string Detalle, IReadOnlyList<string> Faltan, bool TieneAdministradorGeneral);

/// <summary>
/// Seguridad en la base local, para que una tanda no falle por algo que no es de la pantalla: si está publicado el
/// catálogo de autorización que espera el Seguridad compilado (si no, el menú da 500 y la app se queda en "Preparando su
/// espacio de trabajo") y si el usuario de las pruebas tiene todas las funcionalidades (si no, la pantalla abre con "No
/// tiene acceso a esta funcionalidad").
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static partial class SeguridadLocal
{
    private const string Dll = "Algoritmo.Seguridad.Infrastructure.dll";
    // El catálogo del código viaja incrustado en la DLL tal cual (Algoritmo.Seguridad.Infrastructure.csproj).
    private const string RecursoDelCatalogo = "Autorizacion.Catalogo.json";
    private const string RolGeneral = "ADMINISTRADOR_GENERAL";

    // El SQL de publicación va embebido como texto en la DLL y declara la huella que instala.
    [GeneratedRegex(@"@huella nvarchar\(64\)=N'([0-9A-F]{64})'")]
    private static partial Regex HuellaDelArtefacto();

    public static string RepoBack(ConfiguracionDePruebas configuracion) =>
        Path.GetFullPath(Path.Combine(configuracion.Raiz, configuracion.Repos.GetValueOrDefault("back") ?? @"..\AlgoritmoCore"));

    // ── Catálogo ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Si el Seguridad que levanta Tye sirve con la base local: primero, que su build tenga el catálogo del código
    /// (<c>CatalogoAutorizacion.json</c> cambia con las ramas y no se recompila solo); después, que la base tenga
    /// publicado el catálogo de ese build.
    /// </summary>
    public static async Task<EstadoDeSeguridad> CatalogoAsync(ConfiguracionDePruebas configuracion, CancellationToken cancelacion = default)
    {
        var back = RepoBack(configuracion);
        var (esperada, dll, compilado) = LeerBuild(back);
        if (esperada is null)
        {
            return new(null, dll is null
                ? $"No hay un build de Seguridad en {back}: compilá Algoritmo.Seguridad.API."
                : $"{dll.FullName} no trae la huella del catálogo.");
        }
        if (CatalogoSinCompilar(compilado, CatalogoDelCodigo(back), dll!.LastWriteTime) is { } sinCompilar)
        {
            return new(false, sinCompilar, HayQueCompilar: true);
        }

        string instalada;
        try
        {
            instalada = (await new BaseLocal(configuracion.BaseLocal).ConsultarAsync(
                "SELECT TOP 1 HuellaContenido FROM Seguridad.PublicacionCatalogo ORDER BY Id DESC", cancelacion)).Trim();
        }
        catch (Exception ex)
        {
            return new(null, $"No se pudo leer Seguridad.PublicacionCatalogo: {ex.Message}");
        }

        var corta = esperada[..8];
        if (instalada.Equals(esperada, StringComparison.OrdinalIgnoreCase))
        {
            return new(true, $"Publicado el del build ({corta}…).");
        }
        return new(false, $"El build de Seguridad espera el catálogo {corta}… y la base {configuracion.BaseLocal.Base} tiene "
            + (instalada.Length == 0 ? "ninguno" : $"{instalada[..Math.Min(8, instalada.Length)]}…")
            + ": el menú va a fallar. Actualizalo con «Actualizar Seguridad».");
    }

    /// <summary>
    /// La DLL más nueva del API de Seguridad (la que levanta Tye): la huella del catálogo que publica su SQL y el
    /// catálogo que trae incrustado. Todo null si no hay build.
    /// </summary>
    private static (string? Huella, FileInfo? Dll, byte[]? Catalogo) LeerBuild(string back)
    {
        var bin = Path.Combine(back, "Microservicios", "Seguridad", "Algoritmo.Seguridad.API", "bin");
        if (!Directory.Exists(bin))
        {
            return (null, null, null);
        }
        var dll = Directory.EnumerateFiles(bin, Dll, SearchOption.AllDirectories)
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();
        if (dll is null)
        {
            return (null, null, null);
        }
        // Con FileShare.ReadWrite: la DLL está en uso por el API que corre.
        byte[] bytes;
        using (var flujo = new FileStream(dll.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var memoria = new MemoryStream())
        {
            flujo.CopyTo(memoria);
            bytes = memoria.ToArray();
        }
        var coincidencia = HuellaDelArtefacto().Match(Encoding.Latin1.GetString(bytes));
        return (coincidencia.Success ? coincidencia.Groups[1].Value : null, dll, RecursoIncrustado(bytes, RecursoDelCatalogo));
    }

    /// <summary>El catálogo de autorización del código, del que el build de Seguridad genera el SQL que publica.</summary>
    public static string CatalogoDelCodigo(string back) => Path.Combine(back, "Microservicios", "Seguridad",
        "Algoritmo.Seguridad.Infrastructure", "DataBases", "Seeding", "Autorizacion", "CatalogoAutorizacion.json");

    /// <summary>
    /// El motivo si el catálogo del código no es el que trae el build (byte por byte: el build lo incrusta tal cual), o
    /// null si es el mismo o no se puede comparar (un build anterior sin el recurso, o el archivo que no está).
    /// </summary>
    internal static string? CatalogoSinCompilar(byte[]? compilado, string archivoDelCodigo, DateTime build)
    {
        if (compilado is null || !File.Exists(archivoDelCodigo))
        {
            return null;
        }
        byte[] codigo;
        try
        {
            codigo = File.ReadAllBytes(archivoDelCodigo);
        }
        catch (IOException)
        {
            return null;
        }
        if (codigo.AsSpan().SequenceEqual(compilado))
        {
            return null;
        }
        return $"El catálogo de autorización del código ({Path.GetFileName(archivoDelCodigo)}, cambiado el "
            + $"{File.GetLastWriteTime(archivoDelCodigo):dd/MM HH:mm}) no es el que tiene compilado el Seguridad que corre (build del "
            + $"{build:dd/MM HH:mm}): al entrar, el menú falla y la app se cae. Compilá Algoritmo.Seguridad.API y reiniciá «seguridad» "
            + "en Tye; después, «Actualizar» publica el catálogo nuevo en la base.";
    }

    /// <summary>Un recurso incrustado de una DLL .NET, leído sin cargarla; null si no lo tiene o no es una DLL .NET.</summary>
    internal static byte[]? RecursoIncrustado(byte[] dll, string nombre)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(dll), PEStreamOptions.PrefetchEntireImage);
            if (!pe.HasMetadata || pe.PEHeaders.CorHeader is not { } cor)
            {
                return null;
            }
            var metadatos = pe.GetMetadataReader();
            foreach (var manejador in metadatos.ManifestResources)
            {
                var recurso = metadatos.GetManifestResource(manejador);
                // Implementation nil: el recurso está en esta misma DLL, en el directorio de recursos del encabezado CLI.
                if (!recurso.Implementation.IsNil || !metadatos.StringComparer.Equals(recurso.Name, nombre))
                {
                    continue;
                }
                var lector = pe.GetSectionData(cor.ResourcesDirectory.RelativeVirtualAddress + (int)recurso.Offset).GetReader();
                return lector.ReadBytes(lector.ReadInt32());
            }
        }
        catch (BadImageFormatException)
        {
        }
        return null;
    }

    // ── Permisos ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Las funcionalidades activas que ninguno de los roles del usuario concede (al menos una acción sin conceder). El
    /// usuario es el del login automático: login y nombre del grupo económico como lo pide el login (<c>Directorio.GrupoEconomico.Nombre</c>, o su <c>Codigo</c>).
    /// </summary>
    public static async Task<PermisosDelUsuario> PermisosAsync(ConfiguracionDePruebas configuracion, string? usuario, string? grupo, CancellationToken cancelacion = default)
    {
        if (string.IsNullOrWhiteSpace(usuario) || string.IsNullOrWhiteSpace(grupo))
        {
            return new(null, "Sin revisar: guardá el usuario del login automático.", [], false);
        }
        var quien = $"{usuario.ToUpperInvariant()} ({grupo.ToUpperInvariant()})";
        string salida;
        try
        {
            salida = await new BaseLocal(configuracion.BaseLocal).ConsultarAsync(Usuario(usuario, grupo) + $"""
                IF @u IS NULL BEGIN SELECT '#sin-usuario'; RETURN; END;
                SELECT CASE WHEN EXISTS (SELECT 1 FROM Seguridad.UsuarioRol ur JOIN Seguridad.Rol r ON r.Id = ur.RolId
                    WHERE ur.UsuarioId = @u AND r.Codigo = '{RolGeneral}') THEN '#general' ELSE '#otro' END;
                SELECT DISTINCT f.Codigo FROM Seguridad.FuncionalidadAccion fa JOIN Seguridad.Funcionalidad f ON f.Id = fa.FuncionalidadId
                WHERE fa.Estado = 1 AND f.Estado = 1 AND NOT EXISTS (SELECT 1 FROM Seguridad.RolFuncionalidadAccion x
                    JOIN Seguridad.UsuarioRol ur ON ur.RolId = x.RolId WHERE ur.UsuarioId = @u AND x.FuncionalidadAccionId = fa.Id)
                ORDER BY f.Codigo;
                """, cancelacion);
        }
        catch (Exception ex)
        {
            return new(null, $"No se pudieron leer los permisos: {MensajeSql(ex)}", [], false);
        }

        var lineas = salida.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (lineas.Contains("#sin-usuario"))
        {
            return new(false, $"No existe el usuario {quien} en la base {configuracion.BaseLocal.Base}.", [], false);
        }
        var general = lineas.Contains("#general");
        var faltan = lineas.Where(l => !l.StartsWith('#')).ToList();
        if (faltan.Count == 0)
        {
            return new(true, $"{quien} tiene todas las funcionalidades publicadas.", faltan, general);
        }
        var muestra = string.Join(", ", faltan.Take(5)) + (faltan.Count > 5 ? $" y {faltan.Count - 5} más" : "");
        return new(false, $"A {quien} le faltan {faltan.Count} funcionalidades ({muestra}): esas pantallas abren con «No tiene acceso». "
            + (general ? "Dáselas con «Actualizar Seguridad»." : $"No tiene el rol {RolGeneral}: asignale los permisos en Seguridad › Roles."), faltan, general);
    }

    /// <summary>
    /// Le concede al rol <c>ADMINISTRADOR_GENERAL</c> del usuario todas las acciones activas que le faltan. Es lo que el
    /// rol tiene por diseño ("incluye todo"); el actualizador no lo repone porque los roles iniciales se arman una sola vez
    /// por grupo. No toca otros roles ni usuarios. Devuelve cuántas acciones concedió.
    /// </summary>
    public static async Task<int> ConcederAlAdministradorGeneralAsync(ConfiguracionDePruebas configuracion, string usuario, string grupo, CancellationToken cancelacion = default)
    {
        string salida;
        try
        {
            salida = await new BaseLocal(configuracion.BaseLocal).ConsultarAsync("SET XACT_ABORT ON; BEGIN TRAN; " + Usuario(usuario, grupo) + $"""
                IF @u IS NULL THROW 50001, N'No existe el usuario en la base.', 1;
                DECLARE @r int = (SELECT TOP 1 r.Id FROM Seguridad.UsuarioRol ur JOIN Seguridad.Rol r ON r.Id = ur.RolId
                    WHERE ur.UsuarioId = @u AND r.Codigo = '{RolGeneral}' AND r.GrupoEconomicoId = @g);
                IF @r IS NULL THROW 50002, N'El usuario no tiene el rol {RolGeneral}: asignale los permisos en Seguridad › Roles.', 1;
                INSERT INTO Seguridad.RolFuncionalidadAccion (RolId, FuncionalidadAccionId)
                SELECT @r, fa.Id FROM Seguridad.FuncionalidadAccion fa JOIN Seguridad.Funcionalidad f ON f.Id = fa.FuncionalidadId
                WHERE fa.Estado = 1 AND f.Estado = 1
                    AND NOT EXISTS (SELECT 1 FROM Seguridad.RolFuncionalidadAccion x WHERE x.RolId = @r AND x.FuncionalidadAccionId = fa.Id);
                SELECT @@ROWCOUNT;
                COMMIT;
                """, cancelacion);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(MensajeSql(ex), ex);
        }
        return int.TryParse(salida.Trim(), out var concedidas) ? concedidas : 0;
    }

    // El login pide el nombre del grupo ("ALGORITMO"); se acepta también el código ("ALG").
    private static string Usuario(string usuario, string grupo) => $"""
        DECLARE @g int = (SELECT TOP 1 Id FROM Directorio.GrupoEconomico WHERE Nombre = N'{Literal(grupo)}' OR Codigo = N'{Literal(grupo)}'
            ORDER BY CASE WHEN Nombre = N'{Literal(grupo)}' THEN 0 ELSE 1 END);
        DECLARE @u int = (SELECT Id FROM Seguridad.Usuario WHERE Login = N'{Literal(usuario)}' AND GrupoEconomicoId = @g);

        """;

    private static string Literal(string texto) => texto.Trim().Replace("'", "''");

    // sqlcmd devuelve "Msg 50002, Level 16, State 1, ...\n<mensaje>": queda el mensaje.
    private static string MensajeSql(Exception ex) =>
        ex.Message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? ex.Message;
}
