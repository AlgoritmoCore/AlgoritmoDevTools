using System.Globalization;
using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;

namespace AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;

/// <summary>
/// Valida un caso contra la sección <c>datos</c> de su camino antes de abrir la app: un dato obligatorio que falta, uno
/// que el camino no declara (casi siempre un error de tipeo), el tipo, una opción fuera de su lista, un <c>hasta</c> que
/// el camino no tiene, un camino de un motor más nuevo, o un <c>"sql"</c> con un tramo o un archivo que no se encuentran.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public static class ValidadorDeCaso
{
    /// <summary>Los problemas del caso; vacío si se puede correr.</summary>
    /// <param name="carpetaDePlanes">Donde buscar la carpeta del incidente para los <c>"sql"</c> del caso; null no busca ahí.</param>
    public static List<string> Validar(Caso caso, CatalogoDeCaminos catalogo, string? carpetaDePlanes = null)
    {
        var problemas = new List<string>();
        if (string.IsNullOrWhiteSpace(caso.Camino))
        {
            problemas.Add("no dice qué \"camino\" recorre");
            return problemas;
        }
        if (!catalogo.Caminos.TryGetValue(caso.Camino, out var camino))
        {
            var error = catalogo.Errores.FirstOrDefault(e => Path.GetFileName(e.Archivo).StartsWith(caso.Camino + ".", StringComparison.OrdinalIgnoreCase));
            problemas.Add(error is null ? $"el camino \"{caso.Camino}\" no existe" : $"el camino \"{caso.Camino}\" no carga: {error.Message}");
            return problemas;
        }
        if (camino.Motor > CatalogoDeCaminos.MotorActual)
        {
            problemas.Add($"el camino \"{camino.Nombre}\" es para el motor {camino.Motor} y este DevTools tiene el {CatalogoDeCaminos.MotorActual}: hace falta actualizar DevTools");
            return problemas;
        }

        ValidarObjeto(caso.Datos, camino.Datos, $"camino \"{camino.Nombre}\"", "", problemas);

        if (caso.Hasta is { } hasta && !camino.Tramos.Contains(hasta))
        {
            problemas.Add($"pide \"hasta\": \"{hasta}\" y el camino \"{camino.Nombre}\" no tiene ese tramo ({(camino.Tramos.Count == 0 ? "no tiene ninguno" : string.Join(", ", camino.Tramos))})");
        }

        ValidarSql(caso, camino, catalogo, carpetaDePlanes, problemas);
        return problemas;
    }

    /// <summary>
    /// Cada <c>"sql"</c> del caso: el tramo existe, la marca que lo abre se pasa sin mirar la pantalla (no está en un
    /// <c>si</c> ni en un <c>repetir</c>) y el archivo se encuentra una sola vez.
    /// </summary>
    /// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9e «SQL del incidente en los tramos».</remarks>
    private static void ValidarSql(Caso caso, Camino camino, CatalogoDeCaminos catalogo, string? carpetaDePlanes, List<string> problemas)
    {
        if (caso.Sql.Count == 0)
        {
            return;
        }
        IReadOnlyList<string> carpetasDelIncidente = carpetaDePlanes is null ? [] : IncidenteDelCaso.Carpetas(caso, carpetaDePlanes);
        foreach (var sql in caso.Sql)
        {
            if (string.IsNullOrWhiteSpace(sql.Archivo) || string.IsNullOrWhiteSpace(sql.Tramo))
            {
                problemas.Add("cada entrada de \"sql\" lleva \"tramo\" y \"archivo\"");
                continue;
            }
            if (!sql.EsDeInicio)
            {
                var indice = camino.TramosEnOrden.FindIndex(t => t.Equals(sql.Tramo, StringComparison.OrdinalIgnoreCase));
                if (indice < 0)
                {
                    problemas.Add($"el SQL {sql.Archivo} va en el tramo \"{sql.Tramo}\" y el camino \"{camino.Nombre}\" no lo tiene ({string.Join(", ", camino.TramosEnOrden.Prepend(SqlDeTramo.Inicio))})");
                    continue;
                }
                if (indice > 0 && camino.TramosEnOrden[indice - 1] is var anterior && !Interprete.SePuedeSeguirDesde(camino, catalogo, anterior))
                {
                    problemas.Add($"el SQL {sql.Archivo} va en el tramo \"{sql.Tramo}\", que empieza en la marca \"{anterior}\", y esa marca está dentro de un si o un repetir: no se sabe cuándo se pasa");
                }
            }
            if (ArchivoSql.Resolver(sql.Archivo, caso.Carpeta, camino.Carpeta, carpetasDelIncidente).Problema is { } problema)
            {
                problemas.Add($"el SQL del tramo \"{sql.Tramo}\": {problema}");
            }
        }
    }

    private static void ValidarObjeto(JsonObject datos, IReadOnlyDictionary<string, DefinicionDeDato> definiciones, string donde, string prefijo, List<string> problemas)
    {
        foreach (var (clave, definicion) in definiciones)
        {
            var requerido = definicion.Obligatorio
                || (definicion.RequiereSi is { } condicion && Plantillas.EsVerdadero(datos[condicion]));
            if (requerido && definicion.PorDefecto is null && !datos.ContainsKey(clave))
            {
                problemas.Add($"falta el dato obligatorio \"{prefijo}{clave}\" del {donde}");
            }
        }

        foreach (var (clave, valor) in datos)
        {
            // Los sql* de un caso los usan las acciones que corren SQL; no son del camino.
            if (prefijo.Length == 0 && clave.StartsWith("sql", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!definiciones.TryGetValue(clave, out var definicion))
            {
                problemas.Add($"trae el dato \"{prefijo}{clave}\", que el {donde} no declara ({string.Join(", ", definiciones.Keys)})");
                continue;
            }
            ValidarValor(valor, definicion, donde, $"{prefijo}{clave}", problemas);
        }
    }

    private static void ValidarValor(JsonNode? valor, DefinicionDeDato definicion, string donde, string ruta, List<string> problemas)
    {
        // Un texto con una variable ({hoy}, {corrida}) se calcula al correr: no se valida su tipo.
        if (valor is JsonValue texto && texto.TryGetValue<string>(out var s) && s.Contains('{'))
        {
            return;
        }

        switch (definicion.Tipo)
        {
            case "numero":
                if (!(valor is JsonValue n && (n.TryGetValue<decimal>(out _) || (n.TryGetValue<string>(out var ns) && decimal.TryParse(ns, NumberStyles.Number, Plantillas.Cultura, out _)))))
                {
                    problemas.Add($"el dato \"{ruta}\" tiene que ser un número");
                }
                break;
            case "siNo":
                if (!(valor is JsonValue b && b.TryGetValue<bool>(out _)))
                {
                    problemas.Add($"el dato \"{ruta}\" tiene que ser true o false");
                }
                break;
            case "fecha":
                if (!(valor is JsonValue f && f.TryGetValue<string>(out var fs) && DateTime.TryParseExact(fs, "dd/MM/yyyy", Plantillas.Cultura, DateTimeStyles.None, out _)))
                {
                    problemas.Add($"el dato \"{ruta}\" tiene que ser una fecha dd/MM/yyyy o {{hoy}}");
                }
                break;
            case "opcion":
                var elegido = Plantillas.ComoTexto(valor);
                if (!definicion.Valores.Contains(elegido, StringComparer.OrdinalIgnoreCase))
                {
                    problemas.Add($"el dato \"{ruta}\" vale \"{elegido}\" y el {donde} acepta {string.Join(", ", definicion.Valores)}");
                }
                break;
            case "lista":
                if (valor is not JsonArray lista)
                {
                    problemas.Add($"el dato \"{ruta}\" tiene que ser una lista");
                    break;
                }
                for (var i = 0; i < lista.Count; i++)
                {
                    if (lista[i] is JsonObject elemento)
                    {
                        ValidarObjeto(elemento, definicion.De, donde, $"{ruta}[{i}].", problemas);
                    }
                    else if (definicion.De.Count > 0)
                    {
                        problemas.Add($"el elemento {i} de \"{ruta}\" tiene que ser un objeto con {string.Join(", ", definicion.De.Keys)}");
                    }
                }
                break;
            case "objeto":
                if (valor is not JsonObject objeto)
                {
                    problemas.Add($"el dato \"{ruta}\" tiene que ser un objeto");
                    break;
                }
                ValidarObjeto(objeto, definicion.Campos, donde, $"{ruta}.", problemas);
                break;
        }
    }
}
