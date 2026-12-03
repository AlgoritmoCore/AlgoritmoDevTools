using System.Diagnostics;
using System.Text;

namespace AlgoritmoDevTools.Tools.PruebasUI.Corrida;

/// <summary>Dónde está la base local: <c>baseLocal</c> de <c>pruebas.json</c>.</summary>
public sealed record ConexionBaseLocal(string Servidor = "localhost,1433", string Base = "Algoritmo", string Autenticacion = "windows");

/// <summary>
/// La base local por <c>sqlcmd</c>, como <c>_pruebas-ui</c> (Infra\BaseLocal.cs): preparar un dato a mitad de un caso y
/// controlar lo que grabó. Siempre con la seguridad por fila en bypass: sin eso las tablas de negocio parecen vacías.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
public sealed class BaseLocal(ConexionBaseLocal conexion)
{
    private const string SinFiltroDeSeguridad = "SET NOCOUNT ON; EXEC sp_set_session_context @key=N'GrupoEconomicoId', @value=-1; EXEC sp_set_session_context @key=N'EmpresaId', @value=-1; ";

    public ConexionBaseLocal Conexion => conexion;

    /// <summary>Corre un .sql y devuelve su salida. Si falla, el paso falla con su texto.</summary>
    public async Task<string> CorrerArchivoAsync(string archivoSql, CancellationToken cancelacion = default)
    {
        // Dos -i en la misma conexión: el contexto de seguridad queda puesto para el archivo, que puede traer GO.
        var previo = Path.Combine(Path.GetTempPath(), $"pruebasui-rls-{Guid.NewGuid():N}.sql");
        await File.WriteAllTextAsync(previo, SinFiltroDeSeguridad, cancelacion);
        try
        {
            var (codigo, texto) = await SqlcmdAsync(["-y", "0", "-i", previo, "-i", archivoSql], cancelacion);
            if (codigo != 0)
            {
                throw new InvalidOperationException($"Falló {Path.GetFileName(archivoSql)}: {texto.Trim()}");
            }
            return texto;
        }
        finally
        {
            File.Delete(previo);
        }
    }

    /// <summary>Una consulta sin el filtro de seguridad por fila; devuelve las filas sin encabezados.</summary>
    public async Task<string> ConsultarAsync(string consulta, CancellationToken cancelacion = default)
    {
        var (codigo, texto) = await SqlcmdAsync(["-y", "0", "-Q", SinFiltroDeSeguridad + consulta], cancelacion);
        if (codigo != 0)
        {
            throw new InvalidOperationException($"Falló la consulta: {texto.Trim()}");
        }
        return string.Join(Environment.NewLine, texto.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l.Trim('-').Length > 0));
    }

    /// <summary>Si sqlcmd está y la base contesta: lo usa el diagnóstico.</summary>
    public async Task<(bool Ok, string Detalle)> ProbarAsync(CancellationToken cancelacion = default)
    {
        try
        {
            var nombre = await ConsultarAsync("SELECT DB_NAME()", cancelacion);
            return (true, $"{conexion.Servidor} · {nombre.Trim()}");
        }
        catch (Exception ex)
        {
            return (false, ex is System.ComponentModel.Win32Exception ? "sqlcmd no está instalado" : ex.Message);
        }
    }

    private async Task<(int Codigo, string Texto)> SqlcmdAsync(IEnumerable<string> argumentos, CancellationToken cancelacion)
    {
        var inicio = new ProcessStartInfo("sqlcmd")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        var autenticacion = conexion.Autenticacion.Equals("windows", StringComparison.OrdinalIgnoreCase) ? new[] { "-E" } : [];
        // -I por los índices filtrados, -f 65001 por los acentos, -l 60 porque con Tye y la UI compilando el login de
        // sqlcmd pasó los 8 s por defecto (USER#200902).
        // -o a un archivo: por un pipe, sqlcmd 15 ignora -f 65001 en la salida y escribe en la página OEM de la consola
        // («Básicos» llegaba como «B�sicos» y el sqlContiene fallaba). En el archivo sí escribe UTF-8.
        var archivoSalida = Path.Combine(Path.GetTempPath(), $"pruebas-ui-sqlcmd-{Guid.NewGuid():N}.txt");
        foreach (var argumento in autenticacion.Concat(["-S", conexion.Servidor, "-d", conexion.Base, "-I", "-b", "-f", "65001", "-l", "60", "-o", archivoSalida]).Concat(argumentos))
        {
            inicio.ArgumentList.Add(argumento);
        }

        try
        {
            using var proceso = Process.Start(inicio)!;
            var salida = proceso.StandardOutput.ReadToEndAsync(cancelacion);
            var errores = proceso.StandardError.ReadToEndAsync(cancelacion);
            await proceso.WaitForExitAsync(cancelacion);
            // Lo que no fue al archivo (un error antes de abrirlo, como el login) sigue llegando por los pipes.
            var enArchivo = File.Exists(archivoSalida) ? await File.ReadAllTextAsync(archivoSalida, Encoding.UTF8, cancelacion) : "";
            return (proceso.ExitCode, enArchivo + await salida + await errores);
        }
        finally
        {
            try { File.Delete(archivoSalida); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
