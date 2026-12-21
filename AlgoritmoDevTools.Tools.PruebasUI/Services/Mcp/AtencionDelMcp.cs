using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Corrida;
using AlgoritmoDevTools.Tools.PruebasUI.Lenguaje;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services.Mcp;

/// <summary>
/// Lo que hace cada herramienta del MCP, sobre el <see cref="ServicioDePruebas"/> del DevTools abierto. Vive acá, y no en
/// el servidor del pipe del Shell, para poder probarla sin pipe. Nada de lo que devuelve trae cookies, la sesión guardada
/// ni credenciales; las rutas de archivos van absolutas, para que Claude las lea con sus herramientas.
/// </summary>
/// <param name="confirmar">Decide si corre lo que graba (título, mensaje): en DevTools acepta solo, salvo que se haya pedido preguntar.</param>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».</remarks>
public sealed class AtencionDelMcp(ServicioDePruebas servicio, Func<string, string, Task<bool>> confirmar)
{
    /// <summary>Lo más que <c>estado</c> espera a que termine la tanda: el límite de una llamada MCP es corto.</summary>
    public const int EsperaMaxima = 60;

    // Consola y red del paso que falló: las últimas, para no mandarle a Claude miles de líneas.
    private const int LineasMaximas = 80;

    /// <summary>Atiende un pedido. Nunca lanza: un error vuelve como respuesta con su código.</summary>
    public async Task<RespuestaDelMcp> AtenderAsync(PedidoDelMcp pedido, CancellationToken cancelacion)
    {
        try
        {
            var argumentos = pedido.Argumentos ?? [];
            JsonNode resultado = pedido.Herramienta switch
            {
                "ping" => new JsonObject { ["devtools"] = Environment.ProcessPath, ["pipe"] = CanalDelMcp.NombreDelPipeDeEsteDevTools },
                "listar_casos" => ListarCasos(Texto(argumentos, "filtro")),
                "validar" => Validar(Texto(argumentos, "pedido")),
                "correr" => await CorrerAsync(argumentos),
                "estado" => await EstadoAsync(Texto(argumentos, "corrida"), Entero(argumentos, "esperar_seg") ?? 0, cancelacion),
                "detener" => Detener(),
                "leer_falla" => LeerFalla(Requerido(argumentos, "corrida"), Requerido(argumentos, "caso")),
                "estado_del_entorno" => await EstadoDelEntornoAsync(cancelacion),
                "reiniciar_front" => await ReiniciarFrontAsync(cancelacion),
                _ => throw new ErrorDelMcp(CodigosDelMcp.Argumentos, $"No existe la herramienta «{pedido.Herramienta}»."),
            };
            return new RespuestaDelMcp(pedido.Id, true, resultado);
        }
        catch (ErrorDelMcp error)
        {
            return new RespuestaDelMcp(pedido.Id, false, Error: error.Codigo, Detalle: error.Message);
        }
        catch (Exception ex)
        {
            return new RespuestaDelMcp(pedido.Id, false, Error: CodigosDelMcp.Interno, Detalle: ex.Message);
        }
    }

    // ── listar_casos y validar ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Los casos del repo, con el mismo filtro que el árbol de la pantalla: un pedazo del nombre o de la ruta.</summary>
    private JsonArray ListarCasos(string? filtro)
    {
        var configuracion = servicio.Configuracion();
        var catalogo = servicio.Catalogo();
        var ultimos = servicio.Repositorio.UltimosResultados();
        var casos = new JsonArray();
        foreach (var archivo in BuscadorDeCasos.Todos(configuracion.Casos))
        {
            var relativo = Path.GetRelativePath(configuracion.Casos, archivo);
            if (!string.IsNullOrEmpty(filtro) && !relativo.Contains(filtro, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var nombre = Path.GetFileNameWithoutExtension(archivo);
            var fila = new JsonObject
            {
                ["pedido"] = nombre,
                ["carpeta"] = Path.GetDirectoryName(relativo) ?? "",
                ["archivo"] = archivo,
            };
            try
            {
                var caso = Caso.Leer(archivo);
                var camino = catalogo.Caminos.GetValueOrDefault(caso.Camino);
                fila["camino"] = caso.Camino;
                fila["graba"] = ZonaQueGraba.PuedeGrabar(camino, catalogo, caso.Hasta, caso.Repetible, porTramos: false, sql: caso.Sql);
                fila["tramos"] = Lista(camino?.TramosEnOrden ?? []);
            }
            catch (Exception ex)
            {
                fila["problema"] = ex.Message;
            }
            if (ultimos.GetValueOrDefault(nombre) is { } ultimo)
            {
                fila["ultimo"] = new JsonObject
                {
                    ["resultado"] = ultimo.Resultado,
                    ["corrida"] = ultimo.Corrida,
                    ["fecha"] = ultimo.Fecha?.ToLocalTime().ToString("dd/MM HH:mm"),
                    ["paso"] = ultimo.Paso,
                };
            }
            casos.Add(fila);
        }
        return casos;
    }

    /// <summary>Errores de esquema y de <c>datos</c> de los casos del pedido (sin pedido, todo el repo) y de los caminos.</summary>
    private JsonObject Validar(string? pedido)
    {
        var configuracion = servicio.Configuracion();
        var catalogo = servicio.Catalogo();
        var archivos = string.IsNullOrWhiteSpace(pedido) ? BuscadorDeCasos.Todos(configuracion.Casos) : BuscadorDeCasos.Buscar(configuracion.Casos, [pedido]);
        if (archivos.Count == 0 && !string.IsNullOrWhiteSpace(pedido))
        {
            throw new ErrorDelMcp(CodigosDelMcp.NoEncontrado, $"No hay casos para «{pedido}».");
        }
        var plan = Plan.Armar(archivos, catalogo, carpetaDePlanes: configuracion.CarpetaDePlanes);
        var errores = new JsonArray();
        foreach (var error in catalogo.Errores)
        {
            errores.Add(new JsonObject { ["archivo"] = error.Archivo, ["linea"] = error.Linea, ["mensaje"] = error.Motivo });
        }
        foreach (var paso in plan.Pasos.Where(p => p.Problema is not null))
        {
            errores.Add(new JsonObject { ["archivo"] = paso.Archivo, ["mensaje"] = paso.Problema });
        }
        return new JsonObject { ["casos"] = archivos.Count, ["valido"] = errores.Count == 0, ["errores"] = errores };
    }

    // ── correr, estado y detener ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Arranca la tanda y devuelve el id de la corrida enseguida, sin esperar que levante el entorno ni que corra. Lo que
    /// graba pasa antes por <c>confirmar</c>, que en DevTools sólo pregunta si se pidió (desatendido por defecto).
    /// </summary>
    private async Task<JsonObject> CorrerAsync(JsonObject argumentos)
    {
        var pedido = Requerido(argumentos, "pedido");
        if (servicio.Ocupado)
        {
            throw new ErrorDelMcp(CodigosDelMcp.Ocupado, DescribirOcupado());
        }
        var desde = Texto(argumentos, "desde");
        var hasta = Texto(argumentos, "hasta");
        var opciones = new OpcionesDeCorrida(
            Lento: Booleano(argumentos, "lento"),
            Aislado: Booleano(argumentos, "aislado"),
            Tramo: desde is null && hasta is null ? null : new TramoPedido(hasta, desde));
        var plan = servicio.Planear([pedido], opciones);
        if (plan.Pasos.Count == 0)
        {
            throw new ErrorDelMcp(CodigosDelMcp.NoEncontrado, $"No hay casos para «{pedido}».");
        }
        if (plan.Pasos.Where(p => p.Problema is not null).ToList() is { Count: > 0 } invalidos)
        {
            throw new ErrorDelMcp(CodigosDelMcp.NoValida,
                string.Join(Environment.NewLine, invalidos.Select(p => $"{p.Archivo}: {p.Problema}")));
        }
        if (plan.Pasos.Where(p => p.Graba).ToList() is { Count: > 0 } graban)
        {
            var sql = graban.SelectMany(p => p.Sql.Select(s => $"  · {Path.GetFileNameWithoutExtension(p.Archivo)}: {s}")).ToList();
            var mensaje = $"Claude Code pide correr «{pedido}»{(opciones.Tramo is { } t ? $" ({(t.Desde is null ? "" : $"desde {t.Desde} ")}hasta {t.Hasta ?? "el final"})" : "")}.{Environment.NewLine}{Environment.NewLine}"
                + $"{graban.Count} de {plan.Pasos.Count} casos graban en la base local: {string.Join(", ", graban.Select(p => Path.GetFileNameWithoutExtension(p.Archivo)))}."
                + (sql.Count > 0 ? $"{Environment.NewLine}{Environment.NewLine}SQL que corren:{Environment.NewLine}{string.Join(Environment.NewLine, sql)}" : "")
                + $"{Environment.NewLine}{Environment.NewLine}¿Correr?";
            if (!await confirmar("Pruebas de pantalla · pedido de Claude Code", mensaje))
            {
                throw new ErrorDelMcp(CodigosDelMcp.Rechazado, "No se confirmó en DevTools: la tanda graba y no corrió nada.");
            }
        }

        var armada = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tanda = Task.Run(() => servicio.CorrerAsync([pedido], opciones, id => armada.TrySetResult(id)));
        if (await Task.WhenAny(armada.Task, tanda) != armada.Task)
        {
            // Terminó sin armarse: otro la ganó entre el chequeo de arriba y este arranque, o el plan falló.
            var motivo = tanda.Exception?.GetBaseException().Message ?? "la tanda no arrancó";
            throw new ErrorDelMcp(servicio.Ocupado ? CodigosDelMcp.Ocupado : CodigosDelMcp.Interno, servicio.Ocupado ? DescribirOcupado() : motivo);
        }
        return new JsonObject { ["corrida"] = armada.Task.Result, ["casos"] = plan.Pasos.Count };
    }

    /// <summary>
    /// La tanda en curso o una corrida anterior. Con <paramref name="esperarSeg"/> espera hasta ese tiempo y vuelve antes
    /// si la tanda termina.
    /// </summary>
    private async Task<JsonObject> EstadoAsync(string? corrida, int esperarSeg, CancellationToken cancelacion)
    {
        var enCurso = servicio.Tanda;
        if (corrida is not null && enCurso?.Corrida != corrida)
        {
            return CorridaAnterior(corrida);
        }
        var limite = DateTime.UtcNow.AddSeconds(Math.Clamp(esperarSeg, 0, EsperaMaxima));
        while (DateTime.UtcNow < limite && servicio.Tanda is { Fin: null } && (corrida is null || servicio.Tanda.Corrida == corrida))
        {
            await Task.Delay(500, cancelacion);
        }
        enCurso = servicio.Tanda;
        var estado = new JsonObject
        {
            ["actividad"] = servicio.Actividad.ToString(),
            ["detalle"] = servicio.DetalleDeActividad ?? servicio.DescribirActividad(),
        };
        if (enCurso is null)
        {
            return estado;
        }
        estado["corrida"] = enCurso.Corrida;
        estado["pedido"] = enCurso.Pedido;
        estado["terminada"] = enCurso.Fin is not null;
        estado["inicio"] = enCurso.Inicio.ToString("dd/MM HH:mm:ss");
        estado["fin"] = enCurso.Fin?.ToString("dd/MM HH:mm:ss");
        estado["resumen"] = $"{enCurso.Ok} OK · {enCurso.Fallas} fallaron · {enCurso.Defectos} por defectos conocidos · {enCurso.Casos.Count(c => c.Estado is "esperando" or "corriendo")} pendientes · {enCurso.Casos.Count(c => c.Estado == "CORTADO")} cortados";
        estado["avisos"] = Lista(enCurso.Avisos);
        var casos = new JsonArray();
        foreach (var caso in enCurso.Casos.ToList())
        {
            casos.Add(new JsonObject
            {
                ["caso"] = caso.Nombre,
                ["carpeta"] = caso.Carpeta,
                ["estado"] = caso.Estado,
                ["paso"] = caso.Paso,
                ["motivo"] = caso.Motivo,
                ["segundos"] = caso.Segundos,
                ["tramosPasados"] = Lista(caso.TramosPasados),
                ["alertas"] = Lista(caso.Alertas),
                ["desdeElUltimoOk"] = caso.DesdeElUltimoOk,
            });
        }
        estado["casos"] = casos;
        return estado;
    }

    private JsonObject CorridaAnterior(string corrida)
    {
        var guardada = servicio.Repositorio.CorridaPorId(corrida)
            ?? throw new ErrorDelMcp(CodigosDelMcp.NoEncontrado, $"No hay una corrida «{corrida}» en el historial.");
        var casos = new JsonArray();
        foreach (var r in servicio.Repositorio.ResultadosDe(corrida))
        {
            casos.Add(new JsonObject { ["caso"] = r.Caso, ["carpeta"] = r.Carpeta, ["estado"] = r.Resultado, ["paso"] = r.Paso, ["motivo"] = r.Motivo, ["segundos"] = r.Segundos, ["hasta"] = r.Hasta });
        }
        return new JsonObject
        {
            ["actividad"] = servicio.Actividad.ToString(),
            ["corrida"] = guardada.Id,
            ["pedido"] = guardada.Pedido,
            ["terminada"] = guardada.Fin is not null,
            ["inicio"] = guardada.Inicio.ToLocalTime().ToString("dd/MM HH:mm:ss"),
            ["casos"] = casos,
        };
    }

    private JsonObject Detener()
    {
        var ocupado = servicio.Ocupado;
        servicio.Detener();
        return new JsonObject { ["detenida"] = ocupado, ["detalle"] = ocupado ? "Se pidió detener la tanda." : "No había nada corriendo." };
    }

    // ── leer_falla ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// El paso que falló (de <c>registro.json</c>) con su consola y su red, <c>errores.txt</c>, <c>notificaciones.txt</c>,
    /// qué cambió desde el último OK, los defectos que coinciden y las capturas del paso.
    /// </summary>
    private JsonObject LeerFalla(string corrida, string caso)
    {
        var carpeta = Path.Combine(servicio.CarpetaDeResultados, corrida, caso);
        if (!Directory.Exists(carpeta))
        {
            throw new ErrorDelMcp(CodigosDelMcp.NoEncontrado, $"No hay resultados de «{caso}» en la corrida «{corrida}» ({carpeta}).");
        }
        var registro = RegistroDePasos.Leer(carpeta);
        var falla = registro.LastOrDefault(e => e.Resultado == "falla");
        var fila = servicio.Repositorio.ResultadosDe(corrida).FirstOrDefault(r => r.Caso.Equals(caso, StringComparison.OrdinalIgnoreCase));
        var configuracion = servicio.Configuracion();
        var archivoDelCaso = BuscadorDeCasos.Todos(configuracion.Casos).FirstOrDefault(a => Path.GetFileNameWithoutExtension(a).Equals(caso, StringComparison.OrdinalIgnoreCase));
        string? archivoDelCamino = null;
        if (archivoDelCaso is not null)
        {
            try
            {
                archivoDelCamino = servicio.Catalogo().Caminos.GetValueOrDefault(Caso.Leer(archivoDelCaso).Camino)?.Archivo;
            }
            catch (Exception)
            {
                // Un caso que no se lee no tapa la falla: va sin el camino.
            }
        }

        var resultado = new JsonObject
        {
            ["corrida"] = corrida,
            ["caso"] = caso,
            ["resultado"] = fila?.Resultado,
            ["motivo"] = fila?.Motivo ?? falla?.Motivo,
            ["carpeta"] = carpeta,
            ["archivoDelCaso"] = archivoDelCaso,
            ["archivoDelCamino"] = archivoDelCamino,
            ["errores"] = LeerTexto(Path.Combine(carpeta, "errores.txt")),
            ["notificaciones"] = LeerTexto(Path.Combine(carpeta, "notificaciones.txt")),
            ["desdeElUltimoOk"] = fila is null ? null : servicio.Repositorio.DesdeElUltimoOk(fila),
            ["defectoConocido"] = fila?.DefectoConocido,
            ["defectosQueCoinciden"] = fila?.Alertas,
        };
        if (falla is not null)
        {
            resultado["paso"] = new JsonObject
            {
                ["numero"] = falla.N,
                ["paso"] = falla.Paso,
                ["tipo"] = falla.Tipo,
                ["selector"] = falla.Selector?.DeepClone(),
                ["motivo"] = falla.Motivo,
                ["intentos"] = falla.Intentos,
                ["esperando"] = Lista(falla.Esperando),
                ["ms"] = falla.Ms,
                ["consola"] = Lista(falla.Consola.TakeLast(LineasMaximas)),
                ["red"] = Lista(falla.Red.TakeLast(LineasMaximas)),
                ["capturas"] = Lista(falla.Capturas.Select(c => Path.Combine(carpeta, c)).Where(File.Exists)),
            };
        }
        else
        {
            // Sin paso fallido en el registro (el caso no llegó a abrir la app): las capturas sueltas de la carpeta.
            resultado["capturas"] = Lista(Directory.GetFiles(carpeta, "*.png").Order(StringComparer.OrdinalIgnoreCase));
        }
        return resultado;
    }

    // ── estado_del_entorno y reiniciar_front ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Back, front, sesión, catálogo y permisos de Seguridad, y si tye corre con watch. De la sesión sólo dice si está
    /// vigente; de los permisos, cuántas acciones faltan.
    /// </summary>
    private async Task<JsonObject> EstadoDelEntornoAsync(CancellationToken cancelacion)
    {
        var configuracion = servicio.Configuracion();
        var resultado = new JsonObject();

        if (servicio.Back is { } back)
        {
            var estado = await back.EstadoAsync(cancelacion);
            resultado["back"] = new JsonObject
            {
                ["responde"] = estado.Responde,
                ["servicios"] = estado.Servicios,
                ["listos"] = estado.Listos,
                ["noListos"] = Lista(estado.NoListos),
                ["conWatch"] = back.ConWatch,
            };
        }
        else
        {
            resultado["back"] = new JsonObject { ["detalle"] = "DevTools no tiene registrado el back: no se puede mirar." };
        }

        await servicio.Front.RevisarAsync(configuracion.UrlBase, cancelacion);
        var appResponde = await ChequeoDeInstalacion.AppRespondeAsync(configuracion.UrlBase, cancelacion);
        resultado["front"] = new JsonObject
        {
            ["estado"] = servicio.Front.Estado.ToString(),
            ["detalle"] = servicio.Front.Detalle,
            ["url"] = configuracion.UrlBase,
            ["appResponde"] = appResponde,
            ["log"] = servicio.Front.Log,
        };

        if (servicio.Ocupado)
        {
            resultado["sesion"] = new JsonObject { ["vigente"] = null, ["detalle"] = $"sin revisar: está {servicio.DescribirActividad()}" };
        }
        else if (!appResponde)
        {
            resultado["sesion"] = new JsonObject { ["vigente"] = null, ["detalle"] = "sin revisar: la app no responde" };
        }
        else
        {
            var (vigente, detalle) = await servicio.EstadoDeSesionAsync(cancelacion);
            resultado["sesion"] = new JsonObject { ["vigente"] = vigente, ["detalle"] = detalle };
        }

        var catalogo = await SeguridadLocal.CatalogoAsync(configuracion, cancelacion);
        var credenciales = servicio.CredencialesGuardadas();
        var permisos = await SeguridadLocal.PermisosAsync(configuracion, credenciales?.Usuario, credenciales?.GrupoEconomico, cancelacion);
        resultado["seguridad"] = new JsonObject
        {
            ["catalogoOk"] = catalogo.Ok,
            ["catalogo"] = catalogo.Detalle,
            ["hayQueCompilar"] = catalogo.HayQueCompilar,
            ["permisosOk"] = permisos.Ok,
            ["accionesQueFaltan"] = permisos.Faltan.Count,
            ["tieneAdministradorGeneral"] = permisos.TieneAdministradorGeneral,
        };
        return resultado;
    }

    /// <summary>Reinicia el front compilando, sin esperar a que responda (la próxima tanda lo espera). Uno ajeno no se toca.</summary>
    private async Task<JsonObject> ReiniciarFrontAsync(CancellationToken cancelacion)
    {
        if (servicio.Ocupado)
        {
            throw new ErrorDelMcp(CodigosDelMcp.Ocupado, $"No se reinicia el front con {DescribirOcupado()}: cortaría la tanda.");
        }
        var configuracion = servicio.Configuracion();
        await servicio.Front.RevisarAsync(configuracion.UrlBase, cancelacion);
        if (servicio.Front.Estado == EstadoDelFront.Ajeno)
        {
            throw new ErrorDelMcp(CodigosDelMcp.FrontAjeno, $"El front lo levantó otro ({servicio.Front.Detalle}): DevTools no lo corta. Reinicialo donde corre.");
        }
        _ = Task.Run(() => servicio.Front.ReiniciarAsync(servicio.ComandoDelFront(compilar: true), cortarAjeno: false), CancellationToken.None);
        return new JsonObject
        {
            ["reiniciando"] = true,
            ["detalle"] = $"Reiniciando el front compilando. La próxima tanda espera a que responda en {configuracion.UrlBase}; la salida va a {servicio.Front.Log}.",
        };
    }

    // ── Auxiliares ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>«Corriendo f2-4 (2 de 5 casos)», o lo que esté haciendo.</summary>
    private string DescribirOcupado()
    {
        if (servicio.Tanda is { Fin: null } tanda)
        {
            var actual = tanda.Casos.FirstOrDefault(c => c.Estado == "corriendo");
            var hechos = tanda.Casos.Count(c => c.Estado is not ("esperando" or "corriendo"));
            return actual is null
                ? $"Está {servicio.DescribirActividad()}: {tanda.Pedido} (corrida {tanda.Corrida}, {hechos} de {tanda.Casos.Count} casos)."
                : $"Corriendo {actual.Nombre} ({hechos + 1} de {tanda.Casos.Count} casos) de {tanda.Pedido} (corrida {tanda.Corrida}).";
        }
        return $"Está {servicio.DescribirActividad()}.";
    }

    private static string? LeerTexto(string archivo) => File.Exists(archivo) ? File.ReadAllText(archivo) : null;

    private static JsonArray Lista(IEnumerable<string> textos) => new([.. textos.Select(t => (JsonNode?)JsonValue.Create(t))]);

    private static string? Texto(JsonObject argumentos, string nombre) =>
        argumentos[nombre] is JsonValue valor && valor.TryGetValue<string>(out var texto) && !string.IsNullOrWhiteSpace(texto) ? texto.Trim() : null;

    private static string Requerido(JsonObject argumentos, string nombre) =>
        Texto(argumentos, nombre) ?? throw new ErrorDelMcp(CodigosDelMcp.Argumentos, $"Falta «{nombre}».");

    private static bool Booleano(JsonObject argumentos, string nombre) =>
        argumentos[nombre] is JsonValue valor && valor.TryGetValue<bool>(out var si) && si;

    private static int? Entero(JsonObject argumentos, string nombre) =>
        argumentos[nombre] is JsonValue valor && valor.TryGetValue<int>(out var numero) ? numero : null;
}
