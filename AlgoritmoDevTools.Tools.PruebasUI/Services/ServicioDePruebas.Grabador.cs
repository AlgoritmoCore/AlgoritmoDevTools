using System.Text.Json.Nodes;
using AlgoritmoDevTools.Tools.PruebasUI.Grabador;
using AlgoritmoDevTools.Tools.PruebasUI.Motor;

namespace AlgoritmoDevTools.Tools.PruebasUI.Services;

public sealed partial class ServicioDePruebas
{
    private const string EnlaceDelGrabador = "__pruebasGrabar";

    private NavegadorDePruebas? _grabando;

    /// <summary>Cuántos pasos lleva la grabación en curso.</summary>
    public int PasosGrabados { get; private set; }

    /// <summary>
    /// Graba: cierra el browser sin ventana y abre Edge con ventana sobre el mismo perfil, con la sesión restaurada y el
    /// script de grabación. No abre si la sesión no está vigente, para que el login nunca quede grabado. Lo grabado se
    /// va guardando en la base de la herramienta (no en el repo) hasta que se revisa; termina al cerrar la ventana.
    /// </summary>
    public async Task GrabarAsync(string nombre)
    {
        // Sin sesión entra primero (solo o en la ventana de Edge), así el login nunca queda grabado.
        if (_sesion.Leer(Configuracion().UrlBase) is null && !await LoginAsync())
        {
            throw new InvalidOperationException("No hay sesión vigente y no se entró a la app: no se graba.");
        }
        if (!await _unaCosa.WaitAsync(0))
        {
            throw new InvalidOperationException($"Ya está {DescribirActividad()}.");
        }
        var configuracion = Configuracion();
        var grabacion = new Grabacion { Nombre = nombre };
        try
        {
            var sesion = _sesion.Leer(configuracion.UrlBase)
                ?? throw new InvalidOperationException("No hay sesión vigente: no se graba.");
            Cambiar(Actividad.Grabando, $"Grabando «{nombre}» en la ventana de Edge. Cerrala para terminar.");
            PasosGrabados = 0;
            await CerrarNavegadorAsync();

            var ejecutable = Ejecutable(configuracion) ?? throw new InvalidOperationException("No hay Edge ni Chrome instalado.");
            _grabando = await LanzadorDeNavegador.LanzarAsync(
                new OpcionesDeNavegador(ejecutable, Perfil, false, configuracion.Navegador.Viewport[0], configuracion.Navegador.Viewport[1], "about:blank"),
                aviso => Aviso?.Invoke(aviso, "estado-advertencia"));
            await SesionDePruebas.RestaurarAsync(_grabando, sesion);

            var pagina = (await _grabando.PestaniasAsync()).First();
            var pestania = await _grabando.EngancharAsync(pagina.Id);
            await pestania.EnviarAsync("Page.enable");
            await pestania.EnviarAsync("Runtime.enable");
            await pestania.EnviarAsync("Runtime.addBinding", new { name = EnlaceDelGrabador });
            await pestania.AgregarScriptAsync(Pestania.LeerRecurso("PruebasUI.motor.js"));
            await pestania.AgregarScriptAsync(SesionDePruebas.ScriptDeLocalStorage(configuracion.UrlBase, sesion));
            await pestania.AgregarScriptAsync(Pestania.LeerRecurso("PruebasUI.grabador.js"));

            _grabando.Canal.Evento += evento =>
            {
                if (evento.Metodo != "Runtime.bindingCalled" || evento.Parametros.GetProperty("name").GetString() != EnlaceDelGrabador)
                {
                    return;
                }
                if (JsonNode.Parse(evento.Parametros.GetProperty("payload").GetString() ?? "{}") is JsonObject paso)
                {
                    lock (grabacion)
                    {
                        grabacion.Pasos.Add(paso);
                        PasosGrabados = grabacion.Pasos.Count;
                        // Se guarda a medida que llega: si DevTools se cierra, lo grabado no se pierde.
                        _repositorio.GuardarGrabacion(nombre, grabacion.Serializar());
                    }
                    Notificar();
                }
            };
            await pestania.EnviarAsync("Page.navigate", new { url = configuracion.UrlBase });

            while (_grabando.Vivo)
            {
                await Task.Delay(500);
            }
            lock (grabacion)
            {
                _repositorio.GuardarGrabacion(nombre, grabacion.Serializar());
            }
            Aviso?.Invoke($"Grabación «{nombre}» terminada: {grabacion.Pasos.Count} pasos. Revisala en Grabar antes de guardarla.", "estado-exito");
        }
        finally
        {
            if (_grabando is not null)
            {
                await _grabando.DisposeAsync();
                _grabando = null;
            }
            Cambiar(Actividad.Libre, null);
            _unaCosa.Release();
        }
    }

    /// <summary>Termina la grabación en curso, como cerrar la ventana.</summary>
    public async Task TerminarGrabacionAsync()
    {
        if (_grabando is not null)
        {
            await _grabando.DisposeAsync();
        }
    }
}
