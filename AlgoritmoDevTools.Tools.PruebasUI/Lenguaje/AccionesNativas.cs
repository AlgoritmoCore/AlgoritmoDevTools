using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

/// <summary>
/// Las acciones nativas (<c>accion</c>) del motor 1: lo que no se expresa bien como pasos y está compilado en DevTools.
/// Salen de <c>_pruebas-ui</c> (Caminos\Comun\Pantalla.cs y ComprobanteCVT.cs). Una acción nueva es un release de
/// DevTools: el catálogo crece sólo con lo que se repite en más de una pantalla.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static partial class AccionesNativas
{
    private delegate Task Accion(JsonObject parametros, EjecucionDeCaso ejecucion, CancellationToken cancelacion);

    private static readonly Dictionary<string, Accion> Catalogo = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VerificarGrabado"] = VerificarGrabadoAsync,
        ["VigilarErroresPosteriores"] = VigilarErroresPosterioresAsync,
        ["ControlarErrorDelBack"] = ControlarErrorDelBackAsync,
        ["CerrarAlertas"] = CerrarAlertasAsync,
        ["VolcarGrilla"] = VolcarGrillaAsync,
        ["DialogoAnidado"] = DialogoAnidadoAsync,
        ["EsperarCargaLineal"] = EsperarCargaLinealAsync,
        ["ControlarDescargas"] = ControlarDescargasAsync,
        ["SinMapeosDuplicados"] = SinMapeosDuplicadosAsync,
        ["MarcarEnGrillaVirtual"] = MarcarEnGrillaVirtualAsync,
        ["AceptarDialogo"] = AceptarDialogoAsync,
    };

    public static IEnumerable<string> Nombres => Catalogo.Keys;

    public static bool Existe(string nombre) => Catalogo.ContainsKey(nombre);

    public static Task EjecutarAsync(string nombre, JsonObject parametros, EjecucionDeCaso ejecucion, CancellationToken cancelacion) =>
        Catalogo.TryGetValue(nombre, out var accion)
            ? accion(parametros, ejecucion, cancelacion)
            : throw new FallaDePaso($"La acción nativa \"{nombre}\" no existe en este DevTools.");

    /// <summary>
    /// Espera que el alta grabe (15 s por defecto), deja los mensajes en <c>mensajes.txt</c> y falla si hay un popup de
    /// error del back. Con <c>errorSoloSeRegistra</c> no falla: lo que dice si grabó es el SQL del caso (BUG#200580).
    /// </summary>
    private static async Task VerificarGrabadoAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        await Task.Delay(parametros.Entero("esperaMs") ?? 15000, cancelacion);
        await EsperasDeLaApp.QuietoAsync(e.Actuador, cancelacion);
        var mensajes = await TextosAsync(e, ".e-toast-content, .e-toast-message, .e-dialog .e-dlg-content", cancelacion);
        await File.WriteAllTextAsync(Path.Combine(e.Carpeta, "mensajes.txt"), string.Join(Environment.NewLine + "---" + Environment.NewLine, mensajes), cancelacion);
        if ((await e.Actuador.LeerAsync(new JsonObject { ["css"] = "#blazor-error-ui" }, cancelacion)).Cantidad > 0)
        {
            throw new FallaDePaso("Blazor mostró 'An unhandled error has occurred' al grabar.");
        }
        var error = mensajes.FirstOrDefault(m => m.Contains("Copiar para soporte"));
        if (error is not null && !parametros.Booleano("errorSoloSeRegistra"))
        {
            throw new FallaDePaso($"No se grabó: {error.Split('\n').Skip(1).FirstOrDefault()?.Trim() ?? error}");
        }
    }

    /// <summary>
    /// Después de grabar vigila unos segundos (15 por defecto) los errores posteriores al commit: los eventos que corren
    /// después (recálculos, fijaciones, avisos a otros micros) fallan con la operación ya grabada y el error llega como
    /// notificación con "Copiar para soporte". Lo que aparece queda en <c>notificaciones.txt</c>. Falla salvo que el
    /// caso espere esa notificación (<c>esperado.notificacionContiene</c>) o diga <c>"erroresPosteriores": "registrar"</c>.
    /// </summary>
    private static async Task VigilarErroresPosterioresAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var segundos = parametros.Entero("segundos") ?? 15;
        var hasta = DateTime.UtcNow.AddSeconds(segundos);
        var errores = new List<string>();
        while (DateTime.UtcNow < hasta)
        {
            foreach (var texto in await AvisosDelBackAsync(e, cancelacion))
            {
                if (!errores.Contains(texto))
                {
                    errores.Add(texto);
                }
            }
            await Task.Delay(500, cancelacion);
        }
        e.Notificaciones.AddRange(errores);
        await File.WriteAllLinesAsync(Path.Combine(e.Carpeta, "notificaciones.txt"),
            errores.Count == 0 ? [$"(sin notificaciones de error en {segundos} s)"] : errores, cancelacion);

        var todas = string.Join(" || ", errores);
        var esperadas = Textos(e.Caso.Esperado["notificacionContiene"]);
        foreach (var texto in esperadas.Where(t => !todas.Contains(t, StringComparison.OrdinalIgnoreCase)))
        {
            throw new FallaDePaso($"No llegó la notificación «{texto}». Llegaron: {(errores.Count == 0 ? "ninguna" : todas)}");
        }
        foreach (var texto in Textos(e.Caso.Esperado["notificacionNoContiene"]).Where(t => todas.Contains(t, StringComparison.OrdinalIgnoreCase)))
        {
            throw new FallaDePaso($"Llegó la notificación «{texto}», que no tenía que llegar: {todas}");
        }
        var tolera = esperadas.Count > 0 || e.Caso.Esperado.Texto("erroresPosteriores") == "registrar";
        if (errores.Count > 0 && !tolera)
        {
            throw new FallaDePaso($"Grabó, pero después llegó un error: {todas}");
        }
    }

    /// <summary>El error del back sale en un popup con "Copiar para soporte": si está, falla con su texto.</summary>
    private static async Task ControlarErrorDelBackAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var avisos = await AvisosDelBackAsync(e, cancelacion);
        if (avisos.Count > 0)
        {
            throw new FallaDePaso($"El backend devolvió un error: {avisos[0]}");
        }
    }

    /// <summary>Algunas cuentas tienen alertas ("Requerir actualización del poder") que tapan la cabecera: se aceptan.</summary>
    private static async Task CerrarAlertasAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var titulo = parametros.Texto("titulo") ?? "Alertas de la Cuenta";
        var dialogo = new JsonObject { ["css"] = ".e-dialog", ["conTexto"] = titulo, ["ultimo"] = true };
        if ((await e.Actuador.LeerAsync(dialogo, cancelacion)).Cantidad == 0)
        {
            return;
        }
        await e.Actuador.ClicAsync(new JsonObject { ["rol"] = "button", ["nombre"] = "Aceptar", ["exacto"] = true, ["dentroDe"] = dialogo.DeepClone(), ["ultimo"] = true }, cancelacion: cancelacion);
        await e.Actuador.EsperarAsync(async ct => (await e.Actuador.LeerAsync(dialogo, ct)).Cantidad == 0, 15000, cancelacion);
        await EsperasDeLaApp.QuietoAsync(e.Actuador, cancelacion);
    }

    /// <summary>Deja las filas de la grilla (celdas separadas por " | ") y los mensajes de la pantalla en archivos del caso.</summary>
    private static async Task VolcarGrillaAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var nombre = parametros.Texto("nombre") ?? "grilla";
        var filas = (await TextosAsync(e, "tr.e-row", cancelacion)).Select(f => SeparadorDeCeldas().Replace(f, " | ").Trim()).ToList();
        await File.WriteAllTextAsync(Path.Combine(e.Carpeta, $"{nombre}-filas.txt"), $"{filas.Count} filas{Environment.NewLine}{string.Join(Environment.NewLine, filas)}", cancelacion);
        var mensajes = await TextosAsync(e, ".e-message, .alg-message, .e-toast-content, .alert", cancelacion);
        await File.WriteAllTextAsync(Path.Combine(e.Carpeta, $"{nombre}-mensaje.txt"), string.Join(Environment.NewLine + "---" + Environment.NewLine, mensajes), cancelacion);
        await File.WriteAllBytesAsync(Path.Combine(e.Carpeta, $"{nombre}.png"), await e.Actuador.Pestania.CapturarAsync(cancelacion), cancelacion);
        if (parametros.Entero("filas") is { } esperadas && esperadas != filas.Count)
        {
            throw new FallaDePaso($"La grilla tiene {filas.Count} filas y se esperaban {esperadas}.");
        }
    }

    /// <summary>Espera el diálogo que se abre encima de otro (dos diálogos de Syncfusion a la vista).</summary>
    private static async Task DialogoAnidadoAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var dialogos = new JsonObject { ["css"] = ".e-dialog" };
        if (!await e.Actuador.EsperarAsync(async ct => (await e.Actuador.LeerAsync(dialogos, ct)).Cantidad >= 2, e.Actuador.Opciones.TimeoutMs, cancelacion))
        {
            throw new FallaDePaso("No se abrió el diálogo anidado.");
        }
    }

    /// <summary>Espera que termine una barra de carga lineal (AlgCargandoLineal): USER#195864 y USER#200902.</summary>
    private static async Task EsperarCargaLinealAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        await Task.Delay(3000, cancelacion);
        var barra = new JsonObject { ["css"] = ".e-upload .e-progressbar, .e-upload .e-linear" };
        await e.Actuador.EsperarAsync(async ct => (await e.Actuador.LeerAsync(barra, ct)).Cantidad == 0, parametros.Entero("timeoutMs") ?? e.App.ArranqueTimeoutMs, cancelacion);
        await Task.Delay(3000, cancelacion);
        await EsperasDeLaApp.QuietoAsync(e.Actuador, cancelacion);
    }

    /// <summary>
    /// El PDF que la pantalla descarga al cerrar el alta (BUG#200580). Con <c>esperado.descarga</c> = "si" lo espera
    /// (<c>esperaDescarga</c> segundos, 90 por defecto), vuelca su texto a <c>pdf.txt</c> y controla <c>pdfContiene</c> y
    /// <c>pdfNoContiene</c> sin espacios (el texto del PDF puede salir pegado). Con "no", falla si se descargó algo.
    /// </summary>
    private static async Task ControlarDescargasAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var descarga = e.Caso.Esperado.Texto("descarga");
        if (descarga is null)
        {
            return;
        }
        var espera = parametros.Entero("segundos") ?? (e.Caso.Datos["esperaDescarga"] is JsonValue v && v.TryGetValue<int>(out var s) ? s : 90);
        var hasta = DateTime.UtcNow.AddSeconds(espera);
        while (DateTime.UtcNow < hasta && e.Descargas.IsEmpty)
        {
            await Task.Delay(500, cancelacion);
        }
        await Task.Delay(2000, cancelacion);

        var informe = new List<string>();
        var textos = new List<string>();
        foreach (var (archivo, _) in e.Descargas)
        {
            informe.Add(Path.GetFileName(archivo));
            if (archivo.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || EsPdf(archivo))
            {
                using var pdf = PdfDocument.Open(archivo);
                var texto = string.Join(Environment.NewLine, pdf.GetPages().Select(p => ContentOrderTextExtractor.GetText(p)));
                textos.Add(texto);
                informe.Add(texto);
            }
            informe.Add("---");
        }
        await File.WriteAllLinesAsync(Path.Combine(e.Carpeta, "pdf.txt"), informe.Count == 0 ? [$"(no se descargó nada en {espera} s)"] : informe, cancelacion);

        if (descarga != "si")
        {
            if (!e.Descargas.IsEmpty)
            {
                throw new FallaDePaso($"Se descargó {Path.GetFileName(e.Descargas.First().Archivo)} y no tenía que descargar nada.");
            }
            return;
        }
        if (e.Descargas.IsEmpty)
        {
            throw new FallaDePaso($"No se descargó el comprobante en {espera} s (¿el talonario tiene política de emisión?).");
        }
        var todo = Espacios().Replace(string.Join("", textos), "");
        foreach (var texto in Textos(e.Caso.Esperado["pdfContiene"]).Where(t => !todo.Contains(Espacios().Replace(t, ""), StringComparison.OrdinalIgnoreCase)))
        {
            throw new FallaDePaso($"El PDF no trae «{texto}». Ver pdf.txt.");
        }
        foreach (var texto in Textos(e.Caso.Esperado["pdfNoContiene"]).Where(t => todo.Contains(Espacios().Replace(t, ""), StringComparison.OrdinalIgnoreCase)))
        {
            throw new FallaDePaso($"El PDF trae «{texto}», que no tenía que estar. Ver pdf.txt.");
        }
    }

    /// <summary>
    /// Falla si AutoMapper informó mapeos duplicados al recargar la app (un paso <c>esperar: arranque</c> antes). El front
    /// los valida al arrancar y sólo los loguea: la app sigue andando y nadie lo ve (USER#201195). Deja mapeos.txt.
    /// </summary>
    private static async Task SinMapeosDuplicadosAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var pares = e.MapeosDuplicados ?? throw new FallaDePaso("SinMapeosDuplicados necesita un paso \"esperar\": \"arranque\" antes: los mapeos se validan al arrancar.");
        await File.WriteAllLinesAsync(Path.Combine(e.Carpeta, "mapeos.txt"),
            pares.Count == 0 ? ["Sin mapeos duplicados al arrancar."] : [$"{pares.Count} mapeos duplicados:", .. pares.Select(p => $"  {p}")], cancelacion);
        if (pares.Count > 0)
        {
            throw new FallaDePaso($"AutoMapper informó mapeos duplicados al arrancar: {string.Join("; ", pares)} (ver mapeos.txt).");
        }
    }

    /// <summary>
    /// Marca en una grilla virtual de Syncfusion el grupo que tiene un texto: la grilla sólo arma las filas a la vista y su
    /// orden cambia entre corridas, así que baja (y pasa de página) hasta encontrarlo. Parámetros: "texto" (el número del
    /// pendiente en el título del grupo) y "dentroDe" (el diálogo; por defecto el último visible). Sale de
    /// TraerDeTramitesAsync de _pruebas-ui.
    /// </summary>
    private static async Task MarcarEnGrillaVirtualAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var texto = parametros.Texto("texto") ?? throw new FallaDePaso("MarcarEnGrillaVirtual necesita \"texto\".");
        var dentro = parametros["dentroDe"]?.DeepClone() ?? new JsonObject { ["css"] = ".e-dialog", ["ultimo"] = true };
        var fila = new JsonObject
        {
            ["css"] = "tr",
            ["tiene"] = new JsonObject { ["css"] = ".e-groupcaption", ["conTexto"] = texto },
            ["dentroDe"] = dentro.DeepClone(),
            ["primero"] = true,
        };
        var desplazar = $$"""
            (() => {
              const raiz = window.__pruebas.resolver({{dentro.ToJsonString()}})[0];
              if (!raiz) return 'sin';
              const contenidos = raiz.querySelectorAll('.e-grid .e-content');
              const c = contenidos[contenidos.length - 1];
              if (c) { const antes = c.scrollTop; c.scrollTop += c.clientHeight; if (c.scrollTop > antes) return 'bajo'; }
              const siguiente = Array.from(raiz.querySelectorAll('.e-pager .e-next:not(.e-disable)')).pop();
              if (siguiente) { siguiente.click(); return 'pagina'; }
              return 'fin';
            })()
            """;
        for (var vuelta = 0; vuelta < 30 && (await e.Actuador.LeerAsync(fila, cancelacion)).Cantidad == 0; vuelta++)
        {
            var paso = (await e.Actuador.Pestania.EvaluarAsync(desplazar, cancelacion)).GetString();
            if (paso is "fin" or "sin")
            {
                break;
            }
            await Task.Delay(1200, cancelacion);
        }
        if ((await e.Actuador.LeerAsync(fila, cancelacion)).Cantidad == 0)
        {
            throw new FallaDePaso($"La grilla no tiene «{texto}» (se bajó hasta el final).");
        }
        await e.Actuador.ClicAsync(new JsonObject { ["css"] = ".e-checkbox-wrapper, input[type=checkbox]", ["dentroDe"] = fila, ["primero"] = true }, cancelacion: cancelacion);
        await Task.Delay(1500, cancelacion);
    }

    /// <summary>
    /// Acepta el último diálogo abierto con su botón "Aceptar" exacto (en el alta a mano el primario es "Aceptar y
    /// Continuar &gt;") y espera que se cierre. Si no se cierra frenó por una validación: la falla cita entre « » el mensaje
    /// del recuadro rojo, así las alertas reconocen una clave de recurso. Con "mensajeEsperado" el caso espera que frene:
    /// el mensaje tiene que contenerlo y ser un texto, no la clave del recurso. Sale de AceptarItemAsync de _pruebas-ui.
    /// </summary>
    private static async Task AceptarDialogoAsync(JsonObject parametros, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        const string contar = "window.__pruebas.resolver({ css: '.e-dialog' }).length";
        var antes = (await e.Actuador.Pestania.EvaluarAsync(contar, cancelacion)).GetInt32();
        var dialogo = new JsonObject { ["css"] = ".e-dialog", ["ultimo"] = true };
        await e.Actuador.ClicAsync(new JsonObject { ["rol"] = "button", ["nombre"] = "Aceptar", ["exacto"] = true, ["dentroDe"] = dialogo.DeepClone(), ["ultimo"] = true }, cancelacion: cancelacion);
        var esperado = parametros.Texto("mensajeEsperado");
        if (string.IsNullOrEmpty(esperado))
        {
            var cerrado = await e.Actuador.EsperarAsync(async ct => (await e.Actuador.Pestania.EvaluarAsync(contar, ct)).GetInt32() < antes, parametros.Entero("timeoutMs") ?? 60000, cancelacion);
            if (!cerrado)
            {
                throw new FallaDePaso($"El diálogo no se aceptó: «{await MensajeDelDialogoAsync(e, cancelacion)}»");
            }
            await EsperasDeLaApp.QuietoAsync(e.Actuador, cancelacion);
            return;
        }
        await Task.Delay(5000, cancelacion);
        var mensaje = await MensajeDelDialogoAsync(e, cancelacion);
        if (Corrida.Alertas.EsClaveDeRecurso(mensaje))
        {
            throw new FallaDePaso($"El diálogo frenó con la clave de recurso «{mensaje}» en lugar del texto.");
        }
        if (!mensaje.Contains(esperado, StringComparison.OrdinalIgnoreCase))
        {
            throw new FallaDePaso($"El diálogo frenó con «{mensaje}» y el caso espera «{esperado}».");
        }
    }

    /// <summary>El texto del recuadro rojo del último diálogo (<c>.alert-danger</c> o <c>[role=alert]</c>).</summary>
    private static async Task<string> MensajeDelDialogoAsync(EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var texto = await e.Actuador.Pestania.EvaluarAsync("""
            (() => {
              const d = window.__pruebas.resolver({ css: '.e-dialog', ultimo: true })[0];
              if (!d) return 'sin diálogo';
              const alerta = d.querySelector('.alert-danger, [role=alert]');
              if (alerta && alerta.innerText.trim()) return alerta.innerText.trim();
              for (const el of d.querySelectorAll('*'))
                if (getComputedStyle(el).backgroundColor === 'rgb(248, 215, 218)' && el.innerText.trim()) return el.innerText.trim();
              return 'sin mensaje visible';
            })()
            """, cancelacion);
        return texto.GetString() ?? "";
    }


    /// <summary>Los avisos de error del back visibles: el bloque del aviso que contiene "Copiar para soporte".</summary>
    private static async Task<List<string>> AvisosDelBackAsync(EjecucionDeCaso e, CancellationToken cancelacion)
    {
        // Se sube desde el botón hasta el bloque que trae el título del aviso ("Error" o "Validación"), como en _pruebas-ui.
        var resultado = await e.Actuador.Pestania.EvaluarAsync("""
            (() => {
              const botones = window.__pruebas.resolver({ texto: 'Copiar para soporte' });
              return botones.map(b => {
                let nodo = b, texto = (b.innerText || '').trim();
                for (let n = 0; n < 8 && nodo.parentElement && !/error|validaci/i.test(texto); n++) {
                  nodo = nodo.parentElement; texto = (nodo.innerText || '').trim();
                }
                return texto.replace(/\n/g, ' ');
              });
            })()
            """, cancelacion);
        return resultado.ValueKind == JsonValueKind.Array ? resultado.EnumerateArray().Select(t => t.GetString() ?? "").Distinct().ToList() : [];
    }

    private static async Task<List<string>> TextosAsync(EjecucionDeCaso e, string css, CancellationToken cancelacion)
    {
        var resultado = await e.Actuador.Pestania.EvaluarAsync(
            $"window.__pruebas.resolver({JsonSerializer.Serialize(new { css })}).map(el => el.innerText || '')", cancelacion);
        return resultado.ValueKind == JsonValueKind.Array ? resultado.EnumerateArray().Select(t => t.GetString() ?? "").ToList() : [];
    }

    private static List<string> Textos(JsonNode? nodo) => nodo switch
    {
        JsonArray lista => lista.Select(n => n?.GetValue<string>() ?? "").ToList(),
        JsonValue valor when valor.TryGetValue<string>(out var s) => [s],
        _ => [],
    };

    private static bool EsPdf(string archivo)
    {
        try
        {
            using var flujo = File.OpenRead(archivo);
            var cabecera = new byte[4];
            return flujo.Read(cabecera) == 4 && cabecera.SequenceEqual("%PDF"u8.ToArray());
        }
        catch (IOException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"\s*\t\s*|\s*\n\s*")]
    private static partial Regex SeparadorDeCeldas();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();
}
