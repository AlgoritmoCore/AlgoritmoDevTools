using System.Diagnostics;
using System.Text;
using System.Text.Json;

using AlgoritmoDevTools.Core.Infrastructure;

namespace AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

/// <summary>
/// Ejecuta <c>dev.ps1</c> de AlgoritmoCore y los módulos de perfiles. Todo lo que escribe perfiles, SQL o Tye
/// pasa por acá: DevTools no reimplementa locks, ACL ni aprovisionamiento.
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.Perfiles/README.referencia-tecnica-funcional-perfiles-de-desarrollo.md.</remarks>
public sealed class LanzadorDevPs1
{
    private const string RequisitoPowerShell7 =
        "Planes de actualización y Preparar versión requieren PowerShell 7. Instalalo desde cualquiera de las dos pantallas, o configurá SOFTCEREALCORE_PWSH con la ruta a pwsh.exe.";

    private const string PowerShellAnteriorA7 = "if ($PSVersionTable.PSVersion.Major -lt 7)";
    private const string RechazarPowerShellAnterior =
        PowerShellAnteriorA7 + " { [Console]::Error.WriteLine('" + RequisitoPowerShell7 + "'); exit 1 }";
    private const string RechazarPowerShellAnteriorConLog =
        PowerShellAnteriorA7 + " { throw '" + RequisitoPowerShell7 + "' }";

    // Windows PowerShell 5.1 escribe la salida redirigida en la página de códigos OEM: el envoltorio la pasa a UTF-8
    // y apaga Write-Progress, que sin consola sólo ensucia la salida.
    private const string Envoltorio = """
        # Generado por AlgoritmoDevTools. Ejecuta un script de AlgoritmoCore con salida UTF-8.
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
        $destino = $args[0]
        $resto = @($args | Select-Object -Skip 1)
        $global:LASTEXITCODE = 0
        & $destino @resto
        exit $LASTEXITCODE
        """;

    // Igual que el envoltorio, pero la salida va a un archivo y al terminar deja el código en <log>.exit:
    // así la acción sobrevive al cierre de DevTools y se puede retomar leyendo el log.
    private const string EnvoltorioConLog = """
        # Generado por AlgoritmoDevTools. Ejecuta un script de AlgoritmoCore desacoplado, con la salida en un log.
        $ProgressPreference = 'SilentlyContinue'
        $log = $args[0]
        $destino = $args[1]
        $resto = @($args | Select-Object -Skip 2)
        $utf8 = New-Object System.Text.UTF8Encoding $false
        function Escribir([string]$texto) { [IO.File]::AppendAllText($log, $texto + [Environment]::NewLine, $utf8) }
        $codigo = 1
        try {
            $global:LASTEXITCODE = 0
            & $destino @resto *>&1 | ForEach-Object { Escribir (($_ | Out-String -Width 400).TrimEnd()) }
            $codigo = if ($global:LASTEXITCODE) { $global:LASTEXITCODE } else { 0 }
        } catch {
            Escribir ('ERROR: ' + $_.Exception.Message)
            $codigo = 1
        } finally {
            [IO.File]::WriteAllText($log + '.exit', [string]$codigo, $utf8)
        }
        exit $codigo
        """;

    // La CLI de entrega escribe las etapas directamente en Console.Error, fuera de los streams de PowerShell.
    private const string EnvoltorioConProgreso = """
        $archivoDeProgreso = [IO.StreamWriter]::new($args[0] + '.stderr', $false, [Text.UTF8Encoding]::new($false))
        $archivoDeProgreso.AutoFlush = $true
        [Console]::SetError($archivoDeProgreso)
        """ + "\n" + EnvoltorioConLog;

    // "Sólo faltantes": dev.ps1 acepta un solo -Domain, así que se corre db 31 -Domain una vez por dominio, en el orden
    // recibido, y se frena en el primero que falla. Va dentro del envoltorio con log, como cualquier acción desacoplada.
    private const string MigrarDominios = """
        # Generado por AlgoritmoDevTools. Corre dev.ps1 db 31 -Domain para cada dominio y frena en el primero que falla.
        param(
            [Parameter(Mandatory)][string]$DevScript,
            [Parameter(ValueFromRemainingArguments)][string[]]$Dominios
        )
        $ErrorActionPreference = 'Stop'
        $numero = 0
        foreach ($dominio in $Dominios) {
            $numero++
            Write-Host "> Faltantes: db 31 -Domain $dominio ($numero de $($Dominios.Count))"
            $global:LASTEXITCODE = 0
            & $DevScript db 31 -Domain $dominio
            if ($LASTEXITCODE) {
                Write-Host "ERROR: db 31 -Domain $dominio termino con codigo $LASTEXITCODE; no se corrieron los dominios siguientes."
                exit $LASTEXITCODE
            }
        }
        exit 0
        """;

    // Alta guiada sin Read-Host: mismos pasos que 'dev.ps1 use' para un perfil nuevo. Los datos llegan por stdin en base64.
    private const string AltaDePerfil = """
        # Generado por AlgoritmoDevTools. Alta guiada de un perfil de desarrollo.
        param([Parameter(Mandatory)][string]$DevConfig)
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
        Import-Module (Join-Path $DevConfig 'DevelopmentProfile.psm1') -Force -ErrorAction Stop
        $datos = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::In.ReadToEnd().Trim())) | ConvertFrom-Json
        $builder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
        $builder['Data Source'] = [string]$datos.Servidor
        $builder['Initial Catalog'] = [string]$datos.Catalogo
        $builder['Encrypt'] = $true
        if ($datos.Integrada) {
            $builder['Integrated Security'] = $true
        } else {
            $builder['Integrated Security'] = $false
            $builder['User ID'] = [string]$datos.Usuario
            $builder['Password'] = [string]$datos.Contrasena
        }
        $builder['TrustServerCertificate'] = [bool]$datos.ConfiarEnCertificado
        $administration = ConvertTo-AdministrationConnection $builder.ConnectionString
        $target = Get-DevelopmentProfile ([string]$datos.Nombre)
        if ($target.Administration) { throw "El perfil '$($target.Name)' ya existe. Use 'Usar' para seleccionarlo." }
        $target = Initialize-DevelopmentProfile $target $administration
        if ($datos.Seleccionar -ne $false) {
            Select-DevelopmentProfile $target
            Write-Host 'Perfil creado y seleccionado. Base restaurada: ejecute Adoptar. Base nueva: Crear base.'
        } else {
            Write-Host 'Perfil creado sin seleccionarlo: el perfil en uso no cambio.'
        }
        """;

    // Restaurar un backup con su perfil, desacoplado de DevTools como el 30 y el 31 (corre dentro de EnvoltorioConLog):
    // restaura, SIMPLE y logs achicados, ajustes de desarrollo, crea el perfil sin seleccionarlo, db adopt y vuelve al
    // perfil anterior (db adopt deja en uso el que prepara). Los datos, con la contraseña, llegan por stdin en base64.
    // Las marcas "> Etapa:" y "N percent processed." las lee LectorDeProgreso.InterpretarRestauracion.
    private const string RestaurarBackup = """
        # Generado por AlgoritmoDevTools. Restaura un backup como base de desarrollo y le crea su perfil.
        param([Parameter(Mandatory)][string]$DevConfig, [Parameter(Mandatory)][string]$DevScript)
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        $d = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::In.ReadToEnd().Trim())) | ConvertFrom-Json

        function Abrir([string]$catalogo) {
            $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
            $b['Data Source'] = [string]$d.Servidor
            $b['Initial Catalog'] = $catalogo
            $b['TrustServerCertificate'] = $true
            $b['Connect Timeout'] = 15
            $b['Pooling'] = $false
            if ($d.Integrada) { $b['Integrated Security'] = $true } else { $b['User ID'] = [string]$d.Usuario; $b['Password'] = [string]$d.Contrasena }
            $c = New-Object System.Data.SqlClient.SqlConnection $b.ConnectionString
            $c.add_InfoMessage({ param($s, $e) foreach ($m in $e.Errors) { Write-Host $m.Message } })
            $c.Open()
            return $c
        }
        function Ejecutar($c, [string]$sql, [hashtable]$parametros = @{}) {
            $cmd = $c.CreateCommand()
            $cmd.CommandText = $sql
            $cmd.CommandTimeout = 0
            foreach ($k in $parametros.Keys) { [void]$cmd.Parameters.AddWithValue($k, $parametros[$k]) }
            return $cmd.ExecuteScalar()
        }
        function Etapa([string]$texto) { Write-Host "> Etapa: $texto" }

        $base = [string]$d.Base
        $master = Abrir 'master'
        try {
            if ($d.CerrarConexiones) {
                Etapa 'cerrando las conexiones'
                Ejecutar $master "DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@base) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE'; EXEC (@sql);" @{ '@base' = $base } | Out-Null
            }
            Etapa 'restaurando'
            $moves = @(); $parametros = @{ '@base' = $base; '@disco' = [string]$d.Backup }
            $i = 0
            foreach ($a in $d.Archivos) {
                $moves += "MOVE @logico$i TO @fisico$i"
                $parametros["@logico$i"] = [string]$a.Logico
                $parametros["@fisico$i"] = [string]$a.Fisico
                Write-Host "  $($a.Logico) -> $($a.Fisico)"
                $i++
            }
            # REPLACE siempre: DevTools ya comprobó que los archivos de destino no los usa otra base (pisa restos o la base a reemplazar).
            $restore = "RESTORE DATABASE @base FROM DISK = @disco WITH " + ($moves -join ', ') + ', STATS = 5, REPLACE'
            try {
                Ejecutar $master $restore $parametros | Out-Null
            } catch {
                if ($d.CerrarConexiones) { try { Ejecutar $master "DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@base) + N' SET MULTI_USER'; EXEC (@sql);" @{ '@base' = $base } | Out-Null } catch { } }
                throw
            }
            Ejecutar $master "DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@base) + N' SET MULTI_USER'; EXEC (@sql);" @{ '@base' = $base } | Out-Null

            Etapa 'achicando los logs'
            Ejecutar $master "DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + QUOTENAME(@base) + N' SET RECOVERY SIMPLE'; EXEC (@sql);" @{ '@base' = $base } | Out-Null
        } finally { $master.Dispose() }

        $db = Abrir $base
        try {
            Ejecutar $db 'CHECKPOINT' | Out-Null
            $primero = $true
            foreach ($a in @($d.Archivos | Where-Object { $_.EsLog })) {
                $mb = if ($primero) { [int]$d.MbDelPrimerLog } else { [int]$d.MbDeLosDemasLogs }
                $primero = $false
                Ejecutar $db "DECLARE @sql nvarchar(max) = N'DBCC SHRINKFILE (N''' + REPLACE(@logico, N'''', N'''''') + N''', ' + CAST(@mb AS nvarchar(10)) + N')'; EXEC (@sql);" @{ '@logico' = [string]$a.Logico; '@mb' = $mb } | Out-Null
                Write-Host "  $($a.Logico) achicado a $mb MB."
            }

            # Lo que se hacía a mano después de restaurar un backup de otro ambiente. Con RLS puede afectar 0 filas sin error.
            Etapa 'ajustando para desarrollo'
            $filas = Ejecutar $db "IF OBJECT_ID(N'Orquestador.ETLProcess', N'U') IS NULL SELECT -1 ELSE BEGIN UPDATE Orquestador.ETLProcess SET DataRepositoryType = 0; SELECT @@ROWCOUNT; END"
            if ([int]$filas -lt 0) { Write-Host '  Orquestador.ETLProcess no existe: se saltea.' } else { Write-Host "  Orquestador.ETLProcess: DataRepositoryType = 0 en $filas filas." }
            $cmd = $db.CreateCommand()
            $cmd.CommandText = "SELECT t.name FROM sys.tables t WHERE t.schema_id = SCHEMA_ID(N'Seguridad') AND t.name LIKE N'OpenId%' ORDER BY CASE WHEN t.name LIKE N'%Token%' THEN 0 WHEN t.name LIKE N'%Authorization%' THEN 1 ELSE 2 END, t.name"
            $lector = $cmd.ExecuteReader(); $tablas = @(); while ($lector.Read()) { $tablas += $lector.GetString(0) }; $lector.Dispose()
            if (!$tablas.Count) { Write-Host '  No hay tablas Seguridad.OpenId*: se saltea.' }
            foreach ($t in $tablas) {
                $borradas = Ejecutar $db "DECLARE @sql nvarchar(max) = N'DELETE FROM Seguridad.' + QUOTENAME(@tabla) + N'; SELECT @@ROWCOUNT;'; EXEC (@sql);" @{ '@tabla' = $t }
                Write-Host "  Seguridad.$($t): $borradas filas borradas."
            }
        } finally { $db.Dispose() }
        Write-Host "$base restaurada."

        # El perfil se crea sin ponerlo en uso: restaurar no cambia el perfil con el que se trabaja.
        Etapa 'creando el perfil'
        Import-Module (Join-Path $DevConfig 'DevelopmentProfile.psm1') -Force -ErrorAction Stop
        if ($d.Alta) {
            $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
            $b['Data Source'] = [string]$d.Alta.Servidor
            $b['Initial Catalog'] = [string]$d.Alta.Catalogo
            $b['Encrypt'] = $true
            if ($d.Alta.Integrada) { $b['Integrated Security'] = $true } else { $b['Integrated Security'] = $false; $b['User ID'] = [string]$d.Alta.Usuario; $b['Password'] = [string]$d.Alta.Contrasena }
            $b['TrustServerCertificate'] = [bool]$d.Alta.ConfiarEnCertificado
            $target = Get-DevelopmentProfile ([string]$d.Alta.Nombre)
            if ($target.Administration) { throw "El perfil '$($target.Name)' ya existe." }
            $target = Initialize-DevelopmentProfile $target (ConvertTo-AdministrationConnection $b.ConnectionString)
            Write-Host "Perfil $($d.Alta.Nombre) creado sin seleccionarlo."
        } else {
            Write-Host "Se usa el perfil existente $($d.PerfilExistente)."
        }

        # db adopt encuentra el perfil por servidor y catálogo, y al terminar lo deja en uso.
        Etapa 'preparando la base'
        $global:LASTEXITCODE = 0
        & $DevScript db adopt -Server ([string]$d.ServidorDelPerfil) -Database $base
        if ($LASTEXITCODE) { throw "db adopt terminó con código $LASTEXITCODE." }

        if ($d.PerfilAnterior) {
            Etapa 'volviendo al perfil anterior'
            & $DevScript use ([string]$d.PerfilAnterior)
            if ($LASTEXITCODE) { throw "No se pudo volver a poner en uso el perfil $($d.PerfilAnterior)." }
        }
        Etapa 'terminado'
        """;

    private static string CarpetaDeScripts => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlgoritmoDevTools", "Perfiles");

    /// <summary>
    /// PowerShell a usar: <c>SOFTCEREALCORE_PWSH</c> (como dev.sh) o PowerShell 7, esté en el PATH o no. Windows
    /// PowerShell 5.1 queda sólo para cuando no hay PowerShell 7 y la acción no lo requiere.
    /// </summary>
    /// <remarks>Referencia: docs/handoff-devtools-consolidacion-sql.md, «PowerShell 7» y «Módulo SqlServer».</remarks>
    public static string Ejecutable(bool requierePowerShell7 = false)
    {
        var elegido = Environment.GetEnvironmentVariable("SOFTCEREALCORE_PWSH");
        if (!string.IsNullOrWhiteSpace(elegido) && File.Exists(elegido))
        {
            return elegido;
        }
        var pwsh = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(carpeta => carpeta.Trim().Trim('"'))
            // Un DevTools ya abierto no ve los cambios del PATH: se miran también las carpetas donde queda instalado.
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7"))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps"))
            .Select(carpeta => Path.Combine(carpeta, "pwsh.exe"))
            .FirstOrDefault(File.Exists);
        if (pwsh is not null) return pwsh;
        return requierePowerShell7 ? throw new InvalidOperationException(RequisitoPowerShell7) : "powershell.exe";
    }

    /// <summary>Corre <c>dev.ps1</c> con la salida en vivo. No tira por el código de salida.</summary>
    public Task<ProcessRunner.ProcessResult> EjecutarAsync(
        IEnumerable<string> argumentos,
        Action<string, bool>? alRecibirLinea,
        CancellationToken cancellationToken = default,
        bool requierePowerShell7 = false) =>
        ProcessRunner.RunStreamingAsync(
            Ejecutable(requierePowerShell7),
            [.. ArgumentosBase(requierePowerShell7
                ? Script("ejecutar-dev-pwsh7.ps1", Envoltorio.Replace("& $destino @resto", RechazarPowerShellAnterior + "\n& $destino @resto"))
                : Script("ejecutar-dev.ps1", Envoltorio)), RutasDeTrabajo.DevScript, .. argumentos],
            RutasDeTrabajo.AlgoritmoCore,
            alRecibirLinea,
            cancellationToken: cancellationToken);

    /// <summary>Crea y selecciona un perfil. La cadena viaja por stdin: nunca por argumentos, portapapeles ni log.</summary>
    public Task<ProcessRunner.ProcessResult> CrearPerfilAsync(
        AltaDePerfil alta,
        Action<string, bool>? alRecibirLinea,
        CancellationToken cancellationToken = default)
    {
        var datos = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(alta)));
        return ProcessRunner.RunStreamingAsync(
            Ejecutable(),
            [.. ArgumentosBase(Script("alta-perfil.ps1", AltaDePerfil)), "-DevConfig", RutasDeTrabajo.DevConfig],
            RutasDeTrabajo.AlgoritmoCore,
            alRecibirLinea,
            datos,
            cancellationToken);
    }

    /// <summary>
    /// Abre <c>dev.ps1</c> en una consola propia y visible, para comandos que la ocupan hasta Ctrl+C
    /// (<c>run</c>, <c>tye add</c>). La consola queda abierta al terminar para poder leer el error.
    /// </summary>
    public static Process AbrirEnConsola(IEnumerable<string> argumentos)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Ejecutable(),
            UseShellExecute = true,
            WorkingDirectory = RutasDeTrabajo.AlgoritmoCore
        };
        foreach (var argumento in (string[])["-NoProfile", "-NoExit", "-ExecutionPolicy", "Bypass", "-File", RutasDeTrabajo.DevScript, .. argumentos])
        {
            psi.ArgumentList.Add(argumento);
        }
        return Process.Start(psi) ?? throw new InvalidOperationException("No se pudo abrir la consola de dev.ps1.");
    }

    /// <summary>
    /// Lanza dev.ps1 sin consola y sin atarlo a DevTools: no comparte la salida estándar, así que cerrar la aplicación
    /// no lo corta. Devuelve el PID; la salida queda en <paramref name="log"/>.
    /// </summary>
    public static int IniciarDesacoplado(IEnumerable<string> argumentos, string log, bool capturarProgreso = false,
        bool requierePowerShell7 = false)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Ejecutable(requierePowerShell7),
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = RutasDeTrabajo.AlgoritmoCore
        };
        var nombre = capturarProgreso ? "ejecutar-dev-progreso" : "ejecutar-dev-log";
        var contenido = capturarProgreso ? EnvoltorioConProgreso : EnvoltorioConLog;
        if (requierePowerShell7)
        {
            nombre += "-pwsh7";
            contenido = contenido.Replace("& $destino @resto", RechazarPowerShellAnteriorConLog + "\n    & $destino @resto");
        }
        var envoltorio = Script(nombre + ".ps1", contenido);
        foreach (var argumento in (string[])[.. ArgumentosBase(envoltorio), log, RutasDeTrabajo.DevScript, .. argumentos])
        {
            psi.ArgumentList.Add(argumento);
        }
        using var proceso = Process.Start(psi) ?? throw new InvalidOperationException("No se pudo iniciar dev.ps1.");
        return proceso.Id;
    }

    /// <summary>
    /// Lanza la restauración desacoplada (<c>restaurar-backup.ps1</c> dentro del envoltorio con log). Los datos, con la
    /// contraseña, se escriben en la entrada estándar y se cierra: no quedan en argumentos, log ni disco.
    /// </summary>
    public static int IniciarRestauracionDesacoplada(string datosBase64, string log)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Ejecutable(),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            WorkingDirectory = RutasDeTrabajo.AlgoritmoCore
        };
        foreach (var argumento in (string[])[.. ArgumentosBase(Script("ejecutar-dev-log.ps1", EnvoltorioConLog)), log,
                     Script("restaurar-backup.ps1", RestaurarBackup), RutasDeTrabajo.DevConfig, RutasDeTrabajo.DevScript])
        {
            psi.ArgumentList.Add(argumento);
        }
        using var proceso = Process.Start(psi) ?? throw new InvalidOperationException("No se pudo iniciar la restauración.");
        proceso.StandardInput.Write(datosBase64);
        proceso.StandardInput.Close();
        return proceso.Id;
    }

    /// <summary>
    /// Lanza desacoplado <c>dev.ps1 db 31 -Domain</c> para cada dominio, uno detrás del otro (<c>migrar-dominios.ps1</c>
    /// dentro del envoltorio con log). Frena en el primero que falla. Devuelve el PID.
    /// </summary>
    public static int IniciarDominiosDesacoplado(IReadOnlyList<string> codigos, string log)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Ejecutable(),
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = RutasDeTrabajo.AlgoritmoCore
        };
        foreach (var argumento in (string[])[.. ArgumentosBase(Script("ejecutar-dev-log.ps1", EnvoltorioConLog)), log,
                     Script("migrar-dominios.ps1", MigrarDominios), RutasDeTrabajo.DevScript, .. codigos])
        {
            psi.ArgumentList.Add(argumento);
        }
        using var proceso = Process.Start(psi) ?? throw new InvalidOperationException("No se pudo iniciar dev.ps1.");
        return proceso.Id;
    }

    private static string[] ArgumentosBase(string script) =>
        ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script];

    // Los scripts propios se escriben fuera del repositorio, con BOM para que Windows PowerShell los lea como UTF-8.
    private static string Script(string nombre, string contenido)
    {
        Directory.CreateDirectory(CarpetaDeScripts);
        var ruta = Path.Combine(CarpetaDeScripts, nombre);
        if (!File.Exists(ruta) || File.ReadAllText(ruta) != contenido)
        {
            File.WriteAllText(ruta, contenido, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        return ruta;
    }
}
