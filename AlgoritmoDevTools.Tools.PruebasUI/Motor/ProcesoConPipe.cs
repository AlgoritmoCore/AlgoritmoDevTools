using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AlgoritmoDevTools.Tools.PruebasUI.Motor;

/// <summary>
/// Arranca el browser de pruebas. Con <c>--remote-debugging-pipe</c>, Chromium toma los descriptores 3 y 4 del runtime de
/// C, que en Windows se heredan por <c>STARTUPINFO.lpReserved2</c>: un entero con la cantidad, un byte de banderas por
/// descriptor y un HANDLE por descriptor (la técnica de libuv, y por eso de Playwright; <see cref="Process.Start(ProcessStartInfo)"/>
/// no la ofrece). Además:
/// <list type="bullet">
/// <item>El browser hereda <b>sólo</b> los extremos del pipe (<c>PROC_THREAD_ATTRIBUTE_HANDLE_LIST</c>). Si heredara todo,
/// se llevaría la salida de DevTools o de quien lo arrancó y un browser huérfano dejaría colgado a quien la lee (pasó con
/// la suite de pruebas).</item>
/// <item>Arranca suspendido, entra en un job con <c>KILL_ON_JOB_CLOSE</c> y recién ahí corre: si DevTools muere, Windows
/// cierra su browser de pruebas y todos sus hijos.</item>
/// </list>
/// </summary>
/// <remarks>Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.</remarks>
internal static class ProcesoConPipe
{
    private const byte Abierto = 0x01;
    private const byte EsPipe = 0x08;
    private const int Descriptores = 5;

    /// <summary>Arranca con CDP por pipe: devuelve el proceso y el transporte.</summary>
    public static (Process Proceso, ITransporteCdp Transporte) Arrancar(string ejecutable, IEnumerable<string> argumentos)
    {
        var seguridad = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = true };

        // Pipe A: DevTools escribe, el browser lee (descriptor 3). Pipe B: el browser escribe (descriptor 4), DevTools lee.
        Verificar(CreatePipe(out var hijoLee, out var nosotrosEscribimos, ref seguridad, 0));
        Verificar(CreatePipe(out var nosotrosLeemos, out var hijoEscribe, ref seguridad, 0));
        // Los extremos propios no se heredan: si el browser los tuviera, el pipe nunca se cerraría al morir DevTools.
        Verificar(SetHandleInformation(nosotrosEscribimos, HANDLE_FLAG_INHERIT, 0));
        Verificar(SetHandleInformation(nosotrosLeemos, HANDLE_FLAG_INHERIT, 0));

        var tamanio = sizeof(int) + Descriptores + Descriptores * IntPtr.Size;
        var reservado = Marshal.AllocHGlobal(tamanio);
        try
        {
            var bloque = new byte[tamanio];
            BitConverter.GetBytes(Descriptores).CopyTo(bloque, 0);
            bloque[sizeof(int) + 3] = Abierto | EsPipe;
            bloque[sizeof(int) + 4] = Abierto | EsPipe;
            var manejadores = new[] { new IntPtr(-1), new IntPtr(-1), new IntPtr(-1), hijoLee.DangerousGetHandle(), hijoEscribe.DangerousGetHandle() };
            for (var i = 0; i < Descriptores; i++)
            {
                var bytes = IntPtr.Size == 8 ? BitConverter.GetBytes(manejadores[i].ToInt64()) : BitConverter.GetBytes(manejadores[i].ToInt32());
                bytes.CopyTo(bloque, sizeof(int) + Descriptores + i * IntPtr.Size);
            }
            Marshal.Copy(bloque, 0, reservado, tamanio);

            var proceso = Crear(ejecutable, argumentos, reservado, (short)tamanio, [hijoLee.DangerousGetHandle(), hijoEscribe.DangerousGetHandle()]);

            // Ya los tiene el browser: si quedaran abiertos acá, la lectura no vería el fin del pipe cuando el browser muere.
            hijoLee.Dispose();
            hijoEscribe.Dispose();

            var transporte = new TransportePipe(
                new FileStream(nosotrosEscribimos, FileAccess.Write, 1),
                new FileStream(nosotrosLeemos, FileAccess.Read, 1));
            return (proceso, transporte);
        }
        catch
        {
            hijoLee.Dispose();
            hijoEscribe.Dispose();
            nosotrosEscribimos.Dispose();
            nosotrosLeemos.Dispose();
            throw;
        }
        finally
        {
            Marshal.FreeHGlobal(reservado);
        }
    }

    /// <summary>Arranca sin heredar nada (CDP por puerto), en el mismo job.</summary>
    public static Process ArrancarSinPipe(string ejecutable, IEnumerable<string> argumentos) =>
        Crear(ejecutable, argumentos, IntPtr.Zero, 0, []);

    /// <summary>
    /// CreateProcess suspendido, con la lista exacta de handles a heredar, al job del browser de pruebas, y después a correr.
    /// </summary>
    private static Process Crear(string ejecutable, IEnumerable<string> argumentos, IntPtr reservado, short tamanioReservado, IntPtr[] heredables)
    {
        var linea = new StringBuilder(Citar(ejecutable));
        foreach (var argumento in argumentos)
        {
            linea.Append(' ').Append(Citar(argumento));
        }

        var atributos = IntPtr.Zero;
        var lista = IntPtr.Zero;
        try
        {
            var inicio = new STARTUPINFOEX();
            inicio.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            inicio.StartupInfo.cbReserved2 = tamanioReservado;
            inicio.StartupInfo.lpReserved2 = reservado;

            if (heredables.Length > 0)
            {
                var tamanio = IntPtr.Zero;
                InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref tamanio);
                atributos = Marshal.AllocHGlobal(tamanio);
                Verificar(InitializeProcThreadAttributeList(atributos, 1, 0, ref tamanio));
                lista = Marshal.AllocHGlobal(IntPtr.Size * heredables.Length);
                Marshal.Copy(heredables, 0, lista, heredables.Length);
                Verificar(UpdateProcThreadAttribute(atributos, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, lista, IntPtr.Size * heredables.Length, IntPtr.Zero, IntPtr.Zero));
                inicio.lpAttributeList = atributos;
            }

            Verificar(CreateProcess(null, linea, IntPtr.Zero, IntPtr.Zero, heredables.Length > 0,
                CREATE_NO_WINDOW | CREATE_SUSPENDED | EXTENDED_STARTUPINFO_PRESENT, IntPtr.Zero, null, ref inicio, out var info));
            try
            {
                TrabajoDelNavegador.Asignar(info.hProcess);
                // Con el handle tomado antes de que corra, ExitCode se puede leer aunque el browser termine enseguida.
                var proceso = Process.GetProcessById(info.dwProcessId);
                _ = proceso.SafeHandle;
                if (ResumeThread(info.hThread) == unchecked((uint)-1))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                return proceso;
            }
            finally
            {
                CloseHandle(info.hThread);
                CloseHandle(info.hProcess);
            }
        }
        finally
        {
            if (atributos != IntPtr.Zero)
            {
                DeleteProcThreadAttributeList(atributos);
                Marshal.FreeHGlobal(atributos);
            }
            if (lista != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(lista);
            }
        }
    }

    /// <summary>Un argumento de la línea de comandos con las reglas de comillas de CommandLineToArgvW.</summary>
    internal static string Citar(string argumento)
    {
        if (argumento.Length > 0 && argumento.IndexOfAny([' ', '\t', '"']) < 0)
        {
            return argumento;
        }

        var resultado = new StringBuilder("\"");
        var barras = 0;
        foreach (var c in argumento)
        {
            if (c == '\\')
            {
                barras++;
                continue;
            }
            resultado.Append('\\', c == '"' ? barras * 2 + 1 : barras);
            barras = 0;
            resultado.Append(c);
        }
        resultado.Append('\\', barras * 2).Append('"');
        return resultado.ToString();
    }

    private static void Verificar(bool resultado)
    {
        if (!resultado)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    private const uint HANDLE_FLAG_INHERIT = 0x00000001;
    private const uint CREATE_NO_WINDOW = 0x08000000;
    private const uint CREATE_SUSPENDED = 0x00000004;
    private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
    private static readonly IntPtr PROC_THREAD_ATTRIBUTE_HANDLE_LIST = new(0x00020002);

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public bool bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out SafeFileHandle hReadPipe, out SafeFileHandle hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, int nSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(SafeFileHandle hObject, uint dwMask, uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList, int dwAttributeCount, int dwFlags, ref IntPtr lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr lpAttributeList, uint dwFlags, IntPtr attribute, IntPtr lpValue, IntPtr cbSize, IntPtr lpPreviousValue, IntPtr lpReturnSize);

    private static bool UpdateProcThreadAttribute(IntPtr lista, uint flags, IntPtr atributo, IntPtr valor, int tamanio, IntPtr previo, IntPtr devuelto) =>
        UpdateProcThreadAttribute(lista, flags, atributo, valor, new IntPtr(tamanio), previo, devuelto);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(
        string? lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOEX lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr hThread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}

/// <summary>
/// El job de Windows de los browsers de pruebas de este proceso, con <c>KILL_ON_JOB_CLOSE</c>: el handle del job vive lo
/// que vive DevTools, y al cerrarse (aunque DevTools se corte de golpe) Windows termina todos los procesos del job.
/// El front de la app no entra: tiene que seguir vivo al cerrar DevTools.
/// </summary>
internal static class TrabajoDelNavegador
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;

    private static readonly Lazy<SafeFileHandle> Trabajo = new(Crear);

    public static void Asignar(IntPtr proceso)
    {
        if (!AssignProcessToJobObject(Trabajo.Value, proceso))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    private static SafeFileHandle Crear()
    {
        var trabajo = CreateJobObject(IntPtr.Zero, null);
        if (trabajo.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        var limites = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        limites.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        var tamanio = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var memoria = Marshal.AllocHGlobal(tamanio);
        try
        {
            Marshal.StructureToPtr(limites, memoria, false);
            if (!SetInformationJobObject(trabajo, JobObjectExtendedLimitInformation, memoria, (uint)tamanio))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        finally
        {
            Marshal.FreeHGlobal(memoria);
        }
        return trabajo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle hJob, int jobObjectInfoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle hJob, IntPtr hProcess);
}
