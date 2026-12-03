using System.Text.Encodings.Web;
using System.Text.Json;
using AlgoritmoDevTools.Core.Abstractions;
using Microsoft.Data.Sqlite;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

/// <summary>Una corrida: cuándo, qué se pidió y con qué código y navegador.</summary>
public sealed record CorridaGuardada(string Id, DateTime Inicio, DateTime? Fin, string Pedido, string? CodigoUi, string? CodigoBack, string? CodigoPruebas, string? Navegador);

/// <summary>Un caso corrido. <c>Resultado</c> es OK, FALLO, DEFECTO (la falla de un defecto registrado y abierto) o CORTADO.</summary>
public sealed record ResultadoDeCaso(
    string Corrida,
    string Caso,
    string Carpeta,
    string? Item,
    string Camino,
    string? Cp,
    string Resultado,
    string? Paso,
    string? Motivo,
    double Segundos,
    string? Alertas,
    string HuellaCamino,
    string HuellaCaso,
    string? DefectoConocido = null,
    DateTime? Fecha = null,
    string? Hasta = null,
    string? HuellaTramo = null);

/// <summary>El último resultado de un caso corrido hasta un tramo (<c>Hasta</c> null: entero).</summary>
public sealed record ResultadoDeTramo(string? Hasta, string Resultado, string? HuellaTramo, DateTime Fecha, string? Paso, string? Motivo, string Corrida);

/// <summary>Una grabación que todavía no se guardó en el repo: lo grabado, para revisarlo antes de guardar.</summary>
public sealed record GrabacionPendiente(string Nombre, DateTime Fecha, string Contenido);

/// <summary>
/// La base SQLite de la herramienta (<c>%LOCALAPPDATA%\AlgoritmoDevTools\PruebasUI\data.db</c>): preferencias, la sesión
/// cifrada, el historial de corridas y las grabaciones pendientes de guardar.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class RepositorioDePruebas
{
    private static readonly JsonSerializerOptions Formato = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly IToolStorage _almacenamiento;

    public RepositorioDePruebas(IToolStorage almacenamiento)
    {
        _almacenamiento = almacenamiento;
        using var db = _almacenamiento.OpenConnection();
        using var comando = db.CreateCommand();
        comando.CommandText = """
            CREATE TABLE IF NOT EXISTS PREFERENCIAS (Clave TEXT PRIMARY KEY, Valor TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS SESION (
              UrlBase TEXT PRIMARY KEY, Cifrado BLOB NOT NULL, VenceUtc TEXT NOT NULL, GuardadaUtc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS CORRIDAS (
              Corrida TEXT PRIMARY KEY, InicioUtc TEXT NOT NULL, FinUtc TEXT NULL, Pedido TEXT NOT NULL,
              CodigoUi TEXT NULL, CodigoBack TEXT NULL, CodigoPruebas TEXT NULL, Navegador TEXT NULL);
            CREATE TABLE IF NOT EXISTS RESULTADOS (
              Corrida TEXT NOT NULL, Caso TEXT NOT NULL, Carpeta TEXT NOT NULL, Item TEXT NULL, Camino TEXT NOT NULL,
              Cp TEXT NULL, Resultado TEXT NOT NULL, Paso TEXT NULL, Motivo TEXT NULL, Segundos REAL NOT NULL, Alertas TEXT NULL,
              HuellaCamino TEXT NOT NULL, HuellaCaso TEXT NOT NULL, DefectoConocido TEXT NULL, FechaUtc TEXT NOT NULL,
              PRIMARY KEY (Corrida, Caso));
            CREATE INDEX IF NOT EXISTS IX_RESULTADOS_CASO ON RESULTADOS (Caso, Corrida);
            CREATE TABLE IF NOT EXISTS GRABACIONES (Nombre TEXT PRIMARY KEY, FechaUtc TEXT NOT NULL, Contenido TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS CREDENCIALES (UrlBase TEXT PRIMARY KEY, Cifrado BLOB NOT NULL, Fallaron INTEGER NOT NULL DEFAULT 0, GuardadasUtc TEXT NOT NULL);
            """;
        comando.ExecuteNonQuery();
        // Hasta dónde corrió el caso y la huella de esos pasos: lo que aprueba cada tramo al correr por tramos.
        AgregarColumna(db, "RESULTADOS", "Hasta");
        AgregarColumna(db, "RESULTADOS", "HuellaTramo");
        // Un resultado por tramo y corrida: una pasada aprueba cada marca que el caso pasó ("" = el caso entero).
        using var tramos = Comando(db, """
            CREATE TABLE IF NOT EXISTS TRAMOS (
              Corrida TEXT NOT NULL, Caso TEXT NOT NULL, Hasta TEXT NOT NULL, Resultado TEXT NOT NULL, HuellaTramo TEXT NOT NULL,
              Paso TEXT NULL, Motivo TEXT NULL, FechaUtc TEXT NOT NULL, PRIMARY KEY (Corrida, Caso, Hasta));
            CREATE INDEX IF NOT EXISTS IX_TRAMOS_CASO ON TRAMOS (Caso, FechaUtc);
            -- Las corridas que anotaron su tramo en RESULTADOS antes de que existiera TRAMOS no pierden la aprobación.
            INSERT OR IGNORE INTO TRAMOS (Corrida, Caso, Hasta, Resultado, HuellaTramo, Paso, Motivo, FechaUtc)
            SELECT Corrida, Caso, COALESCE(Hasta, ''), Resultado, HuellaTramo, Paso, Motivo, FechaUtc
            FROM RESULTADOS WHERE HuellaTramo IS NOT NULL;
            """);
        tramos.ExecuteNonQuery();
    }

    /// <summary>Anota lo que pasó con cada tramo en una corrida del caso.</summary>
    public void AnotarTramos(string corrida, string caso, IEnumerable<ResultadoDeTramo> tramos)
    {
        using var db = _almacenamiento.OpenConnection();
        using var transaccion = db.BeginTransaction();
        foreach (var t in tramos)
        {
            using var comando = Comando(db, """
                INSERT OR REPLACE INTO TRAMOS (Corrida, Caso, Hasta, Resultado, HuellaTramo, Paso, Motivo, FechaUtc)
                VALUES ($co, $ca, $h, $r, $ht, $p, $m, $f)
                """, ("$co", corrida), ("$ca", caso), ("$h", t.Hasta ?? ""), ("$r", t.Resultado), ("$ht", t.HuellaTramo ?? ""),
                ("$p", t.Paso), ("$m", t.Motivo), ("$f", t.Fecha.ToUniversalTime().ToString("O")));
            comando.Transaction = transaccion;
            comando.ExecuteNonQuery();
        }
        transaccion.Commit();
    }

    private static void AgregarColumna(SqliteConnection db, string tabla, string columna)
    {
        using var existe = Comando(db, $"SELECT COUNT(*) FROM pragma_table_info('{tabla}') WHERE name = $c", ("$c", columna));
        if (Convert.ToInt32(existe.ExecuteScalar()) == 0)
        {
            using var agregar = Comando(db, $"ALTER TABLE {tabla} ADD COLUMN {columna} TEXT NULL");
            agregar.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// El último resultado del caso en cada tramo (clave "" = entero, sin <c>hasta</c>). Las corridas anteriores a guardar
    /// los tramos no cuentan: no se sabe hasta dónde llegaron.
    /// </summary>
    public Dictionary<string, List<ResultadoDeTramo>> HistoriaPorTramo(string caso)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, """
            SELECT Hasta, Resultado, HuellaTramo, FechaUtc, Paso, Motivo, Corrida FROM TRAMOS
            WHERE Caso = $caso ORDER BY FechaUtc DESC
            """, ("$caso", caso));
        using var lector = comando.ExecuteReader();
        var historia = new Dictionary<string, List<ResultadoDeTramo>>(StringComparer.OrdinalIgnoreCase);
        while (lector.Read())
        {
            var hasta = Texto(lector, 0) is { Length: > 0 } h ? h : null;
            if (!historia.TryGetValue(hasta ?? "", out var filas))
            {
                historia[hasta ?? ""] = filas = [];
            }
            filas.Add(new ResultadoDeTramo(hasta, lector.GetString(1), Texto(lector, 2),
                DateTime.Parse(lector.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind), Texto(lector, 4), Texto(lector, 5), lector.GetString(6)));
        }
        return historia;
    }

    public string CarpetaDeDatos => _almacenamiento.DataFolder;

    public string? Preferencia(string clave)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "SELECT Valor FROM PREFERENCIAS WHERE Clave = $c", ("$c", clave));
        return comando.ExecuteScalar() as string;
    }

    public void GuardarPreferencia(string clave, string? valor)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = valor is null
            ? Comando(db, "DELETE FROM PREFERENCIAS WHERE Clave = $c", ("$c", clave))
            : Comando(db, "INSERT INTO PREFERENCIAS (Clave, Valor) VALUES ($c, $v) ON CONFLICT(Clave) DO UPDATE SET Valor = $v", ("$c", clave), ("$v", valor));
        comando.ExecuteNonQuery();
    }

    public (byte[] Cifrado, DateTime Vence)? Sesion(string urlBase)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "SELECT Cifrado, VenceUtc FROM SESION WHERE UrlBase = $u", ("$u", urlBase));
        using var lector = comando.ExecuteReader();
        return lector.Read() ? ((byte[])lector["Cifrado"], DateTime.Parse(lector.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind)) : null;
    }

    public void GuardarSesion(string urlBase, byte[] cifrado, DateTime venceUtc)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, """
            INSERT INTO SESION (UrlBase, Cifrado, VenceUtc, GuardadaUtc) VALUES ($u, $c, $v, $g)
            ON CONFLICT(UrlBase) DO UPDATE SET Cifrado = $c, VenceUtc = $v, GuardadaUtc = $g
            """, ("$u", urlBase), ("$c", cifrado), ("$v", venceUtc.ToString("O")), ("$g", DateTime.UtcNow.ToString("O")));
        comando.ExecuteNonQuery();
    }

    public void BorrarSesion(string urlBase)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "DELETE FROM SESION WHERE UrlBase = $u", ("$u", urlBase));
        comando.ExecuteNonQuery();
    }

    public void EmpezarCorrida(CorridaGuardada corrida)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, """
            INSERT INTO CORRIDAS (Corrida, InicioUtc, Pedido, CodigoUi, CodigoBack, CodigoPruebas, Navegador)
            VALUES ($id, $i, $p, $ui, $b, $pr, $n)
            """, ("$id", corrida.Id), ("$i", corrida.Inicio.ToUniversalTime().ToString("O")), ("$p", corrida.Pedido),
            ("$ui", corrida.CodigoUi), ("$b", corrida.CodigoBack), ("$pr", corrida.CodigoPruebas), ("$n", corrida.Navegador));
        comando.ExecuteNonQuery();
    }

    public void TerminarCorrida(string id)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "UPDATE CORRIDAS SET FinUtc = $f WHERE Corrida = $id", ("$id", id), ("$f", DateTime.UtcNow.ToString("O")));
        comando.ExecuteNonQuery();
    }

    public void Anotar(ResultadoDeCaso r)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, """
            INSERT OR REPLACE INTO RESULTADOS (Corrida, Caso, Carpeta, Item, Camino, Cp, Resultado, Paso, Motivo, Segundos, Alertas, HuellaCamino, HuellaCaso, DefectoConocido, FechaUtc, Hasta, HuellaTramo)
            VALUES ($co, $ca, $cp, $it, $cm, $cps, $r, $p, $m, $s, $a, $hc, $hk, $d, $f, $h, $ht)
            """, ("$co", r.Corrida), ("$ca", r.Caso), ("$cp", r.Carpeta), ("$it", r.Item), ("$cm", r.Camino), ("$cps", r.Cp), ("$r", r.Resultado),
            ("$p", r.Paso), ("$m", r.Motivo), ("$s", r.Segundos), ("$a", r.Alertas), ("$hc", r.HuellaCamino), ("$hk", r.HuellaCaso),
            ("$d", r.DefectoConocido), ("$f", (r.Fecha ?? DateTime.UtcNow).ToUniversalTime().ToString("O")), ("$h", r.Hasta), ("$ht", r.HuellaTramo));
        comando.ExecuteNonQuery();
    }

    /// <summary>El último resultado de cada caso, por nombre: el caso se reconoce por su nombre, no por su carpeta.</summary>
    public Dictionary<string, ResultadoDeCaso> UltimosResultados()
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, """
            SELECT r.* FROM RESULTADOS r
            JOIN (SELECT Caso, MAX(FechaUtc) AS Ultima FROM RESULTADOS GROUP BY Caso) u ON u.Caso = r.Caso AND u.Ultima = r.FechaUtc
            """);
        return Leer(comando).GroupBy(r => r.Caso, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    }

    public List<CorridaGuardada> CorridasRecientes(int cuantas = 30)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "SELECT * FROM CORRIDAS ORDER BY InicioUtc DESC LIMIT $n", ("$n", cuantas));
        using var lector = comando.ExecuteReader();
        var corridas = new List<CorridaGuardada>();
        while (lector.Read())
        {
            corridas.Add(new CorridaGuardada(
                lector.GetString(0),
                DateTime.Parse(lector.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind).ToLocalTime(),
                lector.IsDBNull(2) ? null : DateTime.Parse(lector.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind).ToLocalTime(),
                lector.GetString(3),
                Texto(lector, 4), Texto(lector, 5), Texto(lector, 6), Texto(lector, 7)));
        }
        return corridas;
    }

    public CorridaGuardada? CorridaPorId(string id) => CorridasRecientes(int.MaxValue).FirstOrDefault(c => c.Id == id);

    public List<ResultadoDeCaso> ResultadosDe(string corrida)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "SELECT * FROM RESULTADOS WHERE Corrida = $c ORDER BY FechaUtc", ("$c", corrida));
        return Leer(comando);
    }

    /// <summary>
    /// Para una falla: cuándo anduvo el caso por última vez y qué cambió desde entonces (repos, camino, caso). Si no
    /// cambió nada, la causa está en los datos o en el entorno, no en el código.
    /// </summary>
    public string DesdeElUltimoOk(ResultadoDeCaso actual)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, """
            SELECT r.*, c.CodigoUi, c.CodigoBack, c.CodigoPruebas FROM RESULTADOS r JOIN CORRIDAS c ON c.Corrida = r.Corrida
            WHERE r.Caso = $caso AND r.Resultado = 'OK' AND r.Corrida <> $corrida ORDER BY r.FechaUtc DESC LIMIT 1
            """, ("$caso", actual.Caso), ("$corrida", actual.Corrida));
        using var lector = comando.ExecuteReader();
        if (!lector.Read())
        {
            return "Este caso nunca pasó en una corrida anterior, así que no hay una versión buena contra la cual comparar qué cambió.";
        }
        var cuando = DateTime.Parse(lector.GetString(lector.GetOrdinal("FechaUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind).ToLocalTime();
        var ahora = CorridaPorId(actual.Corrida);
        var cambios = new List<string>();
        void Comparar(string nombre, string columna, string? hoy)
        {
            var antes = Texto(lector, lector.GetOrdinal(columna));
            if (antes != hoy)
            {
                cambios.Add($"{nombre} ({antes ?? "?"} → {hoy ?? "?"})");
            }
        }
        Comparar("ui", "CodigoUi", ahora?.CodigoUi);
        Comparar("back", "CodigoBack", ahora?.CodigoBack);
        Comparar("pruebas", "CodigoPruebas", ahora?.CodigoPruebas);
        if (lector.GetString(lector.GetOrdinal("HuellaCamino")) != actual.HuellaCamino)
        {
            cambios.Add("el camino o sus bloques");
        }
        if (lector.GetString(lector.GetOrdinal("HuellaCaso")) != actual.HuellaCaso)
        {
            cambios.Add("el caso");
        }
        return cambios.Count == 0
            ? $"Pasó por última vez el {cuando:dd/MM HH:mm} con el mismo código, camino y caso: la causa está en los datos o en el entorno."
            : $"Pasó por última vez el {cuando:dd/MM HH:mm}; desde entonces cambió: {string.Join(", ", cambios)}.";
    }

    /// <summary>
    /// Escribe el historial en el formato de <c>historial.jsonl</c> de <c>_pruebas-ui</c>, una línea por caso, más
    /// <c>"herramienta": "devtools"</c>: para comparar las dos herramientas mientras conviven.
    /// </summary>
    public int ExportarJsonl(string archivo)
    {
        var corridas = CorridasRecientes(int.MaxValue).ToDictionary(c => c.Id);
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "SELECT * FROM RESULTADOS ORDER BY FechaUtc");
        var lineas = Leer(comando).Select(r =>
        {
            var corrida = corridas.GetValueOrDefault(r.Corrida);
            return JsonSerializer.Serialize(new
            {
                fecha = r.Fecha?.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:ss"),
                corrida = r.Corrida,
                caso = r.Caso,
                carpeta = r.Carpeta,
                item = r.Item,
                camino = r.Camino,
                cp = r.Cp?.Split(',', StringSplitOptions.RemoveEmptyEntries),
                resultado = r.Resultado == "OK" ? "OK" : "FALLÓ",
                paso = r.Paso,
                motivo = r.Motivo,
                segundos = Math.Round(r.Segundos, 1),
                codigo = new Dictionary<string, string?> { ["ui"] = corrida?.CodigoUi, ["back"] = corrida?.CodigoBack, ["pruebas"] = corrida?.CodigoPruebas },
                huellaCamino = r.HuellaCamino,
                huellaCaso = r.HuellaCaso,
                alertas = r.Alertas?.Split(" | ", StringSplitOptions.RemoveEmptyEntries),
                defectoConocido = r.DefectoConocido,
                herramienta = "devtools",
            }, Formato);
        }).ToList();
        File.WriteAllLines(archivo, lineas);
        return lineas.Count;
    }

    /// <summary>Las credenciales cifradas para el login automático y si el último intento falló.</summary>
    public (byte[] Cifrado, bool Fallaron)? Credenciales(string urlBase)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "SELECT Cifrado, Fallaron FROM CREDENCIALES WHERE UrlBase = $u", ("$u", urlBase));
        using var lector = comando.ExecuteReader();
        return lector.Read() ? ((byte[])lector["Cifrado"], lector.GetInt64(1) != 0) : null;
    }

    public void GuardarCredenciales(string urlBase, byte[] cifrado)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, """
            INSERT INTO CREDENCIALES (UrlBase, Cifrado, Fallaron, GuardadasUtc) VALUES ($u, $c, 0, $g)
            ON CONFLICT(UrlBase) DO UPDATE SET Cifrado = $c, Fallaron = 0, GuardadasUtc = $g
            """, ("$u", urlBase), ("$c", cifrado), ("$g", DateTime.UtcNow.ToString("O")));
        comando.ExecuteNonQuery();
    }

    public void MarcarCredencialesFallidas(string urlBase)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "UPDATE CREDENCIALES SET Fallaron = 1 WHERE UrlBase = $u", ("$u", urlBase));
        comando.ExecuteNonQuery();
    }

    public void BorrarCredenciales(string urlBase)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "DELETE FROM CREDENCIALES WHERE UrlBase = $u", ("$u", urlBase));
        comando.ExecuteNonQuery();
    }

    public List<GrabacionPendiente> GrabacionesPendientes()
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "SELECT Nombre, FechaUtc, Contenido FROM GRABACIONES ORDER BY FechaUtc DESC");
        using var lector = comando.ExecuteReader();
        var grabaciones = new List<GrabacionPendiente>();
        while (lector.Read())
        {
            grabaciones.Add(new(lector.GetString(0), DateTime.Parse(lector.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind).ToLocalTime(), lector.GetString(2)));
        }
        return grabaciones;
    }

    public void GuardarGrabacion(string nombre, string contenido)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, """
            INSERT INTO GRABACIONES (Nombre, FechaUtc, Contenido) VALUES ($n, $f, $c)
            ON CONFLICT(Nombre) DO UPDATE SET FechaUtc = $f, Contenido = $c
            """, ("$n", nombre), ("$f", DateTime.UtcNow.ToString("O")), ("$c", contenido));
        comando.ExecuteNonQuery();
    }

    public void BorrarGrabacion(string nombre)
    {
        using var db = _almacenamiento.OpenConnection();
        using var comando = Comando(db, "DELETE FROM GRABACIONES WHERE Nombre = $n", ("$n", nombre));
        comando.ExecuteNonQuery();
    }

    private static SqliteCommand Comando(SqliteConnection db, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        var comando = db.CreateCommand();
        comando.CommandText = sql;
        foreach (var (nombre, valor) in parametros)
        {
            comando.Parameters.AddWithValue(nombre, valor ?? DBNull.Value);
        }
        return comando;
    }

    private static List<ResultadoDeCaso> Leer(SqliteCommand comando)
    {
        using var lector = comando.ExecuteReader();
        var resultados = new List<ResultadoDeCaso>();
        while (lector.Read())
        {
            resultados.Add(new ResultadoDeCaso(
                lector.GetString(lector.GetOrdinal("Corrida")),
                lector.GetString(lector.GetOrdinal("Caso")),
                lector.GetString(lector.GetOrdinal("Carpeta")),
                Texto(lector, lector.GetOrdinal("Item")),
                lector.GetString(lector.GetOrdinal("Camino")),
                Texto(lector, lector.GetOrdinal("Cp")),
                lector.GetString(lector.GetOrdinal("Resultado")),
                Texto(lector, lector.GetOrdinal("Paso")),
                Texto(lector, lector.GetOrdinal("Motivo")),
                lector.GetDouble(lector.GetOrdinal("Segundos")),
                Texto(lector, lector.GetOrdinal("Alertas")),
                lector.GetString(lector.GetOrdinal("HuellaCamino")),
                lector.GetString(lector.GetOrdinal("HuellaCaso")),
                Texto(lector, lector.GetOrdinal("DefectoConocido")),
                DateTime.Parse(lector.GetString(lector.GetOrdinal("FechaUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind),
                Texto(lector, lector.GetOrdinal("Hasta")),
                Texto(lector, lector.GetOrdinal("HuellaTramo"))));
        }
        return resultados;
    }

    private static string? Texto(SqliteDataReader lector, int columna) => lector.IsDBNull(columna) ? null : lector.GetString(columna);
}
