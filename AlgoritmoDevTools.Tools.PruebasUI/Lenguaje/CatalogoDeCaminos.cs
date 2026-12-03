using System.Text.Json.Nodes;

namespace AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

/// <summary>
/// Todos los caminos (<c>Caminos\**\*.camino.json</c>) y bloques (<c>Bloques\**\*.bloque.json</c>) del repo de pruebas,
/// leídos y validados. Lo que no valida queda en <see cref="Errores"/> con su archivo: no corta la carga del resto.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class CatalogoDeCaminos
{
    /// <summary>La versión del lenguaje que entiende este DevTools. Un camino con <c>motor</c> mayor no corre.</summary>
    public const int MotorActual = 1;

    public static readonly string[] Acciones = ["navegar", "clic", "dobleClic", "pasar", "tipear", "numero", "fecha", "elegir", "buscar", "tecla", "esperar", "verificar", "captura", "sql", "si", "repetir", "hasta", "graba", "usar", "accion"];

    private static readonly string[] ConValor = ["tipear", "numero", "fecha", "elegir", "buscar"];

    private static readonly string[] Verificaciones = ["visible", "oculto", "habilitado", "deshabilitado", "texto", "contieneTexto", "valor", "cantidad", "url"];

    public Dictionary<string, Camino> Caminos { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Camino> Bloques { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<ErrorDeCamino> Errores { get; } = [];

    public static CatalogoDeCaminos Cargar(string raiz)
    {
        var catalogo = new CatalogoDeCaminos();
        catalogo.CargarCarpeta(Path.Combine(raiz, "Caminos"), "*.camino.json", catalogo.Caminos);
        catalogo.CargarCarpeta(Path.Combine(raiz, "Bloques"), "*.bloque.json", catalogo.Bloques);

        foreach (var bloque in catalogo.Bloques.Values.ToList())
        {
            catalogo.ValidarOQuitar(bloque, catalogo.Bloques);
        }
        foreach (var camino in catalogo.Caminos.Values.ToList())
        {
            catalogo.ValidarOQuitar(camino, catalogo.Caminos);
        }
        return catalogo;
    }

    private void CargarCarpeta(string carpeta, string patron, Dictionary<string, Camino> destino)
    {
        if (!Directory.Exists(carpeta))
        {
            return;
        }
        foreach (var archivo in Directory.EnumerateFiles(carpeta, patron, SearchOption.AllDirectories).Order())
        {
            try
            {
                var camino = Camino.Leer(archivo);
                if (NombreEsperado(carpeta, archivo, patron) is { } esperado && !esperado.Equals(camino.Nombre, StringComparison.OrdinalIgnoreCase))
                {
                    Errores.Add(new ErrorDeCamino(archivo, null, $"se llama \"{camino.Nombre}\" y por su archivo tendría que llamarse \"{esperado}\": un nombre, un archivo"));
                    continue;
                }
                if (destino.TryGetValue(camino.Nombre, out var otro))
                {
                    Errores.Add(new ErrorDeCamino(archivo, null, $"\"{camino.Nombre}\" ya está definido en {otro.Archivo}"));
                    continue;
                }
                destino[camino.Nombre] = camino;
            }
            catch (ErrorDeCamino error)
            {
                Errores.Add(error);
            }
        }
    }

    private void ValidarOQuitar(Camino camino, Dictionary<string, Camino> origen)
    {
        try
        {
            Validar(camino);
        }
        catch (ErrorDeCamino error)
        {
            Errores.Add(error);
            origen.Remove(camino.Nombre);
        }
    }

    /// <summary>
    /// Que cada paso tenga una acción conocida, que los bloques y acciones nativas existan, y que toda variable usada esté
    /// declarada en <c>datos</c> (o sea la de un <c>repetir</c>): así la sección <c>datos</c> no se desactualiza.
    /// </summary>
    public void Validar(Camino camino)
    {
        var variables = new Dictionary<string, DefinicionDeDato?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (clave, definicion) in camino.Datos)
        {
            variables[clave] = definicion;
        }
        ValidarPasos(camino, camino.Pasos, variables, []);
    }

    private void ValidarPasos(Camino camino, JsonArray pasos, Dictionary<string, DefinicionDeDato?> variables, HashSet<string> enUso)
    {
        foreach (var nodo in pasos)
        {
            if (nodo is not JsonObject paso)
            {
                throw new ErrorDeCamino(camino.Archivo, null, "cada paso tiene que ser un objeto");
            }
            var accion = AccionDe(paso);
            if (accion is null && !paso.ContainsKey("paso"))
            {
                throw new ErrorDeCamino(camino.Archivo, null, $"el paso {paso.ToJsonString()} no tiene una acción conocida ({string.Join(", ", Acciones)})");
            }

            if (paso["siDefecto"] is { } siDefecto)
            {
                ValidarRodeos(camino, accion, siDefecto, variables, enUso);
            }

            switch (accion)
            {
                case "repetir":
                    ValidarReferencias(camino, new JsonArray(paso["repetir"]?.DeepClone()), variables);
                    var como = paso.Texto("como") ?? "item";
                    var lista = NombreDeVariable(paso.Texto("repetir"));
                    var interna = new Dictionary<string, DefinicionDeDato?>(variables, StringComparer.OrdinalIgnoreCase)
                    {
                        [como] = lista is not null && variables.TryGetValue(lista, out var def) && def?.Tipo == "lista"
                            ? new DefinicionDeDato { Tipo = "objeto", Campos = def.De }
                            : null,
                    };
                    ValidarPasos(camino, paso["pasos"] as JsonArray ?? throw new ErrorDeCamino(camino.Archivo, null, "repetir necesita \"pasos\""), interna, enUso);
                    continue;
                case "si":
                    ValidarReferencias(camino, new JsonArray(paso["si"]?.DeepClone()), variables);
                    ValidarPasos(camino, paso["pasos"] as JsonArray ?? throw new ErrorDeCamino(camino.Archivo, null, "si necesita \"pasos\""), variables, enUso);
                    if (paso["sino"] is JsonArray sino)
                    {
                        ValidarPasos(camino, sino, variables, enUso);
                    }
                    continue;
                case "usar":
                    var nombre = paso.Texto("usar") ?? "";
                    if (!Bloques.TryGetValue(nombre, out var bloque))
                    {
                        throw new ErrorDeCamino(camino.Archivo, null, $"usa el bloque \"{nombre}\", que no existe");
                    }
                    if (!enUso.Add(nombre))
                    {
                        throw new ErrorDeCamino(camino.Archivo, null, $"el bloque \"{nombre}\" se usa a sí mismo");
                    }
                    foreach (var tramo in bloque.TramosEnOrden)
                    {
                        camino.AgregarTramo(tramo);
                    }
                    var con = paso["con"] as JsonObject ?? [];
                    foreach (var (clave, definicion) in bloque.Datos.Where(d => d.Value.Obligatorio && d.Value.PorDefecto is null))
                    {
                        if (!con.ContainsKey(clave))
                        {
                            throw new ErrorDeCamino(camino.Archivo, null, $"usa \"{nombre}\" sin su dato obligatorio \"{clave}\"");
                        }
                    }
                    foreach (var (clave, _) in con)
                    {
                        if (!bloque.Datos.ContainsKey(clave))
                        {
                            throw new ErrorDeCamino(camino.Archivo, null, $"le pasa a \"{nombre}\" el dato \"{clave}\", que el bloque no declara");
                        }
                    }
                    ValidarReferencias(camino, new JsonArray(con.DeepClone()), variables);
                    enUso.Remove(nombre);
                    continue;
                case "accion":
                    var nativa = paso.Texto("accion") ?? "";
                    if (!AccionesNativas.Existe(nativa))
                    {
                        throw new ErrorDeCamino(camino.Archivo, null, $"la acción nativa \"{nativa}\" no existe en este DevTools ({string.Join(", ", AccionesNativas.Nombres)})");
                    }
                    break;
                case "hasta":
                    camino.AgregarTramo(paso.Texto("hasta") ?? "");
                    break;
                case "graba":
                    if (paso["graba"] is not JsonValue valor || !valor.TryGetValue<string>(out var queGraba) || string.IsNullOrWhiteSpace(queGraba))
                    {
                        throw new ErrorDeCamino(camino.Archivo, null, "\"graba\" necesita el texto de qué graba lo que sigue (\"graba\": \"da de alta la cabecera\")");
                    }
                    break;
                case "verificar":
                    if (!Verificaciones.Any(paso.ContainsKey))
                    {
                        throw new ErrorDeCamino(camino.Archivo, null, $"verificar necesita qué verificar: {string.Join(", ", Verificaciones)}");
                    }
                    break;
            }

            if (accion is not null && ConValor.Contains(accion) && !paso.ContainsKey("valor") && !(accion == "elegir" && paso.ContainsKey("posicion")))
            {
                throw new ErrorDeCamino(camino.Archivo, null, $"\"{accion}\" necesita \"valor\"");
            }
            // Los rodeos ya se validaron, cada uno con sus variables (los de una lista pueden tener su propio repetir).
            var sinRodeos = (JsonObject)paso.DeepClone();
            sinRodeos.Remove("siDefecto");
            ValidarReferencias(camino, new JsonArray(sinRodeos), variables);
        }
    }

    /// <summary>
    /// <c>siDefecto</c>: por cada defecto (<c>DI-nnn</c>), un objeto con las claves que cambian en el mismo paso o una
    /// lista de pasos que lo reemplazan. Va en un paso que hace algo en la pantalla, y el rodeo no lleva marcas
    /// <c>hasta</c> ni <c>graba</c>: corre sólo si el paso falla, así que los tramos y la zona que graba no lo ven.
    /// </summary>
    private void ValidarRodeos(Camino camino, string? accion, JsonNode siDefecto, Dictionary<string, DefinicionDeDato?> variables, HashSet<string> enUso)
    {
        if (accion is null or "si" or "repetir" or "usar" or "hasta" or "graba")
        {
            throw new ErrorDeCamino(camino.Archivo, null, $"\"siDefecto\" va en un paso que hace algo en la pantalla, no en {(accion is null ? "un paso sin acción" : $"un \"{accion}\"")}");
        }
        if (siDefecto is not JsonObject rodeos || rodeos.Count == 0)
        {
            throw new ErrorDeCamino(camino.Archivo, null, "\"siDefecto\" necesita el rodeo de cada defecto: { \"DI-020\": { \"posicion\": 1 } }");
        }
        foreach (var (numero, rodeo) in rodeos)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(numero, @"^DI-\d+$"))
            {
                throw new ErrorDeCamino(camino.Archivo, null, $"\"siDefecto\" lleva números de defecto (DI-nnn), no \"{numero}\"");
            }
            switch (rodeo)
            {
                case JsonObject cambios:
                    if (cambios.ContainsKey("siDefecto") || cambios.ContainsKey("paso") || (AccionDe(cambios) is { } otra && otra != accion))
                    {
                        throw new ErrorDeCamino(camino.Archivo, null, $"el rodeo de {numero} es un objeto: cambia claves del mismo paso (sin \"paso\", \"siDefecto\" ni otra acción). Para hacer otra cosa, una lista de pasos");
                    }
                    ValidarReferencias(camino, new JsonArray(cambios.DeepClone()), variables);
                    break;
                case JsonArray pasos:
                    if (MarcaEnElRodeo(pasos) is { } marca)
                    {
                        throw new ErrorDeCamino(camino.Archivo, null, $"el rodeo de {numero} tiene una marca \"{marca}\": un rodeo no lleva marcas");
                    }
                    ValidarPasos(camino, pasos, variables, enUso);
                    break;
                default:
                    throw new ErrorDeCamino(camino.Archivo, null, $"el rodeo de {numero} tiene que ser un objeto (claves que cambian en el paso) o una lista de pasos");
            }
        }
    }

    /// <summary>La primera marca <c>hasta</c> o <c>graba</c> de los pasos, entrando en los <c>si</c> y los <c>repetir</c>.</summary>
    private static string? MarcaEnElRodeo(JsonArray pasos) => pasos.OfType<JsonObject>().Select(paso => AccionDe(paso) switch
    {
        "hasta" or "graba" => AccionDe(paso),
        _ => (paso["pasos"] is JsonArray adentro ? MarcaEnElRodeo(adentro) : null) ?? (paso["sino"] is JsonArray sino ? MarcaEnElRodeo(sino) : null),
    }).FirstOrDefault(m => m is not null);

    private static void ValidarReferencias(Camino camino, JsonNode nodo, Dictionary<string, DefinicionDeDato?> variables)
    {
        foreach (var ruta in Plantillas.Referencias(nodo))
        {
            var partes = ruta.Split('.');
            if (!variables.TryGetValue(partes[0], out var definicion))
            {
                throw new ErrorDeCamino(camino.Archivo, null, $"usa {{{ruta}}} y no declara \"{partes[0]}\" en \"datos\"");
            }
            // Un campo de un objeto declarado (o de la variable de un repetir sobre una lista declarada) también se valida.
            for (var i = 1; i < partes.Length && definicion is not null && definicion.Campos.Count > 0; i++)
            {
                if (!definicion.Campos.TryGetValue(partes[i], out definicion))
                {
                    throw new ErrorDeCamino(camino.Archivo, null, $"usa {{{ruta}}} y \"{string.Join('.', partes[..i])}\" no declara el campo \"{partes[i]}\"");
                }
            }
        }
    }

    /// <summary>
    /// El nombre que corresponde al archivo: <c>Caminos\...\X.camino.json</c> es el camino "X" (la carpeta es el dominio y
    /// la UF, que no entran en el nombre); <c>Bloques\Tema\X.bloque.json</c> es el bloque "Tema/X".
    /// </summary>
    private static string? NombreEsperado(string carpeta, string archivo, string patron)
    {
        var sufijo = patron.TrimStart('*');
        var nombre = Path.GetFileName(archivo);
        if (!nombre.EndsWith(sufijo, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        nombre = nombre[..^sufijo.Length];
        if (sufijo != ".bloque.json")
        {
            return nombre;
        }
        var tema = Path.GetDirectoryName(Path.GetRelativePath(carpeta, archivo));
        return string.IsNullOrEmpty(tema) ? nombre : $"{tema.Replace(Path.DirectorySeparatorChar, '/')}/{nombre}";
    }

    /// <summary>La acción de un paso: la primera clave que es una acción conocida.</summary>
    public static string? AccionDe(JsonObject paso) => paso.Select(p => p.Key).FirstOrDefault(k => Acciones.Contains(k));

    private static string? NombreDeVariable(string? texto) =>
        texto is { Length: > 2 } && texto.StartsWith('{') && texto.EndsWith('}') ? texto[1..^1].Split('.')[0] : null;
}
