using System.Text.Json;
using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

/// <summary>
/// Corre los pasos de un camino sobre la pestaña: resuelve las variables de cada paso con el ámbito del caso, lo anota
/// en el registro y lo ejecuta con el <see cref="Actuador"/>. <c>si</c>, <c>repetir</c> y <c>usar</c> abren su propio
/// ámbito; <c>hasta</c> corta el caso bien cuando llega al tramo que pide el caso, y <c>graba</c> también, pero sólo si
/// la corrida frena antes de grabar («Sólo repetibles»). Al empezar y al pasar cada marca corre los <c>"sql"</c> del caso
/// para el tramo que sigue.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static class Interprete
{
    /// <summary>Corre el caso entero. Termina bien al llegar a su <c>hasta</c>; si falla, tira la falla con el paso.</summary>
    public static async Task CorrerAsync(EjecucionDeCaso ejecucion, CancellationToken cancelacion)
    {
        var ambito = ejecucion.Caso.Ambito(ejecucion.CorridaDelAmbito ?? ejecucion.Corrida, ejecucion.Camino);
        ejecucion.Saltando = ejecucion.Desde is not null;
        try
        {
            if (ejecucion.Desde is null && !ejecucion.SqlAlEmpezarCorrido)
            {
                ejecucion.SqlAlEmpezarCorrido = true;
                await SqlDelTramoAsync(SqlDeTramo.AntesDe(ejecucion.Caso, ejecucion.Camino, null), ambito, ejecucion, cancelacion);
            }
            await PasosAsync(ejecucion.Camino.Pasos, ambito, ejecucion, cancelacion);
        }
        catch (HastaAlcanzado alcanzado)
        {
            ejecucion.Alcanzado = alcanzado.Tramo;
            return;
        }
        catch (FrenoAntesDeGrabar freno)
        {
            ejecucion.FrenoAntesDeGrabar = freno.QueGraba;
            return;
        }
        if (ejecucion.Saltando)
        {
            throw new InvalidOperationException($"No se encontró la marca «{ejecucion.Desde}» para seguir desde ella.");
        }
    }

    /// <summary>
    /// Corre los SQL de <c>inicio</c> y del primer tramo antes de abrir la app. Devuelve false si la corrida es «Sólo
    /// repetibles» y había alguno que graba: el caso termina bien ahí, sin correr ese ni los que siguen (queda en
    /// <see cref="EjecucionDeCaso.FrenoAntesDeGrabar"/>); los <c>idempotente</c> de antes sí corren.
    /// </summary>
    /// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9e «SQL del incidente en los tramos».</remarks>
    public static async Task<bool> SqlAlEmpezarAsync(EjecucionDeCaso ejecucion, CancellationToken cancelacion)
    {
        ejecucion.SqlAlEmpezarCorrido = true;
        var ambito = ejecucion.Caso.Ambito(ejecucion.CorridaDelAmbito ?? ejecucion.Corrida, ejecucion.Camino);
        try
        {
            await SqlDelTramoAsync(SqlDeTramo.AntesDe(ejecucion.Caso, ejecucion.Camino, null), ambito, ejecucion, cancelacion);
            return true;
        }
        catch (FrenoAntesDeGrabar freno)
        {
            ejecucion.FrenoAntesDeGrabar = freno.QueGraba;
            return false;
        }
    }

    /// <summary>
    /// Si se puede seguir desde la marca <paramref name="tramo"/> sin volver a correr lo de arriba: la marca tiene que
    /// estar en los pasos del camino o en un <c>usar</c>, nunca dentro de un <c>si</c> o un <c>repetir</c>, porque para
    /// saber si se entra o cuántas veces habría que mirar la pantalla.
    /// </summary>
    public static bool SePuedeSeguirDesde(Camino camino, CatalogoDeCaminos catalogo, string tramo)
    {
        bool Buscar(JsonArray pasos, int profundidad) => profundidad < 10 && pasos.OfType<JsonObject>().Any(paso =>
            CatalogoDeCaminos.AccionDe(paso) switch
            {
                "hasta" => tramo.Equals(paso.Texto("hasta"), StringComparison.OrdinalIgnoreCase),
                "usar" => catalogo.Bloques.TryGetValue(paso.Texto("usar") ?? "", out var bloque) && Buscar(bloque.Pasos, profundidad + 1),
                _ => false,
            });
        return Buscar(camino.Pasos, 0);
    }

    private static async Task PasosAsync(JsonArray pasos, Ambito ambito, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        foreach (var nodo in pasos)
        {
            cancelacion.ThrowIfCancellationRequested();
            if (!e.Saltando && e.AntesDeCadaPaso is { } antes)
            {
                await antes(cancelacion);
            }
            await PasoAsync((JsonObject)nodo!, ambito, e, cancelacion);
        }
    }

    private static async Task PasoAsync(JsonObject paso, Ambito ambito, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var accion = CatalogoDeCaminos.AccionDe(paso);
        if (e.Saltando)
        {
            // Siguiendo desde una marca: lo de arriba ya se hizo en la pestaña. Sólo se entra a los "usar", que no miran la pantalla.
            if (accion == "hasta")
            {
                var marca = Plantillas.Texto(paso.Texto("hasta")!, ambito);
                if (!e.TramosPasados.Contains(marca, StringComparer.OrdinalIgnoreCase))
                {
                    e.TramosPasados.Add(marca);
                }
                e.Saltando = !marca.Equals(e.Desde, StringComparison.OrdinalIgnoreCase);
                if (!e.Saltando)
                {
                    // Los SQL de los tramos ya pasados no vuelven a correr; los del que sigue a la marca, sí.
                    await SqlDelTramoAsync(SqlDeTramo.AntesDe(e.Caso, e.Camino, marca), ambito, e, cancelacion);
                }
                return;
            }
            if (accion != "usar")
            {
                return;
            }
        }
        if (paso.Texto("paso") is { } nombre)
        {
            e.Paso(Plantillas.Texto(nombre, ambito));
        }
        if (accion is null)
        {
            return;
        }

        // Los de control no se registran como paso propio: se registran los pasos que corren adentro.
        switch (accion)
        {
            case "si":
                var condicion = await CondicionAsync(paso["si"], ambito, e, cancelacion);
                if (condicion)
                {
                    await PasosAsync((JsonArray)paso["pasos"]!, new Ambito(ambito), e, cancelacion);
                }
                else if (paso["sino"] is JsonArray sino)
                {
                    await PasosAsync(sino, new Ambito(ambito), e, cancelacion);
                }
                return;
            case "repetir":
                var lista = Plantillas.Resolver(paso["repetir"], ambito) as JsonArray ?? [];
                var como = paso.Texto("como") ?? "item";
                foreach (var elemento in lista)
                {
                    var interno = new Ambito(ambito);
                    interno.Definir(como, elemento?.DeepClone());
                    await PasosAsync((JsonArray)paso["pasos"]!, interno, e, cancelacion);
                }
                return;
            case "usar":
                var bloque = e.Catalogo.Bloques[paso.Texto("usar")!];
                var parametros = new Ambito(ambito);
                foreach (var (clave, definicion) in bloque.Datos.Where(d => d.Value.PorDefecto is not null))
                {
                    parametros.Definir(clave, definicion.PorDefecto!.DeepClone());
                }
                // Un dato opcional que el caso no trae no se le pasa al bloque: adentro, su "si" da falso.
                foreach (var (clave, valor) in paso["con"] as JsonObject ?? [])
                {
                    try
                    {
                        parametros.Definir(clave, Plantillas.Resolver(valor, ambito));
                    }
                    catch (DatoFaltante)
                    {
                    }
                }
                await PasosAsync(bloque.Pasos, parametros, e, cancelacion);
                return;
            case "hasta":
                var tramo = Plantillas.Texto(paso.Texto("hasta")!, ambito);
                if (e.Caso.Hasta is { } pedido && pedido.Equals(tramo, StringComparison.OrdinalIgnoreCase))
                {
                    throw new HastaAlcanzado(tramo);
                }
                if (!e.TramosPasados.Contains(tramo, StringComparer.OrdinalIgnoreCase))
                {
                    e.TramosPasados.Add(tramo);
                }
                await SqlDelTramoAsync(SqlDeTramo.AntesDe(e.Caso, e.Camino, tramo), ambito, e, cancelacion);
                return;
            case "graba":
                // Punto de no retorno: lo que sigue graba. Con «Sólo repetibles» el caso termina acá, bien; si no, sigue.
                if (e.FrenarAntesDeGrabar)
                {
                    throw new FrenoAntesDeGrabar(Plantillas.Texto(paso.Texto("graba")!, ambito));
                }
                return;
        }

        try
        {
            await RegistradoAsync(accion, paso, ambito, e, cancelacion);
        }
        catch (Exception falla) when (falla is not OperationCanceledException and not HastaAlcanzado
            && paso["siDefecto"] is JsonObject rodeos && RodeoPara(rodeos, falla.Message, e) is { } rodeo)
        {
            // Un defecto registrado y abierto que se sabe rodear: el caso sigue por el rodeo y el resultado lo dice.
            var nombreDelPaso = e.PasoActual;
            e.Rodeos.Add($"{rodeo.Numero} en «{nombreDelPaso}»");
            e.Paso($"{nombreDelPaso} (rodeo de {rodeo.Numero})");
            if (rodeo.Pasos is JsonArray pasosDelRodeo)
            {
                await PasosAsync(pasosDelRodeo, new Ambito(ambito), e, cancelacion);
            }
            else
            {
                // Un objeto cambia claves del mismo paso ("posicion": 1 en lugar del valor) y lo vuelve a hacer.
                var alternativo = (JsonObject)paso.DeepClone();
                alternativo.Remove("siDefecto");
                alternativo.Remove("paso");
                foreach (var (clave, valor) in (JsonObject)rodeo.Pasos)
                {
                    alternativo[clave] = valor?.DeepClone();
                }
                await RegistradoAsync(accion, alternativo, ambito, e, cancelacion);
            }
        }
    }

    /// <summary>
    /// El rodeo de <c>siDefecto</c> que vale para esta falla: el primero cuyo defecto está registrado, sigue abierto y
    /// es el que la falla delata. Uno corregido (o que no está en <c>Defectos\</c>) no se rodea: la falla queda.
    /// </summary>
    private static (string Numero, JsonNode Pasos)? RodeoPara(JsonObject rodeos, string falla, EjecucionDeCaso e)
    {
        foreach (var (numero, pasos) in rodeos)
        {
            if (pasos is not null && e.Defectos.FirstOrDefault(d => d.Numero.Equals(numero, StringComparison.OrdinalIgnoreCase)) is { Abierto: true } defecto
                && defecto.Delata(falla))
            {
                return (defecto.Numero, pasos);
            }
        }
        return null;
    }

    /// <summary>Resuelve el paso, lo anota en el registro (con su falla, si la hay) y lo hace.</summary>
    private static async Task RegistradoAsync(string accion, JsonObject paso, Ambito ambito, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        // El rodeo no se resuelve con el paso: un dato suyo que el caso no trae no puede hacer fallar el paso normal.
        if (paso.ContainsKey("siDefecto"))
        {
            paso = (JsonObject)paso.DeepClone();
            paso.Remove("siDefecto");
        }
        var resuelto = (JsonObject)Plantillas.Resolver(paso, ambito)!;
        var registro = e.Actuador.Registro;
        var selector = resuelto[accion] as JsonObject;
        if (registro is not null)
        {
            await registro.EmpezarAsync(e.Actuador.Pestania, e.PasoActual, accion, selector, cancelacion);
        }
        Exception? falla = null;
        try
        {
            await EjecutarAsync(accion, resuelto, e, cancelacion);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not HastaAlcanzado)
        {
            falla = ex;
            throw;
        }
        finally
        {
            if (registro is not null)
            {
                await registro.TerminarAsync(e.Actuador.Pestania, falla, CancellationToken.None);
            }
        }
    }

    private static async Task EjecutarAsync(string accion, JsonObject paso, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var actuador = e.Actuador;
        var valor = Plantillas.ComoTexto(paso["valor"]);
        switch (accion)
        {
            case "navegar":
                // Con "rutas", el valor es una clave (la pantalla del caso) y la ruta sale del mapa.
                var destino = paso.Texto("navegar")!;
                if (paso["rutas"] is JsonObject rutas)
                {
                    destino = rutas.Texto(destino) ?? throw new FallaDePaso($"No hay ruta para \"{destino}\": {string.Join(", ", rutas.Select(r => r.Key))}.");
                }
                // Ruteo interno de Blazor: cargar la dirección recargaría el WASM y volvería a arrancar de cero.
                await actuador.Pestania.EvaluarAsync($"Blazor.navigateTo({JsonSerializer.Serialize(destino)})", cancelacion);
                await EsperasDeLaApp.QuietoAsync(actuador, cancelacion);
                break;
            case "clic":
                await actuador.ClicAsync(paso["clic"]!, paso.Booleano("forzar"), cancelacion);
                break;
            case "dobleClic":
                await actuador.DobleClicAsync(paso["dobleClic"]!, paso.Booleano("forzar"), cancelacion);
                break;
            case "pasar":
                await actuador.PasarAsync(paso["pasar"]!, cancelacion);
                break;
            case "tipear":
                await actuador.TipearAsync(paso["tipear"]!, valor, paso.Entero("pausaMs") ?? 0, cancelacion);
                break;
            case "numero":
                // Un AlgNumeric toma el valor al salir del campo.
                await actuador.TipearAsync(paso["numero"]!, valor, 0, cancelacion);
                await actuador.Pestania.TeclaAsync("Tab", cancelacion);
                break;
            case "fecha":
                // Los AlgDatePicker muestran dd-MM-yyyy; los datos vienen dd/MM/yyyy (o {hoy}).
                await actuador.TipearAsync(paso["fecha"]!, valor.Replace('/', '-'), 0, cancelacion);
                await actuador.Pestania.TeclaAsync("Tab", cancelacion);
                await EsperasDeLaApp.QuietoAsync(actuador, cancelacion);
                break;
            case "elegir":
                // Con "posicion" elige la opción por su lugar en la lista (1 es la primera), sin mirar el texto: la que sale
                // en blanco, por ejemplo, como rodeo de un defecto.
                if (paso.Entero("posicion") is { } posicion)
                {
                    await EsperasDeLaApp.ElegirPorPosicionAsync(actuador, paso["elegir"]!, posicion, cancelacion);
                }
                else
                {
                    await EsperasDeLaApp.ElegirAsync(actuador, paso["elegir"]!, valor, cancelacion);
                }
                await EsperasDeLaApp.QuietoAsync(actuador, cancelacion);
                break;
            case "buscar":
                await BuscarAsync(actuador, paso["buscar"]!, valor, paso.Texto("tipeo"), cancelacion);
                break;
            case "tecla":
                await actuador.Pestania.TeclaAsync(paso.Texto("tecla")!, cancelacion);
                break;
            case "esperar":
                await EsperarAsync(paso, e, cancelacion);
                break;
            case "verificar":
                await VerificarAsync(paso, actuador, cancelacion);
                break;
            case "captura":
                await File.WriteAllBytesAsync(Path.Combine(e.Carpeta, $"{paso.Texto("captura")}.png"), await actuador.Pestania.CapturarAsync(cancelacion), cancelacion);
                break;
            case "sql":
                await SqlAsync(paso, e, cancelacion);
                break;
            case "accion":
                await AccionesNativas.EjecutarAsync(paso.Texto("accion")!, paso, e, cancelacion);
                break;
        }
    }

    /// <summary>
    /// <c>si</c> sobre un dato ("{desdeTramite}": un dato opcional que el caso no trae es falso), sobre lo que se ve
    /// (<c>{"visible": selector}</c>, <c>{"oculto": selector}</c>), sobre el valor de un campo
    /// (<c>{"valor": selector, "es": "x"}</c> o <c>"contiene"</c>; <c>"no": true</c> lo niega) o sobre dos textos
    /// (<c>{"igual": ["{pantalla}", "DespachoProductos"]}</c>).
    /// </summary>
    private static async Task<bool> CondicionAsync(JsonNode? condicion, Ambito ambito, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        JsonNode? resuelta;
        try
        {
            resuelta = Plantillas.Resolver(condicion, ambito);
        }
        catch (DatoFaltante) when (condicion is JsonValue)
        {
            return false;
        }
        if (resuelta is not JsonObject objeto)
        {
            return Plantillas.EsVerdadero(resuelta);
        }
        bool resultado;
        if ((objeto["visible"] ?? objeto["oculto"]) is { } selector)
        {
            var hay = (await e.Actuador.LeerAsync(selector, cancelacion)).Cantidad > 0;
            resultado = objeto.ContainsKey("visible") ? hay : !hay;
        }
        else if (objeto["valor"] is JsonObject campo)
        {
            var actual = (await e.Actuador.LeerAsync(campo, cancelacion)).Valor ?? "";
            resultado = objeto.Texto("es") is { } es
                ? actual.Trim().Equals(es.Trim(), StringComparison.OrdinalIgnoreCase)
                : actual.Contains(objeto.Texto("contiene") ?? "", StringComparison.OrdinalIgnoreCase);
        }
        else if (objeto["igual"] is JsonArray par && par.Count == 2)
        {
            resultado = Plantillas.ComoTexto(par[0]).Equals(Plantillas.ComoTexto(par[1]), StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            throw new FallaDePaso($"si no sabe {condicion?.ToJsonString()}: se acepta un dato, visible, oculto, valor o igual.");
        }
        return resultado != objeto.Booleano("no");
    }

    private static async Task EsperarAsync(JsonObject paso, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var actuador = e.Actuador;
        var timeout = paso.Entero("timeoutMs") ?? actuador.Opciones.TimeoutMs;
        switch (paso["esperar"])
        {
            case JsonValue v when v.TryGetValue<int>(out var ms):
                await Task.Delay(ms, cancelacion);
                return;
            case JsonValue v when v.GetValue<string>() == "quieto":
                await EsperasDeLaApp.QuietoAsync(actuador, cancelacion, paso.Entero("timeoutMs") ?? 15000);
                return;
            case JsonValue v when v.GetValue<string>() == "espacioDeTrabajo":
                await EsperasDeLaApp.EspacioDeTrabajoAsync(actuador, e.App, cancelacion);
                return;
            case JsonValue v when v.GetValue<string>() == "arranque":
                // Recarga la app: lo que AutoMapper informe al arrancar queda para SinMapeosDuplicados.
                e.MapeosDuplicados = await EsperasDeLaApp.ArranqueAsync(actuador, e.App, cancelacion);
                return;
            case JsonObject selector:
                var oculto = paso.Booleano("oculto");
                if (!await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(selector, ct)).Cantidad > 0 != oculto, timeout, cancelacion))
                {
                    throw new FallaDePaso($"{Actuador.Describir(selector)} {(oculto ? "no se fue" : "no apareció")} en {timeout / 1000} s.");
                }
                return;
            default:
                throw new FallaDePaso($"esperar no sabe {paso["esperar"]?.ToJsonString()}: se acepta quieto, espacioDeTrabajo, arranque, milisegundos o un selector.");
        }
    }

    private static Task VerificarAsync(JsonObject paso, Actuador actuador, CancellationToken cancelacion)
    {
        string[] tipos = ["visible", "oculto", "habilitado", "deshabilitado", "texto", "contieneTexto", "valor", "cantidad", "url"];
        var que = tipos.First(paso.ContainsKey);
        var valor = paso[que] is JsonValue v && v.TryGetValue<bool>(out _) ? null : Plantillas.ComoTexto(paso[que]);
        return actuador.VerificarAsync(paso["verificar"]!, que, valor, paso.Booleano("no"), paso.Entero("timeoutMs"), cancelacion);
    }

    /// <summary>
    /// Tipea la primera palabra de 3 letras o más en un buscador (AlgSearch) y elige la opción que contiene la última;
    /// gana la exacta. Con una sola coincidencia el buscador elige solo y no muestra la lista: alcanza con que el campo
    /// quede con el texto. Sale de <c>Pantalla.ElegirBuscandoAsync</c> de <c>_pruebas-ui</c>.
    /// </summary>
    private static async Task BuscarAsync(Actuador actuador, JsonNode campo, string texto, string? tipeo, CancellationToken cancelacion)
    {
        var actual = await actuador.LeerAsync(campo, cancelacion);
        if (actual.Valor?.Contains(texto, StringComparison.OrdinalIgnoreCase) == true)
        {
            return;
        }
        var palabras = texto.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        tipeo ??= palabras.FirstOrDefault(p => p.Length >= 3) ?? texto;
        await actuador.TipearAsync(campo, tipeo, 100, cancelacion);

        var opciones = new JsonObject { ["css"] = ".e-popup-open li.e-list-item", ["conTexto"] = palabras[^1] };
        var exacta = new JsonObject { ["css"] = ".e-popup-open li.e-list-item", ["conTexto"] = texto, ["conTextoExacto"] = true, ["primero"] = true };
        if (await actuador.EsperarAsync(async ct => (await actuador.LeerAsync(opciones, ct)).Cantidad > 0, 15000, cancelacion))
        {
            opciones["primero"] = true;
            await actuador.ClicAsync((await actuador.LeerAsync(exacta, cancelacion)).Cantidad > 0 ? exacta : opciones, cancelacion: cancelacion);
        }
        else if ((await actuador.LeerAsync(campo, cancelacion)).Valor?.Contains(palabras[^1], StringComparison.OrdinalIgnoreCase) != true)
        {
            throw new FallaDePaso($"El buscador no ofreció «{texto}».");
        }
        await Task.Delay(2000, cancelacion);
        await EsperasDeLaApp.QuietoAsync(actuador, cancelacion);
    }

    /// <summary>
    /// Los SQL que el caso nombra para el tramo que empieza: cada uno es un paso propio del registro. Con «Sólo
    /// repetibles» frena antes del primero que graba, porque un SQL modifica la base igual que un alta; los marcados
    /// <c>idempotente</c> corren igual.
    /// </summary>
    private static async Task SqlDelTramoAsync(IReadOnlyList<SqlDeTramo> entradas, Ambito ambito, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        foreach (var sql in entradas)
        {
            if (e.FrenarAntesDeGrabar && sql.Graba)
            {
                throw new FrenoAntesDeGrabar($"corre {sql.Archivo}");
            }
            e.Paso($"SQL antes de «{sql.Tramo}»: {sql.Archivo}");
            var paso = new JsonObject
            {
                ["sql"] = sql.Archivo,
                ["contiene"] = new JsonArray(sql.Contiene.Select(t => (JsonNode?)JsonValue.Create(t)).ToArray()),
                ["noContiene"] = new JsonArray(sql.NoContiene.Select(t => (JsonNode?)JsonValue.Create(t)).ToArray()),
            };
            await RegistradoAsync("sql", paso, ambito, e, cancelacion);
        }
    }

    /// <summary>Corre un .sql (<see cref="ArchivoSql"/>: del caso, del camino o del incidente) y controla <c>contiene</c> / <c>noContiene</c>.</summary>
    private static async Task SqlAsync(JsonObject paso, EjecucionDeCaso e, CancellationToken cancelacion)
    {
        var archivo = paso.Texto("sql")!;
        var resolucion = ArchivoSql.Resolver(archivo, e.Caso.Carpeta, e.Camino.Carpeta, e.CarpetasDelIncidente);
        var ruta = resolucion.Ruta ?? throw new FallaDePaso($"No se puede correr el SQL: {resolucion.Problema}.");
        var salida = await e.BaseLocal.CorrerArchivoAsync(ruta, cancelacion);
        await File.WriteAllTextAsync(Path.Combine(e.Carpeta, $"sql-{Path.GetFileNameWithoutExtension(archivo)}.txt"), salida, cancelacion);
        foreach (var texto in Lista(paso["contiene"]).Where(t => !salida.Contains(t)))
        {
            throw new FallaDePaso($"La base no trae «{texto}». Salida: {salida.Trim()}");
        }
        foreach (var texto in Lista(paso["noContiene"]).Where(t => salida.Contains(t)))
        {
            throw new FallaDePaso($"La base trae «{texto}», que no tenía que estar. Salida: {salida.Trim()}");
        }
    }

    private static IEnumerable<string> Lista(JsonNode? nodo) => nodo switch
    {
        JsonArray lista => lista.Select(Plantillas.ComoTexto).Where(t => t.Length > 0),
        JsonValue => [Plantillas.ComoTexto(nodo)],
        _ => [],
    };
}
