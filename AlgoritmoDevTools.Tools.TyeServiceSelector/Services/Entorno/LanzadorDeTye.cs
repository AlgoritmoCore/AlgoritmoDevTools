using System.Diagnostics;

using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Integrations.SoftCerealCore.Perfiles;

namespace AlgoritmoDevTools.Tools.TyeServiceSelector.Services.Entorno;

/// <summary>
/// Arranca tye desde la aplicación.
///
/// <para>
/// <b>Va en su propia ventana de consola, no adentro.</b> La aplicación no tiene forma de mostrar
/// la salida de un proceso en vivo, y construirla sólo para esto sería caro: tye ya escribe sus
/// logs en una consola y en Seq, que es donde uno los busca. Como además queda suelto y no colgado
/// de la aplicación, cerrar DevTools no se lleva puesto el entorno.
/// </para>
///
/// <para>
/// Por lo mismo no se usa <see cref="ProcessRunner"/>: ése espera a que el proceso termine, y tye
/// no termina — se queda corriendo hasta que lo frenan.
/// </para>
///
/// Referencia funcional y técnica:
/// AlgoritmoDevTools.Tools.TyeServiceSelector/README.referencia-tecnica-funcional-selector-de-servicios.md.
/// </summary>
public sealed class LanzadorDeTye
{
    /// <summary>
    /// Dos instancias de tye con los mismos servicios se pelean por los puertos y se pisan los
    /// contenedores. Antes de arrancar hay que saber si ya hay una.
    /// </summary>
    public static bool HayTyeCorriendo() => Process.GetProcessesByName("tye").Length > 0;

    /// <summary>
    /// Cierra las ventanas de consola de tye que hayan quedado abiertas, y devuelve cuántas cerró.
    ///
    /// <para>
    /// <b>Por qué hace falta.</b> El frenado se pide por la API del panel (<c>DELETE /api/v1/control</c>),
    /// que baja los servicios pero no siempre termina el proceso de tye: la consola se queda abierta
    /// mostrando el último log, el usuario la ve viva y no sabe si el entorno bajó o no. Como la barra
    /// ya esperó a que no quede ningún servicio, llegado este punto no hay nada que esa consola esté
    /// haciendo.
    /// </para>
    ///
    /// <para>
    /// <b>Primero por las buenas.</b> <c>CloseMainWindow</c> le manda el cierre a la ventana y deja que
    /// tye haga su salida ordenada; sólo si en dos segundos no se fue se lo mata con todo su árbol.
    /// Al revés —matar de entrada— se pierde la limpieza propia de tye y quedan más huérfanos para el
    /// <see cref="LimpiadorDelEntorno"/>.
    /// </para>
    ///
    /// <para>
    /// <b>Se cierran todas.</b> Cuando se suma un servicio en caliente hay dos instancias de tye
    /// corriendo. El frenado baja los dos paneles, así que ninguna de las dos consolas tiene por qué
    /// seguir.
    /// </para>
    /// </summary>
    public static int CerrarLasConsolas()
    {
        var cerradas = 0;

        foreach (var proceso in ConsolasAbiertas())
        {
            using (proceso)
            {
                try
                {
                    if (proceso.HasExited) continue;

                    if (!proceso.CloseMainWindow() || !proceso.WaitForExit(2000))
                    {
                        proceso.Kill(entireProcessTree: true);
                        proceso.WaitForExit(2000);
                    }

                    cerradas++;
                }
                catch (Exception)
                {
                    // Terminó solo entre que lo enumeramos y lo quisimos cerrar, o es de otra sesión
                    // de Windows y no tenemos permiso: en los dos casos no hay nada que hacer.
                }
            }
        }

        ConfiguracionDevTools.Compartida.PidDeTye = null;
        ConfiguracionDevTools.Compartida.Guardar();

        return cerradas;
    }

    /// <summary>
    /// Los procesos de tye a cerrar: el que lanzamos nosotros —anotado al levantar— y, por las
    /// dudas, cualquier otro que se llame así.
    ///
    /// <para>
    /// El PID anotado está porque el nombre del proceso no es una garantía: <c>tye</c> se instala
    /// como herramienta global de dotnet y basta con que esa resolución cambie —un shim, un
    /// <c>dotnet tye</c>— para que <see cref="Process.GetProcessesByName(string)"/> no encuentre
    /// nada y la consola quede abierta sin que nadie se entere.
    /// </para>
    /// </summary>
    private static IEnumerable<Process> ConsolasAbiertas()
    {
        var vistos = new HashSet<int>();

        if (ConfiguracionDevTools.Compartida.PidDeTye is int anotado)
        {
            Process? elNuestro = null;
            try
            {
                elNuestro = Process.GetProcessById(anotado);
            }
            catch (ArgumentException)
            {
                // Ya no existe: terminó solo, o la máquina se reinició desde la última vez.
            }

            if (elNuestro is not null && vistos.Add(anotado)) yield return elNuestro;
        }

        foreach (var proceso in Process.GetProcessesByName("tye"))
        {
            if (vistos.Add(proceso.Id)) yield return proceso;
            else proceso.Dispose();
        }
    }

    /// <summary>
    /// Levanta el entorno con <c>dev.ps1 run</c> en su propia consola y devuelve el proceso, o null si no se pudo.
    /// dev.ps1 aplica el perfil activo, prepara los secretos por servicio y usa la selección guardada en el perfil:
    /// un <c>tye run</c> directo arrancaría las APIs sin conexión.
    /// </summary>
    /// <param name="sinCompilar">Con <c>--no-build</c> (dev.ps1 también acepta <c>-NoBuild</c>).</param>
    public Process? Levantar(bool sinCompilar) =>
        Anotar(AbrirDevPs1(["run", .. sinCompilar ? (string[])["--no-build"] : [], .. Watch()]));

    /// <summary>
    /// Suma servicios a la sesión que ya corre con <c>dev.ps1 tye add</c> (segunda instancia de Tye, sin compilar).
    /// Null si el checkout no tiene ese comando o no se pudo abrir la consola.
    /// </summary>
    public Process? Sumar(string servicio) =>
        AccionesDePerfil.SoportaTyeAdd() ? AbrirDevPs1(["tye", "add", servicio, .. Watch()]) : null;

    /// <summary>
    /// Si el entorno se levanta (o se levantó) con <c>--watch</c>. Lo apaga el usuario en el Selector (<see cref="ConfiguracionDevTools.LevantarSinWatch"/>),
    /// y no se pasa con un dev.ps1 que no lo conoce, porque lo rechazaría y no arrancaría nada.
    /// </summary>
    /// <remarks>
    /// Sin watch, la barra no puede reiniciar ni subir servicios, porque las dos cosas tocan un archivo del proyecto
    /// para que <c>dotnet watch</c> reinicie el proceso. Como la casilla no se puede cambiar con el entorno corriendo, el
    /// valor guardado es el del entorno vivo, salvo que tye se haya levantado fuera de DevTools.
    /// </remarks>
    public static bool ConWatch => ConfiguracionDevTools.Compartida.LevantarSinWatch != true && AccionesDePerfil.SoportaWatch();

    // --watch, la forma que usa el equipo con tye; dev.ps1 también acepta -Watch.
    private static string[] Watch() => ConWatch ? ["--watch"] : [];

    private static Process? AbrirDevPs1(string[] argumentos)
    {
        if (!RutasDeTrabajo.TieneModeloDePerfiles)
        {
            return null;
        }
        try
        {
            return LanzadorDevPs1.AbrirEnConsola(argumentos);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // El PID es auxiliar, para cerrarle la consola al frenar: si no se puede guardar, el cierre cae al barrido por nombre.
    private static Process? Anotar(Process? proceso)
    {
        try
        {
            if (proceso is not null)
            {
                ConfiguracionDevTools.Compartida.PidDeTye = proceso.Id;
                ConfiguracionDevTools.Compartida.Guardar();
            }
        }
        catch (Exception)
        {
            // Sin el PID anotado el cierre de la consola cae al barrido por nombre.
        }
        return proceso;
    }
}
