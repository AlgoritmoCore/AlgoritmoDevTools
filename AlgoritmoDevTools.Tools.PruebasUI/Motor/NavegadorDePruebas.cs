using System.Diagnostics;
using System.Text.Json;

namespace AlgoritmoDevTools.Tools.PruebasUI.Motor;

/// <summary>
/// El browser de pruebas arrancado: su proceso, su canal CDP y lo que se hace a nivel browser (versión, contextos
/// aislados, pestañas, descargas, cookies).
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class NavegadorDePruebas : IAsyncDisposable
{
    private NavegadorDePruebas(Process proceso, CanalCdp canal, OpcionesDeNavegador opciones, string version, string agente)
    {
        Proceso = proceso;
        Canal = canal;
        Opciones = opciones;
        Version = version;
        AgenteSinHeadless = agente.Replace("HeadlessEdg", "Edg").Replace("HeadlessChrome", "Chrome");
    }

    public Process Proceso { get; }

    public CanalCdp Canal { get; }

    public OpcionesDeNavegador Opciones { get; }

    /// <summary>"Edg/158.0.4370.45": va al historial de cada corrida.</summary>
    public string Version { get; }

    /// <summary>
    /// Sin ventana, el browser se presenta como "HeadlessEdg". La app ve el agente normal, por si alguna parte lo mira.
    /// </summary>
    public string AgenteSinHeadless { get; }

    public bool Vivo => !Canal.Cerrado && !Proceso.HasExited;

    internal static async Task<NavegadorDePruebas> CrearAsync(Process proceso, CanalCdp canal, OpcionesDeNavegador opciones, CancellationToken cancelacion)
    {
        LanzadorDeNavegador.Anotar(opciones.Perfil, proceso);
        var version = await canal.EnviarAsync("Browser.getVersion", cancelacion: cancelacion);
        return new NavegadorDePruebas(
            proceso,
            canal,
            opciones,
            version.GetProperty("product").GetString() ?? "?",
            version.GetProperty("userAgent").GetString() ?? "");
    }

    /// <summary>Un contexto limpio de verdad (cookies y almacenamiento propios), para los casos <c>Aislado</c>.</summary>
    public async Task<string> CrearContextoAsync(CancellationToken cancelacion = default)
    {
        var resultado = await Canal.EnviarAsync("Target.createBrowserContext", new { disposeOnDetach = true }, cancelacion: cancelacion);
        return resultado.GetProperty("browserContextId").GetString()!;
    }

    public Task CerrarContextoAsync(string contexto) =>
        Canal.EnviarAsync("Target.disposeBrowserContext", new { browserContextId = contexto });

    /// <summary>Abre una pestaña nueva, se engancha a ella y la deja lista para manejar (scripts, tamaño fijo, agente).</summary>
    public async Task<Pestania> AbrirPestaniaAsync(string? contexto = null, CancellationToken cancelacion = default)
    {
        // Una ventana por pestaña: sin ventana, una pestaña que no está al frente no dibuja cuadros, y el chequeo "quieto"
        // (dos cuadros seguidos) se quedaría esperando. Cada ventana sin ventana está siempre "a la vista".
        var creada = await Canal.EnviarAsync(
            "Target.createTarget",
            contexto is null
                ? new { url = "about:blank", newWindow = true }
                : new { url = "about:blank", newWindow = true, browserContextId = contexto },
            cancelacion: cancelacion);
        var id = creada.GetProperty("targetId").GetString()!;
        var pestania = await EngancharAsync(id, cancelacion);
        await pestania.PrepararAsync(cancelacion);
        return pestania;
    }

    /// <summary>Se engancha a una pestaña que ya existe, sin habilitar nada: el login usa sólo esto.</summary>
    public async Task<Pestania> EngancharAsync(string idDePestania, CancellationToken cancelacion = default)
    {
        var enganche = await Canal.EnviarAsync("Target.attachToTarget", new { targetId = idDePestania, flatten = true }, cancelacion: cancelacion);
        return new Pestania(this, idDePestania, enganche.GetProperty("sessionId").GetString()!);
    }

    /// <summary>Las pestañas abiertas (tipo "page"), con su dirección.</summary>
    public async Task<IReadOnlyList<(string Id, string Url)>> PestaniasAsync(CancellationToken cancelacion = default)
    {
        var objetivos = await Canal.EnviarAsync("Target.getTargets", cancelacion: cancelacion);
        return objetivos.GetProperty("targetInfos").EnumerateArray()
            .Where(t => t.GetProperty("type").GetString() == "page")
            .Select(t => (t.GetProperty("targetId").GetString()!, t.GetProperty("url").GetString() ?? ""))
            .ToList();
    }

    public Task CerrarPestaniaAsync(Pestania pestania) =>
        Canal.EnviarAsync("Target.closeTarget", new { targetId = pestania.Id });

    /// <summary>Las descargas van a la carpeta del caso y avisan cuando terminan.</summary>
    public Task DescargarEnAsync(string carpeta, string? contexto = null)
    {
        Directory.CreateDirectory(carpeta);
        return contexto is null
            ? Canal.EnviarAsync("Browser.setDownloadBehavior", new { behavior = "allowAndName", downloadPath = carpeta, eventsEnabled = true })
            : Canal.EnviarAsync("Browser.setDownloadBehavior", new { behavior = "allowAndName", downloadPath = carpeta, eventsEnabled = true, browserContextId = contexto });
    }

    /// <summary>Las cookies del browser (o de un contexto), tal como las devuelve CDP.</summary>
    public async Task<JsonElement> CookiesAsync(string? contexto = null, CancellationToken cancelacion = default) =>
        (await Canal.EnviarAsync("Storage.getCookies", contexto is null ? null : new { browserContextId = contexto }, cancelacion: cancelacion))
            .GetProperty("cookies");

    /// <summary>
    /// Borra el localStorage de un origen en el contexto principal (el del perfil, que sobrevive entre corridas). Va por
    /// una pestaña en blanco que se abre y se cierra: enviado al browser, <c>Storage.clearDataForOrigin</c> responde
    /// «Internal error» (el browser no tiene partición de almacenamiento propia; la pestaña usa la del contexto).
    /// </summary>
    public async Task BorrarLocalStorageAsync(string origen, CancellationToken cancelacion = default)
    {
        var creada = await Canal.EnviarAsync("Target.createTarget", new { url = "about:blank", newWindow = true }, cancelacion: cancelacion);
        var id = creada.GetProperty("targetId").GetString()!;
        try
        {
            // Sin Pestania: se suscribiría a los eventos del canal y quedaría colgada después de cerrar.
            var enganche = await Canal.EnviarAsync("Target.attachToTarget", new { targetId = id, flatten = true }, cancelacion: cancelacion);
            await Canal.EnviarAsync("Storage.clearDataForOrigin", new { origin = origen, storageTypes = "local_storage" }, enganche.GetProperty("sessionId").GetString(), cancelacion);
        }
        finally
        {
            await Canal.EnviarAsync("Target.closeTarget", new { targetId = id }, cancelacion: CancellationToken.None);
        }
    }

    /// <summary>Borra todas las cookies del contexto principal (el del perfil, que sobrevive entre corridas).</summary>
    public Task BorrarCookiesAsync(CancellationToken cancelacion = default) =>
        Canal.EnviarAsync("Storage.clearCookies", cancelacion: cancelacion);

    public Task RestaurarCookiesAsync(JsonElement cookies, string? contexto = null) =>
        Canal.EnviarAsync("Storage.setCookies", contexto is null ? new { cookies = Limpiar(cookies) } : new { cookies = Limpiar(cookies), browserContextId = contexto });

    /// <summary>Storage.setCookies rechaza los campos que sólo informa getCookies (size, session...).</summary>
    private static List<Dictionary<string, object?>> Limpiar(JsonElement cookies)
    {
        string[] admitidos = ["name", "value", "url", "domain", "path", "secure", "httpOnly", "sameSite", "expires", "priority", "sameParty", "sourceScheme", "sourcePort", "partitionKey"];
        var limpias = new List<Dictionary<string, object?>>();
        foreach (var cookie in cookies.EnumerateArray())
        {
            var limpia = new Dictionary<string, object?>();
            foreach (var propiedad in cookie.EnumerateObject().Where(p => admitidos.Contains(p.Name)))
            {
                // Una cookie de sesión trae expires = -1: se manda sin vencimiento.
                if (propiedad.Name == "expires" && propiedad.Value.GetDouble() < 0)
                {
                    continue;
                }
                limpia[propiedad.Name] = JsonSerializer.Deserialize<object>(propiedad.Value.GetRawText());
            }
            limpias.Add(limpia);
        }
        return limpias;
    }

    /// <summary>Cierra el browser. Si no responde, mata su proceso (y sólo el suyo).</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!Canal.Cerrado)
            {
                await Canal.EnviarAsync("Browser.close", timeoutMs: 5000);
            }
        }
        catch (Exception)
        {
            // Se cierra igual abajo.
        }

        try
        {
            using var espera = new CancellationTokenSource(5000);
            await Proceso.WaitForExitAsync(espera.Token);
        }
        catch (OperationCanceledException)
        {
            LanzadorDeNavegador.Matar(Proceso);
        }
        await Canal.DisposeAsync();
    }
}
