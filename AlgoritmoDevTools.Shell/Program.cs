using AlgoritmoDevTools.Tools.CommandsMaker.Services;
using AlgoritmoDevTools.Tools.Perfiles.Services;
using AlgoritmoDevTools.Core.Infrastructure;
using AlgoritmoDevTools.Tools.DiskCleaner.Services;
using AlgoritmoDevTools.UI.Servicios;

namespace AlgoritmoDevTools.Shell;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // El servidor MCP que lanza Claude Code va antes que nada: la limpieza del actualizador, el menú contextual y el
        // widget no tienen nada que hacer en ese proceso, y la salida estándar es del protocolo.
        if (args is [VerboMcp, ..])
        {
            Mcp.ServidorMcpPorStdio.Ejecutar();
            return;
        }

        ApplicationConfiguration.Initialize();

        // Arranque después de actualizar: la versión anterior largó ésta y se está cerrando. Hay que
        // dejarla terminar antes de seguir, porque hasta que no cierre sigue ejecutando el archivo
        // que el paso siguiente va a borrar. Los argumentos se descartan: el verbo era para esto.
        var trasActualizar = args.Length > 0 && args[0] == Actualizador.VerboReinicio;
        if (trasActualizar)
        {
            Actualizador.EsperarAlQueActualizo(args.Length > 1 ? args[1] : null);
            args = [];
        }

        // Al abrir la ventana con ejecutables viejos sin borrar, el widget, si está corriendo, es casi
        // seguro el que los retiene: corre del archivo que la actualización renombró. Se lo cierra para
        // poder borrarlos y se lo vuelve a levantar, ya con la versión nueva. Sólo al abrir la ventana:
        // con --widget sería el widget nuevo cerrando y relanzando a otro.
        var abreLaVentana = args.Length == 0 || args[0] == VerboHtml;
        var relanzarElWidget = abreLaVentana && Actualizador.HayAnteriores()
            && ArranqueDelWidget.CerrarParaActualizar(TimeSpan.FromSeconds(10));

        // El ejecutable que se corrió de nombre en la última actualización. Recién ahora se puede
        // borrar: mientras corría lo estaba usando este mismo proceso.
        Actualizador.LimpiarAnterior(insistir: relanzarElWidget);
        if (relanzarElWidget)
        {
            new ArranqueDelWidget(VerboWidget).Lanzar();
        }

        // El menú del explorador de una versión anterior ofrecía acciones sobre user-secrets: se reemplaza por el de perfiles.
        MenuContextualPerfiles.MigrarGrupoViejo();

        // El menu contextual del explorador invoca este mismo exe con argumentos. Se resuelve la
        // accion y se sale sin abrir la ventana: levantar el Shell entero para una accion suelta es
        // pesado y molesto.
        if (EjecutarAccionDirecta(args)) return;

        // La ventana es la HTML. La clasica de Windows Forms se retiro: un acceso directo viejo con
        // --clasico cae aca y abre esta. Una sola por usuario, salvo en desarrollo (ver VentanaUnica).
        VentanaUnica.Ejecutar(() => new MainFormBlazor(), trasActualizar);
    }

    /// <summary>
    /// Resuelve los argumentos del menu contextual. Devuelve true si se ejecuto una accion y el
    /// proceso tiene que terminar sin abrir la ventana.
    ///
    /// Los verbos de secretos van primero y son explicitos; los archivos quedan al final porque el
    /// Convertidor a Markdown no registra un verbo propio en la linea de comandos: le llega el
    /// archivo directo como "%1".
    /// </summary>
    /// <summary>Levanta el widget de bandeja en vez de la ventana principal.</summary>
    public const string VerboWidget = "--widget";

    /// <summary>
    /// Levanta la barra del entorno local. Proceso aparte por lo mismo que el widget: la barra
    /// tiene que seguir mientras siga el entorno, y la ventana se cierra mucho antes que eso.
    /// </summary>
    public const string VerboBarra = "--barra";

    /// <summary>
    /// El servidor MCP por stdio que registra Pruebas de pantalla en Claude Code: no abre ventana, le reenvía cada
    /// pedido al DevTools abierto por un named pipe. Referencia:
    /// AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md, § 9g «Servidor MCP y arreglo automático».
    /// </summary>
    public const string VerboMcp = AlgoritmoDevTools.Tools.PruebasUI.Services.Mcp.RegistroEnClaudeCode.Verbo;

    /// <summary>
    /// Abre la ventana HTML. Es lo que hace el arranque sin argumentos; queda como verbo explicito
    /// para los accesos directos que ya lo usan.
    /// </summary>
    public const string VerboHtml = "--html";

    private static bool EjecutarAccionDirecta(string[] args)
    {
        if (args.Length == 0) return false;

        switch (args[0])
        {
            case VerboWidget:
                EjecutarWidget();
                return true;

            case VerboBarra:
                EjecutarBarra();
                return true;

            // Esta es la mitad elevada de la limpieza de disco: la aplicacion se relanza a si misma
            // con permisos de administrador para las pocas cosas que los necesitan, hace lo suyo y
            // sale sin abrir ninguna ventana. Lo que hay que borrar llega en un archivo y el
            // resultado se escribe en otro, porque pedir permisos obliga a UseShellExecute y eso
            // impide redirigir la salida.
            case ElevacionService.VerboLimpiarElevado:
                if (args.Length > 2) ElevacionService.EjecutarComoHelper(args[1], args[2]);
                return true;

            case VerboHtml:
                VentanaUnica.Ejecutar(() => new MainFormBlazor());
                return true;

            case MenuContextualPerfiles.VerboUsar:
                if (args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]))
                {
                    PerfilesSinVentana.Usar(args[1]);
                }
                else
                {
                    PerfilesSinVentana.Elegir();
                }
                return true;

            case MenuContextualPerfiles.VerboElegir:
                PerfilesSinVentana.Elegir();
                return true;

            case var verbo when MenuContextualPerfiles.VerbosObsoletos.Contains(verbo):
                PerfilesSinVentana.AvisarObsoleto();
                return true;

            case MenuContextualComandos.VerboAdd:
                EjecutarPorDominio(args, ComandosSinVentana.Add);
                return true;

            case MenuContextualComandos.VerboRemove:
                EjecutarPorDominio(args, ComandosSinVentana.Remove);
                return true;

            case MenuContextualComandos.VerboUpdate:
                EjecutarPorDominio(args, ComandosSinVentana.Update);
                return true;

            case MenuContextualComandos.VerboElegir:
                ComandosSinVentana.Elegir();
                return true;
        }

        var archivosDeEntrada = args.Where(File.Exists).ToArray();
        if (archivosDeEntrada.Length == 0) return false;

        ConversionSinVentana.Ejecutar(archivosDeEntrada);
        return true;
    }

    /// <summary>
    /// Corre el widget de bandeja, uno solo por usuario. Si ya hay uno, no abre un segundo icono:
    /// avisa y sale, porque dos widgets haciendo lo mismo solo confunden.
    /// </summary>
    private static void EjecutarWidget()
    {
        using var mutex = new Mutex(initiallyOwned: true, ArranqueDelWidget.MutexDeInstanciaUnica, out var esElPrimero);
        if (!esElPrimero)
        {
            MessageBox.Show("El widget ya esta corriendo: miralo en la bandeja, al lado del reloj.",
                "Algoritmo DevTools", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.Run(new Widget.WidgetContext());

        // El mutex se libera al salir del using, no antes: mientras el widget corre, tiene que
        // seguir tomado para que el proximo intento lo vea.
        GC.KeepAlive(mutex);
    }

    /// <summary>
    /// Corre la barra del entorno, una sola por usuario. Si ya hay una, sale sin decir nada: la
    /// barra está a la vista, así que un cartel avisando que ya está sobra.
    /// </summary>
    private static void EjecutarBarra()
    {
        using var mutex = new Mutex(initiallyOwned: true, ArranqueDeLaBarra.MutexDeInstanciaUnica, out var esLaPrimera);
        if (!esLaPrimera) return;

        Application.Run(new Barra.BarraDeEntorno());

        // El mutex se libera al salir del using, no antes: mientras la barra corre, tiene que
        // seguir tomado para que el próximo intento la vea.
        GC.KeepAlive(mutex);
    }

    /// <summary>
    /// Los verbos del Commands Maker llevan el dominio como segundo argumento. Si falta, el menu
    /// quedo escrito por una version vieja o a mano: lo unico util es decir que se regenere.
    /// </summary>
    private static void EjecutarPorDominio(string[] args, Action<string> accion)
    {
        if (args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]))
        {
            accion(args[1]);
            return;
        }

        MessageBox.Show(
            "Falta el dominio. Volve a generar el menu contextual desde el Commands Maker.",
            "Commands Maker", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
