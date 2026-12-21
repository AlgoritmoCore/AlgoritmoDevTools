using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>Un chequeo de la instalación: qué se revisó, si está bien y el detalle (o qué hacer).</summary>
public sealed record Chequeo(string Nombre, bool? Ok, string Detalle);

/// <summary>La instalación según la última revisión: Ok null cuando no se revisó con los requisitos actuales.</summary>
public sealed record EstadoDeInstalacion(bool? Ok, string Detalle);

/// <summary>
/// Lo que tiene que estar instalado para correr pruebas: el browser (Edge o Chrome) sin políticas de empresa que lo
/// bloqueen, la skill, el repo de pruebas, sqlcmd y la base, el proyecto del front, la salida a internet bloqueada y CDP
/// por pipe. Lo que cambia solo (app, sesión, Seguridad, caminos y casos) va aparte, en el estado de la pantalla.
/// Si todo da bien se guarda la huella de los requisitos y no se vuelve a revisar hasta que cambie.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static class ChequeoDeInstalacion
{
    // Subirla cuando cambian los chequeos: obliga a revisar de nuevo aunque los requisitos sean los mismos.
    private const int VersionDeLosChequeos = 1;
    private const string PreferenciaRevisada = "InstalacionRevisada";

    /// <summary>
    /// La huella de lo que la revisión da por bueno: el browser y su versión, las políticas, la skill, la carpeta de
    /// pruebas, la base y el proyecto del front. Se calcula sin arrancar nada; cambia con una actualización de Edge, otra
    /// carpeta, otra base o una skill nueva.
    /// </summary>
    public static string HuellaDeRequisitos(ServicioDePruebas servicio)
    {
        var configuracion = servicio.Configuracion();
        var ejecutable = servicio.Ejecutable(configuracion);
        var front = ComandoDelFront.De(configuracion).Argumentos[2];
        string[] partes =
        [
            VersionDeLosChequeos.ToString(),
            ejecutable ?? "", ejecutable is null ? "" : FileVersionInfo.GetVersionInfo(ejecutable).ProductVersion ?? "",
            configuracion.Navegador.Preferido, configuracion.Navegador.Alternativo,
            UbicadorDeNavegador.PoliticaQueBloquea(configuracion.Navegador.Preferido) ?? "",
            PreparadorDelRepoDePruebas.SkillDesactualizada(RutasDeTrabajo.CarpetaDeRepositorios).ToString(),
            servicio.CarpetaDelRepo, RepoValido(servicio.CarpetaDelRepo).ToString(),
            configuracion.BaseLocal.ToString(),
            front, File.Exists(front).ToString(), configuracion.Front.Perfil,
        ];
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", partes))))[..16];
    }

    /// <summary>La última revisión, si dio bien y los requisitos no cambiaron desde entonces; si no, Ok null (hay que revisar).</summary>
    public static EstadoDeInstalacion Recordada(ServicioDePruebas servicio)
    {
        var guardada = servicio.Repositorio.Preferencia(PreferenciaRevisada)?.Split('|');
        if (guardada is [var huella, var fecha] && huella == HuellaDeRequisitos(servicio)
            && DateTime.TryParse(fecha, null, System.Globalization.DateTimeStyles.RoundtripKind, out var revisada))
        {
            return new(true, $"Revisada el {revisada.ToLocalTime():dd/MM HH:mm}. Se vuelve a revisar sola si cambia el browser, la carpeta de pruebas, la base, el front o la skill.");
        }
        return new(null, "Sin revisar con los requisitos actuales.");
    }

    /// <summary>Revisa la instalación. Si todo da bien guarda la huella de los requisitos; si algo falla, la borra.</summary>
    public static async Task<List<Chequeo>> RevisarAsync(ServicioDePruebas servicio, CancellationToken cancelacion = default)
    {
        var huella = HuellaDeRequisitos(servicio);
        var chequeos = new List<Chequeo>();
        var configuracion = servicio.Configuracion();

        var ejecutable = servicio.Ejecutable(configuracion);
        chequeos.Add(ejecutable is null
            ? new("Browser", false, "No hay Edge ni Chrome instalado. El browser de pruebas es uno de los dos.")
            : new("Browser", true, $"{Path.GetFileNameWithoutExtension(ejecutable)} · {FileVersionInfo.GetVersionInfo(ejecutable).ProductVersion}"));
        var politica = UbicadorDeNavegador.PoliticaQueBloquea(configuracion.Navegador.Preferido);
        chequeos.Add(new("Políticas de empresa", politica is null, politica is null ? "No bloquean la depuración ni el modo sin ventana." : $"Bloquea: {politica}"));

        var preparacion = servicio.PrepararCarpeta();
        var repos = RutasDeTrabajo.CarpetaDeRepositorios;
        foreach (var skill in PreparadorDelRepoDePruebas.Skills)
        {
            var desactualizada = PreparadorDelRepoDePruebas.SkillDesactualizada(repos, skill);
            chequeos.Add(new($"Skill /{skill}", !desactualizada, desactualizada
                ? $"{PreparadorDelRepoDePruebas.RutaDeLaSkill(repos, skill)} no es la de este DevTools: actualizala."
                : $"{PreparadorDelRepoDePruebas.RutaDeLaSkill(repos, skill)} (Claude Code abierto en {repos})."));
        }

        var carpeta = servicio.CarpetaDelRepo;
        var repoValido = RepoValido(carpeta);
        chequeos.Add(new("Repo de pruebas", repoValido, repoValido
            ? $"{carpeta} · {Versiones.DelRepo(carpeta)}"
            : $"{carpeta} no tiene Caminos\\ y Casos\\. Revisá la carpeta en Configuraciones › Pruebas de pantalla."));

        var (baseOk, baseDetalle) = await new BaseLocal(configuracion.BaseLocal).ProbarAsync(cancelacion);
        chequeos.Add(new("Base local (sqlcmd)", baseOk, baseOk ? baseDetalle : $"{baseDetalle}. Los pasos sql y la skill caso-prueba la necesitan."));

        var comando = ComandoDelFront.De(configuracion);
        var hayFront = File.Exists(comando.Argumentos[2]);
        chequeos.Add(new("Proyecto del front", hayFront, hayFront
            ? $"{comando.Argumentos[2]} · perfil «{configuracion.Front.Perfil}»"
            : $"No está {comando.Argumentos[2]}: revisá \"repos.ui\" y \"front.proyecto\" en pruebas.json."));

        if (ejecutable is not null && politica is null)
        {
            try
            {
                var (salidaBloqueada, transporte) = await SalidaBloqueadaAsync(servicio, configuracion, cancelacion);
                chequeos.Add(new("Salida a internet", salidaBloqueada, salidaBloqueada ? "Bloqueada: example.com no resuelve." : "example.com respondió: la salida no está bloqueada."));
                chequeos.Add(new("CDP", transporte == "pipe", transporte == "pipe" ? "Por pipe: sin puerto abierto."
                    : configuracion.Navegador.PuertoDeDepuracion ? $"Por {transporte}: navegador.puertoDeDepuracion está en true en pruebas.json. Volvelo a false al terminar de diagnosticar."
                    : $"Por {transporte}: el pipe no respondió y se usó un puerto, abierto sólo mientras vive el browser de pruebas."));
            }
            catch (Exception ex)
            {
                chequeos.Add(new("Browser de pruebas", false, $"No arrancó: {ex.Message}"));
            }
        }

        servicio.Repositorio.GuardarPreferencia(PreferenciaRevisada, chequeos.All(c => c.Ok == true) ? $"{huella}|{DateTime.UtcNow:O}" : "");
        return chequeos;
    }

    /// <summary>Lo del repo de pruebas que no es instalación: errores de caminos y bloques, y casos con el mismo nombre.</summary>
    public static IReadOnlyList<string> ProblemasDelRepo(ServicioDePruebas servicio)
    {
        if (!RepoValido(servicio.CarpetaDelRepo))
        {
            return [];
        }
        var catalogo = servicio.Catalogo();
        return catalogo.Errores.Select(e => e.Message)
            .Concat(BuscadorDeCasos.Repetidos(servicio.Configuracion().Casos).Select(r => $"Casos con el mismo nombre (el historial los mezcla): {r}"))
            .ToList();
    }

    private static bool RepoValido(string carpeta) =>
        Directory.Exists(Path.Combine(carpeta, "Caminos")) && Directory.Exists(Path.Combine(carpeta, "Casos"));

    public static async Task<bool> AppRespondeAsync(string urlBase, CancellationToken cancelacion = default)
    {
        try
        {
            // El front local va por https con el certificado de desarrollo: en localhost no se le exige que sea de confianza.
            using var manejador = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (pedido, _, _, errores) =>
                    errores == System.Net.Security.SslPolicyErrors.None || pedido.RequestUri is { IsLoopback: true },
            };
            using var cliente = new HttpClient(manejador) { Timeout = TimeSpan.FromSeconds(3) };
            using var respuesta = await cliente.GetAsync(urlBase, cancelacion);
            return (int)respuesta.StatusCode < 500;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static async Task<(bool Bloqueada, string Transporte)> SalidaBloqueadaAsync(ServicioDePruebas servicio, ConfiguracionDePruebas configuracion, CancellationToken cancelacion)
    {
        var navegador = await servicio.NavegadorParaDiagnosticoAsync(configuracion, cancelacion);
        var pestania = await navegador.AbrirPestaniaAsync(cancelacion: cancelacion);
        try
        {
            await pestania.CargarAsync("http://example.com", 15000, cancelacion);
            return (false, navegador.Canal.Transporte);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("ERR_NAME_NOT_RESOLVED"))
        {
            return (true, navegador.Canal.Transporte);
        }
        finally
        {
            await navegador.CerrarPestaniaAsync(pestania);
        }
    }
}
