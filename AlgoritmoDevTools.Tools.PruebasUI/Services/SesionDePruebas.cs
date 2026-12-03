using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>
/// Lo que se guarda de la sesión: las cookies del browser y el localStorage del origen donde la app quedó corriendo
/// (<paramref name="Origen"/>, que puede no ser el de <c>urlBase</c> si el front redirige a https; null en sesiones
/// guardadas antes de anotarlo).
/// </summary>
public sealed record SesionGuardada(JsonElement Cookies, IReadOnlyList<string[]> LocalStorage, DateTime VenceUtc, string? Origen = null);

/// <summary>Usuario, contraseña y grupo económico para el login automático de la app local.</summary>
public sealed record Credenciales(string Usuario, string Clave, string GrupoEconomico);

/// <summary>
/// La sesión de la app en el browser de pruebas. El login lo hace el desarrollador en un Edge con ventana; DevTools sólo
/// lee las cookies (nunca escucha la red ni la página ahí, así la contraseña no pasa por acá), las cifra con DPAPI del
/// usuario de Windows y las guarda en la base de la herramienta. Cada browser sin ventana y cada contexto aislado las
/// restaura antes de abrir la app.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class SesionDePruebas(RepositorioDePruebas repositorio)
{
    public const string CookieDelBff = "__Host-SoftCereal";

    public SesionGuardada? Leer(string urlBase)
    {
        if (repositorio.Sesion(urlBase) is not { } fila)
        {
            return null;
        }
        if (fila.Vence <= DateTime.UtcNow)
        {
            repositorio.BorrarSesion(urlBase);
            return null;
        }
        try
        {
            var json = Encoding.UTF8.GetString(ProtectedData.Unprotect(fila.Cifrado, Entropia(urlBase), DataProtectionScope.CurrentUser));
            using var documento = JsonDocument.Parse(json);
            var raiz = documento.RootElement;
            return new SesionGuardada(
                raiz.GetProperty("cookies").Clone(),
                raiz.GetProperty("localStorage").EnumerateArray().Select(p => p.EnumerateArray().Select(x => x.GetString() ?? "").ToArray()).ToList(),
                fila.Vence,
                raiz.TryGetProperty("origen", out var origen) ? origen.GetString() : null);
        }
        catch (CryptographicException)
        {
            // Cifrada por otro usuario de Windows (data.db copiado): no sirve.
            repositorio.BorrarSesion(urlBase);
            return null;
        }
    }

    /// <param name="origen">El origen del que se leyó <paramref name="localStorage"/> (donde quedó la app al entrar). Sin él, el de <paramref name="urlBase"/>.</param>
    public void Guardar(string urlBase, JsonElement cookies, IReadOnlyList<string[]> localStorage, DateTime venceUtc, string? origen = null)
    {
        var json = new JsonObject
        {
            ["cookies"] = JsonNode.Parse(cookies.GetRawText()),
            ["localStorage"] = new JsonArray(localStorage.Select(p => (JsonNode)new JsonArray(p.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray())).ToArray()),
            ["origen"] = origen ?? Origen(urlBase),
        }.ToJsonString();
        repositorio.GuardarSesion(urlBase, ProtectedData.Protect(Encoding.UTF8.GetBytes(json), Entropia(urlBase), DataProtectionScope.CurrentUser), venceUtc);
    }

    public void Borrar(string urlBase) => repositorio.BorrarSesion(urlBase);

    /// <summary>
    /// Guarda las credenciales del login automático cifradas con DPAPI del usuario de Windows (con otra entropía que la
    /// sesión). Guardarlas de nuevo habilita otro intento después de uno fallido.
    /// </summary>
    public void GuardarCredenciales(string urlBase, Credenciales credenciales)
    {
        var json = JsonSerializer.Serialize(new { usuario = credenciales.Usuario, clave = credenciales.Clave, grupo = credenciales.GrupoEconomico });
        repositorio.GuardarCredenciales(urlBase, ProtectedData.Protect(Encoding.UTF8.GetBytes(json), EntropiaDeCredenciales(urlBase), DataProtectionScope.CurrentUser));
    }

    /// <summary>Las credenciales guardadas, o null si no hay o las cifró otro usuario de Windows.</summary>
    public Credenciales? LeerCredenciales(string urlBase)
    {
        if (repositorio.Credenciales(urlBase) is not { } fila)
        {
            return null;
        }
        try
        {
            using var documento = JsonDocument.Parse(ProtectedData.Unprotect(fila.Cifrado, EntropiaDeCredenciales(urlBase), DataProtectionScope.CurrentUser));
            var raiz = documento.RootElement;
            return new Credenciales(raiz.GetProperty("usuario").GetString()!, raiz.GetProperty("clave").GetString()!, raiz.GetProperty("grupo").GetString()!);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Si hay credenciales y el último intento no falló: el login automático se intenta una sola vez.</summary>
    public bool PuedeEntrarSolo(string urlBase) => repositorio.Credenciales(urlBase) is { Fallaron: false };

    public bool CredencialesFallaron(string urlBase) => repositorio.Credenciales(urlBase) is { Fallaron: true };

    public bool HayCredenciales(string urlBase) => repositorio.Credenciales(urlBase) is not null;

    public void MarcarCredencialesFallidas(string urlBase) => repositorio.MarcarCredencialesFallidas(urlBase);

    public void BorrarCredenciales(string urlBase) => repositorio.BorrarCredenciales(urlBase);

    /// <summary>
    /// Restaura la sesión en el browser (o en un contexto aislado): las cookies por CDP y el localStorage con un script
    /// que corre en cada documento del origen de la app antes que la app.
    /// </summary>
    public static async Task RestaurarAsync(NavegadorDePruebas navegador, SesionGuardada sesion, string? contexto = null)
    {
        await navegador.RestaurarCookiesAsync(sesion.Cookies, contexto);
    }

    /// <summary>El origen (esquema, host y puerto) de una URL: es la clave del localStorage.</summary>
    public static string Origen(string url) => new Uri(url).GetLeftPart(UriPartial.Authority);

    /// <summary>Dónde vive el localStorage de la app: el origen anotado con la sesión o, si no lo tiene, el de <c>urlBase</c>.</summary>
    public static string OrigenDeLaApp(string urlBase, SesionGuardada? sesion) => sesion?.Origen ?? Origen(urlBase);

    /// <summary>
    /// El script que repone el localStorage guardado; se suma a cada pestaña que se prepara. Corre sólo en el origen donde
    /// se leyó: con <c>urlBase</c> en http y el front redirigiendo a https, el de <c>urlBase</c> nunca es el de la app.
    /// </summary>
    public static string ScriptDeLocalStorage(string urlBase, SesionGuardada sesion)
    {
        var origen = OrigenDeLaApp(urlBase, sesion);
        return $$"""
            (() => {
              if (location.origin !== {{JsonSerializer.Serialize(origen)}}) return;
              for (const [k, v] of {{JsonSerializer.Serialize(sesion.LocalStorage)}}) {
                if (localStorage.getItem(k) === null) localStorage.setItem(k, v);
              }
            })();
            """;
    }

    /// <summary>
    /// Lee el localStorage del origen en una pestaña enganchada sin habilitar ningún dominio (DOMStorage no necesita
    /// <c>enable</c> para leer): es lo único que se le pregunta a la ventana de login además de las cookies.
    /// </summary>
    public static async Task<List<string[]>> LeerLocalStorageAsync(Pestania pestania, string origen)
    {
        try
        {
            var items = await pestania.EnviarAsync("DOMStorage.getDOMStorageItems", new { storageId = new { securityOrigin = origen, isLocalStorage = true } });
            return items.GetProperty("entries").EnumerateArray().Select(e => e.EnumerateArray().Select(x => x.GetString() ?? "").ToArray()).ToList();
        }
        catch (ErrorCdp)
        {
            return [];
        }
    }

    /// <summary>Pregunta al BFF de la app si la sesión sigue viva. <c>/bff/session</c> no renueva la actividad.</summary>
    public static async Task<(bool Vigente, DateTime? VenceUtc, string Detalle)> VerificarAsync(Pestania pestania, string urlBase, CancellationToken cancelacion = default)
    {
        try
        {
            if (!(await pestania.EvaluarAsync("location.href", cancelacion)).GetString()!.StartsWith(urlBase, StringComparison.OrdinalIgnoreCase))
            {
                await pestania.CargarAsync(urlBase.TrimEnd('/') + "/bff/session", 30000, cancelacion);
            }
            var respuesta = await pestania.EvaluarAsync("""
                (async () => {
                  const r = await fetch('/bff/session', { credentials: 'include' });
                  return { status: r.status, texto: r.ok ? await r.text() : '' };
                })()
                """, cancelacion);
            var estado = respuesta.GetProperty("status").GetInt32();
            if (estado == 401)
            {
                return (false, null, "la sesión venció: la próxima tanda entra sola");
            }
            if (estado != 200)
            {
                return (false, null, $"/bff/session respondió {estado} (¿Seguridad caído?)");
            }
            using var json = JsonDocument.Parse(respuesta.GetProperty("texto").GetString()!);
            var vence = json.RootElement.GetProperty("venceUtc").GetDateTimeOffset().UtcDateTime;
            var inactividad = json.RootElement.GetProperty("inactividadUtc").GetDateTimeOffset().UtcDateTime;
            var corte = vence < inactividad ? vence : inactividad;
            return (true, corte, $"vigente hasta las {corte.ToLocalTime():HH:mm}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or JsonException or KeyNotFoundException)
        {
            return (false, null, $"la app no responde en {urlBase} (¿Tye y la UI levantados?)");
        }
    }

    // Ata el cifrado a la dirección de la app: una sesión no se puede restaurar en otra.
    private static byte[] Entropia(string urlBase) => Encoding.UTF8.GetBytes("PruebasUI|" + urlBase);

    private static byte[] EntropiaDeCredenciales(string urlBase) => Encoding.UTF8.GetBytes("PruebasUI|credenciales|" + urlBase);
}
