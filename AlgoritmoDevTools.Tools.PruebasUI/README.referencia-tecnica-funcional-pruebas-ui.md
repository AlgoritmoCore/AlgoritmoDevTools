# Pruebas de pantalla (PruebasUI) — referencia técnico-funcional

Herramienta de DevTools que graba, corre, muestra en vivo y guarda el historial de las pruebas de pantalla de
SoftCerealCore. Las pruebas son archivos JSON en un repo aparte (`<repos>\.pruebas-ui`); el browser es el **Edge
instalado, sin ventana**, manejado por CDP con un motor propio, sin Playwright. Reemplaza de a poco a `_pruebas-ui`
(Playwright, caminos en C#), que sigue andando mientras se migra.

Plan y decisiones: `.planes/DevTools/PruebasUI/PruebasUI - Pruebas de pantalla desde DevTools (plan).md`.

## 1 · Qué hace

- **Correr** casos por caso, carpeta, item o `todos`, en serie o en paralelo (pestañas), con *Lento* (pausa y resaltado),
  *Aislado* (contexto limpio por caso) y *Sólo repetibles* (cada caso frena antes de la primera marca `graba`, § 9c).
  Lo que graba pide confirmación desde la pantalla; desde el MCP corre sin preguntar, salvo que se pida (§ 9g).
- **Ver en vivo**: un panel con los cuadros del browser (CDP `Page.startScreencast`) que se **incrusta** al costado de la
  pantalla, se **separa** a una ventana propia o se **oculta**. Oculto o con DevTools minimizado, la prueba sigue igual:
  el browser no tiene ventana que Windows pueda frenar.
  El panel **arranca oculto** (el estado no se recuerda entre sesiones) y se muestra al costado cuando arranca una tanda
  o el login automático (`ServicioDePruebas.PanelPedido` → `VentanaDelPanel`); si ya se veía, queda donde estaba.
  **Detener** (el stop del grupo de íconos del panel; es el único: la solapa En vivo no tiene otro botón que haga lo
  mismo) (`ServicioDePruebas.Detener`) suelta el control, borra `UltimoCuadro` y dispara `Detenido`: el panel se
  oculta y la ventana separada se cierra, así no queda a la vista la imagen de una corrida cortada. Con el panel oculto
  los cuadros que llegan tarde no se guardan en `UltimoCuadro`. Una tanda que termina sola deja el panel como está.
  Los cuadros se piden en JPEG calidad 85 al ancho del panel **en píxeles de la pantalla** (`devicePixelRatio`): un
  `ResizeObserver` (`devtools.observarAncho`) avisa cada cambio de tamaño y `Pestania.IniciarScreencastAsync` reinicia
  el screencast si el ancho cambió. El browser manda cuadros sólo cuando la página cambia: el servicio guarda el último
  (`UltimoCuadro`) y el panel que se abre al separarlo o acoplarlo arranca con él. No volver a `maxWidth` en píxeles CSS
  ni a `max-width` en la imagen: en pantallas con escalado los cuadros se ven borrosos y no crecen con la ventana.
- **Control manual**: el botón del puntero en el grupo del panel (Ocultar, PiP, Control, Detener) le pasa al browser de
  pruebas el mouse sobre la imagen y el teclado con el foco en el panel (`devtools.armarControlManual` →
  `PanelEnVivo.Raton/Tecla` → `ServicioDePruebas.RatonManualAsync/TeclaManualAsync` → CDP `Input.dispatch*Event` en la
  pestaña que muestra el panel). La posición viaja de 0 a 1 sobre la parte visible de la imagen y se pasa a la página
  con `navegador.viewport`. Mientras está tomado, la tanda **se pausa antes del paso siguiente**
  (`EjecucionDeCaso.AntesDeCadaPaso`, en `Interprete.PasosAsync`); un paso que ya empezó (una espera, un reintento) sigue
  corriendo y su timeout sigue contando. Ocultar el panel suelta el control: la tanda no puede quedar en pausa sin que
  se vea. Lo que se hace a mano no se registra como paso.
- **Seguridad de la base local** (`Corrida/SeguridadLocal.cs`, `Services/ActualizadorDeSeguridad.cs`): dos cosas que
  hacen fallar una tanda sin que sea un defecto de la pantalla. Se ven en el recuadro de estado («Catálogo de Seguridad» y
  «Permisos»), que se recalcula con la flecha circular incrustada en su esquina superior derecha; sin build, sin base o sin usuario guardado quedan "sin revisar", no en error.
  - **Catálogo**: compara la huella que declara el SQL embebido en la `Algoritmo.Seguridad.Infrastructure.dll` más nueva
    de `Algoritmo.Seguridad.API/bin` (`@huella nvarchar(64)=N'…'`, la que levanta Tye) con la última
    `Seguridad.PublicacionCatalogo.HuellaContenido`. Si difieren, Seguridad rechaza el menú (`Autorizacion/ConsultarMenu`
    500, "El catálogo instalado no coincide con el artefacto efectivo") y la app se queda en "Preparando su espacio de
    trabajo".
    Antes de eso compara el catálogo del código (`Algoritmo.Seguridad.Infrastructure/DataBases/Seeding/Autorizacion/CatalogoAutorizacion.json`)
    con el recurso `Autorizacion.Catalogo.json` que esa misma DLL trae incrustado, byte por byte y sin cargarla
    (`SeguridadLocal.RecursoIncrustado`, con `PEReader`). Si difieren queda **"sin compilar"** (`HayQueCompilar`), con
    el triángulo de alerta y el motivo en el tooltip, y «Update database» deshabilitado. Cubre el caso que la comparación
    build-contra-base no ve: el JSON cambió (una rama, un rebase) y el API que corre en Tye es de antes, así que build y
    base coinciden entre sí pero la app se cae al entrar. Arreglo: compilar `Algoritmo.Seguridad.API`, reiniciar
    «seguridad» en Tye y recién después «Update database». **No** publicar primero: el actualizador compila Infrastructure y
    publicaría el catálogo nuevo mientras el API que corre sigue esperando el viejo; por eso `ActualizadorDeSeguridad`
    se niega en ese estado. Un build anterior a que existiera el recurso, o el repo sin el JSON, no se compara (no es un
    error). Cuando el login automático encuentra la app caída, el motivo suma «Puede ser Seguridad: …» si el catálogo
    no está al día (`PistaDeSeguridadAsync` en `ServicioDePruebas.LoginAutomatico.cs`). Tests: `Corrida/SeguridadLocalTest.cs`.
  - **Permisos**: las funcionalidades activas que ningún rol del usuario del login automático concede (usuario por
    `Seguridad.Usuario.Login` + `Directorio.GrupoEconomico.Nombre`, que es lo que pide el login, o su `Codigo`). Esas pantallas abren con "No tiene acceso a esta
    funcionalidad". Pasa con cada funcionalidad nueva del catálogo: los roles iniciales se arman **una sola vez por
    grupo** (`MANUAL_[Seguridad].zzzzz_AprovisionarRolesIniciales`) y el actualizador no repone permisos, ni siquiera al
    Administrador General, que por diseño "incluye todo".
  - **Dos botones, siempre a la vista** (`ActualizadorDeSeguridad`, `BotonDeSeguridad` en la pantalla). Cada uno hace
    una sola cosa; mientras corre uno, o una tanda, los dos quedan deshabilitados. La salida va a `seguridad.log` de la
    carpeta de datos y se ve con el ojo. No se pueden cortar a mitad, a propósito.
    - **«Update database»**, al lado de «Catálogo de Seguridad»: corre el actualizador habitual sólo para Seguridad
      (`AlgoritmoCore/Utils/DataBase/Objects/31_MigrationsIncrementalAddUpdate.ps1 -Domain Seguridad`, ~6 min)
      **aunque el catálogo ya coincida**: también hace falta por migraciones u objetos nuevos de Seguridad, que el
      chequeo del catálogo no ve. Antes compara la base del actualizador (`-Help`, que lee
      `Utils/DataBase/AlgDomainFunctions.psm1`) con `baseLocal` de `pruebas.json` y **no corre si difieren**:
      actualizaría una base que las pruebas no usan. Deshabilitado con «sin compilar» (motivo en el tooltip).
    - **«Dar permisos»**, al lado de «Permisos»: concede al rol `ADMINISTRADOR_GENERAL` del usuario del login automático
      todas las acciones activas que le falten, en una transacción (`SeguridadLocal.ConcederAlAdministradorGeneralAsync`),
      y después **descarta la sesión guardada** y cierra el browser de pruebas si nadie lo usa
      (`ServicioDePruebas.DescartarSesionAsync`). Es lo que hace falta para que SUADMIN vea un punto de menú nuevo:
      `CatalogoAutorizacion.json` crea la funcionalidad, sus acciones y la opción de menú, pero no la asigna a ningún rol,
      y el menú se arma **al iniciar sesión**, así que con la sesión vieja no aparece aunque el permiso ya esté. La
      próxima tanda vuelve a entrar con el login automático. Descarta la sesión aunque no haya concedido nada, por eso
      sirve también con «Permisos: todos». Deshabilitado sin usuario guardado, con «sin compilar» o si el usuario no tiene
      `ADMINISTRADOR_GENERAL` (esos permisos se asignan a mano en Seguridad › Roles). Un tramo retenido conserva su
      pestaña con la sesión de antes.
    - Orden con una funcionalidad nueva: compilar `Algoritmo.Seguridad.API` y reiniciar «seguridad» en Tye, «Update
      database» (publica el catálogo con la funcionalidad) y «Dar permisos».
- **Historial** en la base de la herramienta (SQLite), con "qué cambió desde el último OK" y exportación a
  `historial.jsonl` en el formato de `_pruebas-ui`. En la solapa, el clic en una corrida despliega sus casos justo
  debajo de la fila, y el clic en un caso despliega ahí mismo lo que pasó. Otro clic lo cierra (`DetalleDelResultado`
  en `PruebasUIPagina.razor`).
  - **Grillas**: las dos (`.pruebas-historial`) usan `table-layout: fixed` con anchos en `<colgroup>`. Con el ancho
    automático, los motivos largos estiraban la grilla más allá de la ventana; ahora lo largo se parte dentro de su
    celda. En la de casos, «Paso y motivo» se lleva casi todo el ancho (Caso 20 %, Resultado 84 px, s 40 px).
  - **Detalle**: primero va la falla, en un recuadro que ocupa el ancho (`.detalle-falla`: «Falló en «paso»» y el
    motivo completo). Debajo va «Desde el último OK». De `errores.txt` se muestra **sólo la consola**
    (`PruebasUIPagina.ConsolaDe`, hasta 70 % del alto), y nada si vino vacía: paso y motivo ya están en el recuadro. El
    archivo los repite porque es lo que se adjunta al TP o a soporte; no sacarlos de ahí. `notificaciones.txt` (lo que
    vigila `VigilarErroresPosterioresAsync` después de grabar) se muestra en un recuadro sólo si el back mandó errores;
    si dice «(sin notificaciones de error en N s)», queda como una línea chica. **Las capturas no se dibujan en el
    detalle**. Arriba a la derecha del título hay un grupo de íconos: carpeta (`IconosSvg.Carpeta`, abre la carpeta
    del caso) e imágenes (`IconosSvg.Imagenes`, abre el carrusel con `CarruselDeCapturas.AbrirDesdeLaFalla`).
  - **Desde el último OK** (`RepositorioDePruebas.DesdeElUltimoOk`): busca el último OK del mismo caso en otra corrida
    y compara el código (ui, back, pruebas) y las huellas del camino y del caso. Si el caso **nunca pasó**, lo dice así:
    no hay contra qué comparar. No es un error; pasa con todo caso nuevo o que todavía no anduvo (f2-5 el 03/12).
  - **Carrusel** (`CarruselDeCapturas`): un diálogo con el estilo del lector de .md (`.lector`). Muestra una captura
    grande con flechas, ← → Inicio Fin, el pie con paso, tipo, momento y ms, el motivo si el paso falló y las miniaturas
    para saltar. Se cierra con Esc, ✕ o un clic afuera. Arranca en la última captura del paso que falló, o en la primera
    si no falló ninguno. El clic en la grande la abre con el visor de imágenes de Windows. Al elegir otro caso, el
    diálogo se cierra. `CapturaDelRegistro.Url` lee el PNG una sola vez, porque cada flecha vuelve a dibujar la grande y
    las miniaturas.
- **Registro de pasos** por caso: captura antes, en el momento (con el elemento marcado) y después, intentos, y consola y
  red del tramo.
- **Grabar** en un Edge con ventana y **revisar antes de guardar**: qué pasos entran, qué valor es dato del caso y qué
  queda fijo, y si se guarda camino y caso, sólo un caso para un camino existente, o sólo el camino.
- **Defectos** que no son del item (`Defectos\` del repo) y alertas cuando una falla los delata. Se registran desde la
  falla («Registrar defecto» en En vivo y en Historial y fallas); mientras no estén corregidos, la falla que los delata
  cuenta como DEFECTO y no como FALLO, y un paso puede rodearlos (`siDefecto`) para que el caso siga (§ 9d).
- **Instalación** (un punto más del recuadro de estado, ya no una solapa; `Services/ChequeoDeInstalacion.cs`): browser y
  su versión, políticas de empresa, skill, repo de pruebas, sqlcmd y base, proyecto del front, salida a internet
  bloqueada y CDP por pipe. Se revisa al entrar a la pantalla (y con la flecha de revisar) **sólo si cambiaron los
  requisitos**: cuando todo da bien se guarda en la preferencia `InstalacionRevisada` la huella de lo que se revisó
  (`HuellaDeRequisitos`: ejecutable del browser y su `ProductVersion`, browsers preferidos, política que bloquea, si la
  skill está desactualizada, carpeta de pruebas, `baseLocal`, proyecto y perfil del front, más `VersionDeLosChequeos`)
  con la fecha. Mientras la huella sea la misma se muestra «al día» sin arrancar nada; una actualización de Edge, otra
  carpeta, otra base o una skill nueva la cambian y se vuelve a revisar. Si algo falla se borra la huella y se ve
  «revisar» con un triángulo rojo; el detalle (tabla de chequeos, «Volver a revisar», «Actualizar la skill») se
  despliega con «detalle». Subir `VersionDeLosChequeos` cuando cambian los chequeos. Con una tanda corriendo no se
  revisa: usa el browser de pruebas.
  - Lo que cambia solo no es instalación y va en otros puntos del estado: app, sesión, Seguridad. Los errores de
    caminos y bloques y los casos con nombre repetido (`ProblemasDelRepo`) van como triángulo de alerta al lado de
    «Repo», con el detalle en el tooltip.
  - **Back**: lo que reportan los paneles de Tye, leídos con el mismo `ProveedorTye` que la barra y el Selector de
    servicios (`EntornoCompleto`: sin sidecars, externos ni contenedores de infraestructura). «no corre» si no contesta
    ningún panel, «arrancando (N/M)» mientras falta alguno y «arriba (N/M)» con todos `ready`; el tooltip nombra los
    que no están listos. El ojo abre la barra del entorno de DevTools, desde donde se controla Tye
    (`AbrirLaBarraDelEntorno` → `ArranqueDeLaBarra.Lanzar()`, que la trae al frente si ya está abierta). Si no había
    barra borra antes el sello de conexión, igual que «Controlar» del Selector: el entorno lo levantó otro y con qué
    base no consta; con la barra ya abierta no lo toca. Sin Tye queda deshabilitado: levantar el back es del Selector.
    Se relee con cada revisión del estado.

## 2 · Piezas

| Carpeta / archivo | Qué es |
|---|---|
| `Motor/TransporteCdp.cs` | `ITransporteCdp`: pipe (`TransportePipe`) o WebSocket del puerto (`TransporteWebSocket`) |
| `Motor/ProcesoConPipe.cs` | Arranca el browser con `--remote-debugging-pipe`: hereda los descriptores 3 y 4 por `STARTUPINFO.lpReserved2` |
| `Motor/CanalCdp.cs` | Comandos con id, eventos, sesión por pestaña (`flatten`), `MetodosEnviados` |
| `Motor/LanzadorDeNavegador.cs` | Encuentra Edge/Chrome (App Paths), arma los argumentos, pipe y si no puerto; `UbicadorDeNavegador.PoliticaQueBloquea` |
| `Motor/NavegadorDePruebas.cs` | Browser: versión, contextos aislados, pestañas, cookies, descargas, cierre |
| `Motor/Pestania.cs` | Pestaña: evaluar, clic y teclas por CDP `Input`, capturas, screencast, consola y red |
| `Motor/motor.js` | Selectores, chequeos antes de actuar, resaltado (recurso embebido) |
| `Motor/Actuador.cs` | Acciones con la semántica de Playwright: reintentos, selectores estrictos, `verificar` que reintenta |
| `Motor/EsperasDeLaApp.cs` | Arranque del WASM, espacio de trabajo, spinner, combo de Syncfusion, mapeos duplicados |
| `Motor/RegistroDePasos.cs` | `registro.json` y capturas por paso |
| `Lenguaje/Camino.cs`, `CatalogoDeCaminos.cs` | Modelo y validación de caminos y bloques |
| `Lenguaje/Plantillas.cs` | `{dato}`, `{item.campo}`, `{esperado.x}`, `{hoy±n}`, `{corrida}` |
| `Lenguaje/ValidadorDeCaso.cs` | El caso contra la sección `datos` del camino y sus `sql` (§ 9e) |
| `Lenguaje/Interprete.cs` | Corre los pasos |
| `Lenguaje/ZonaQueGraba.cs` | Las marcas `graba` sin correr: si un caso puede grabar antes de su `hasta` (§ 9c), también por sus `sql` (§ 9e) |
| `Lenguaje/ArchivoSql.cs` | Dónde está un .sql: caso, carpetas de arriba hasta la del item, camino o carpeta del incidente; repetidos y deploys del catálogo (§ 9e) |
| `Lenguaje/AccionesNativas.cs` | Las acciones compiladas en DevTools |
| `Corrida/*` | `Caso`, `Efectos`, `Plan`, `BuscadorDeCasos`, `Versiones`, `Alertas`, `BaseLocal`, `ConfiguracionDePruebas` |
| `Corrida/IncidenteDelCaso.cs`, `Corrida/SqlDeTramo.cs` | Las carpetas de `.planes` del caso y los `sql` que corre antes de cada tramo (§ 9e) |
| `Corrida/RegistroDeDefectos.cs` | Registrar un defecto desde una falla: la propuesta (carpeta, texto que lo delata) y el .md con el próximo número (§ 9d) |
| `Lenguaje/RodeosDeDefectos.cs` | «Crear rodeo»: el paso que falló, buscado en el camino y sus bloques, y el `siDefecto` agregado sin reformatear el archivo (§ 9d) |
| `Services/RepositorioDePruebas.cs` | SQLite: `PREFERENCIAS`, `SESION`, `CORRIDAS`, `RESULTADOS`, `GRABACIONES` |
| `Services/SesionDePruebas.cs` | Sesión y credenciales cifradas con DPAPI, restauración, `/bff/session` |
| `Services/ServicioDePruebas.LoginAutomatico.cs` | Login automático con las credenciales guardadas, un solo intento |
| `Services/FrontDeLaApp.cs` | Levantar, reiniciar y detener el front (`dotnet run`), `front.log`, propio o ajeno |
| `Corrida/SeguridadLocal.cs`, `Services/ActualizadorDeSeguridad.cs` | Catálogo de Seguridad y permisos del usuario en la base local; botones «Update database» y «Dar permisos» |
| `Services/ServicioDePruebas.Tramos.cs` | Correr por tramos: estado de cada tramo del caso (aprobado, falló, cambió) y cuál se habilita |
| `Services/ServicioDePruebas.cs` (+ `.Grabador.cs`) | La herramienta en marcha: browser, tanda, login, grabación, panel |
| `Services/ChequeoDeInstalacion.cs` | El punto Instalación del estado, la huella de los requisitos y los problemas del repo |
| `Grabador/grabador.js`, `Grabador/Grabacion.cs` | Script de grabación; revisión y escritura en el repo |
| `AlgoritmoDevTools.UI/Paginas/PruebasUIPagina.razor(.cs)` | La pantalla |
| `AlgoritmoDevTools.UI/Componentes/GrillaDeCasos.razor(.cs)` | La grilla de lo elegido: subcarpetas (item › fases) › casos › tramos, checks y correr por fila (§ 9f) |
| `AlgoritmoDevTools.UI/Componentes/ListaDeTramos.razor(.cs)` | Los tramos de un caso con su estado y correr hasta cada uno: en el detalle del caso y en la grilla (§ 9f) |
| `Corrida/OrdenNatural.cs`, `Corrida/ResumenDeCasos.cs` | Orden del árbol y la grilla (`Fase2` antes que `Fase10`) y el resumen de la fila de un grupo (§ 9f) |
| `AlgoritmoDevTools.UI/Componentes/PanelEnVivo.razor(.cs)`, `PruebasUIGrabar.razor(.cs)` | Panel en vivo (grupo de íconos: Ocultar, PiP y, mientras corre, Detener) y sección Grabar |
| `AlgoritmoDevTools.UI/Componentes/CarruselDeCapturas.razor(.cs)` | Carrusel de las capturas de un caso en Historial y fallas |
| `AlgoritmoDevTools.UI/Servicios/IVentanaDelPanel.cs`, `AlgoritmoDevTools.Shell/VentanaDelPanel.cs`, `AlgoritmoDevTools.UI/RaizDelPanel.razor` | El panel separado en una ventana del Shell |
| `AlgoritmoDevTools.UI/Paginas/Configuraciones.PruebasDePantalla.cs` | La carpeta del repo de pruebas |
| `AlgoritmoDevTools.UI/Componentes/CredencialesDePruebas.razor` | Usuario, contraseña y grupo económico del login automático: **sólo en la pantalla** (la solapa que abre la llave, a la derecha de las solapas). No va en Configuraciones › Pruebas de pantalla, que sólo tiene la carpeta del repo (pedido del usuario, 04/12) |

## 3 · El browser de pruebas

- **Edge instalado sin ventana** (`--headless=new`), Chrome si no hay Edge. Perfil propio en
  `%LOCALAPPDATA%\AlgoritmoDevTools\PruebasUI\perfil`. Salida bloqueada: `--host-resolver-rules="MAP * ~NOTFOUND ,
  EXCLUDE localhost"` y `--no-proxy-server`. Pantalla fija (`navegador.viewport`, 1440×900) con
  `Emulation.setDeviceMetricsOverride`; agente sin `HeadlessEdg` (`Emulation.setUserAgentOverride`).
- **Transporte: pipe, verificado.** `--remote-debugging-pipe` funciona desde .NET con `CreateProcess` y
  `lpReserved2` (prueba `ArrancaPorPipeSinPuerto`, Edge 158). Si no respondiera, cae a `--remote-debugging-port=0`
  (puerto al azar en 127.0.0.1, leído de `DevToolsActivePort`) y lo avisa.
- **Puerto de depuración a pedido** (`navegador.puertoDeDepuracion: true` en `pruebas.json`,
  `ConfiguracionDelNavegador.PuertoDeDepuracion`): el browser sin ventana arranca directo con
  `--remote-debugging-port=0` (`PreferirPipe: false`). Edge anota el puerto en `perfil\DevToolsActivePort`, y desde
  afuera se puede abrir `http://127.0.0.1:<puerto>/json/list` y engancharse a cada pestaña por su
  `webSocketDebuggerUrl` mientras DevTools la maneja, para ver la consola completa o la excepción que no llega al registro
  del caso. El puerto cambia en cada tanda, porque el browser se relanza. **Dejarlo en `false`** fuera de un diagnóstico:
  cualquier proceso local puede conectarse a ese puerto y leer las cookies de la sesión. La plantilla lo trae en `false`.
  - *Cuándo usarlo*: cuando la app muestra el cartel de error o falla al arrancar y el registro del caso no alcanza para
    saber por qué. Así se encontró el 03/12 que el cartel de f3-1 lo disparaba la espera del wasm y no una excepción
    (ver «Causa encontrada el 03/12»).
  - *Cómo*: poner `true`, correr el caso y, mientras corre, leer el puerto de la primera línea de
    `%LOCALAPPDATA%\AlgoritmoDevTools\PruebasUI\perfil\DevToolsActivePort`. Con eso, un script que consulte `/json/list`
    cada ~150 ms y se enganche a cada `page` nueva (Node 24 ya trae `WebSocket`) con `Runtime.enable`, `Log.enable`,
    `Network.enable` y `Page.enable` anota la consola con el stack de cada `console.error`, las excepciones, las
    respuestas ≥ 400 y las navegaciones. Conviene que el script no anote cabeceras, cookies ni cuerpos.
  - *Se aplica al lanzar el browser*: el modo (pipe o puerto) se elige al abrir Edge. Como el browser se cierra al
    final de cada tanda, el cambio toma efecto en la tanda siguiente. Si quedó un tramo retenido, recién toma efecto
    cuando ese tramo se suelta. El browser que abren el login o Instalación › Revisar no se cierra solo: si el valor
    cambió desde que se lanzó y no tiene pestañas en uso, `ServicioDePruebas.NavegadorAsync` lo cierra y lo relanza
    (compara con lo pedido al lanzar, `_lanzadoConPuerto`, no con el transporte: un pipe que no respondió cae en puerto
    y se relanzaría siempre). Antes de eso, Instalación seguía marcando «CDP · revisar» con el valor ya en `false`.
  - Al terminar el diagnóstico, **volver a `false`**. `.pruebas-ui` es un repo: no commitear `pruebas.json` con `true`.
- **Vida**: arranca al primer uso. Al terminar cada tanda se limpia y se cierra, salvo que quede la app abierta o un
  tramo retenido (ver «El localStorage es del origen donde quedó la app»). Login y grabación lo cierran para abrir Edge con ventana. Se cierra con `Browser.close`; si no responde, `Kill(entireProcessTree)` sobre su propio proceso. El que
  quedó vivo de una sesión anterior se reconoce por `devtools-pid.txt` (número y hora de arranque) en el perfil.
- **Una ventana por pestaña** (`Target.createTarget` con `newWindow: true`). Sin eso, las pestañas que no están al frente
  no dibujan cuadros y el chequeo "quieto" se quedaba esperando (verificado: la suite se colgaba).
- **Aislado** = `Target.createBrowserContext` (cookies y almacenamiento propios) con la sesión restaurada.

## 3b · El front de la app

Los controles van en el recuadro de estado, al lado de «Front»: un grupo de íconos con *play* (levantar) cuando
está detenido o falló, que pasa a ser la flecha circular (*reiniciar*) mientras corre, y *stop* (sólo para el front
propio), más un ojo que muestra u oculta la salida (`front.log`). Mientras compila o arranca se ve un spinner antes
del estado. La salida no se abre sola al levantar o reiniciar: se abre con el ojo, en un recuadro con otro ojo arriba
a la derecha para ocultarla; si el front falla queda la línea roja con el motivo. La salida de Seguridad se ve igual,
con «ver la salida» en su línea de falla o de progreso.

*Levantar el front* corre `dotnet run --project <repos.ui>\<front.proyecto> --launch-profile "<front.perfil>"`
(«WASM.Server DEV»: https 5590 y http 5190, que redirige a https) por `cmd` con la salida a `front.log` de la carpeta de la herramienta: así sigue vivo aunque se
cierre DevTools, y al volver se lo reconoce como propio por `front-pid.txt`. Estados: detenido, compilando, arrancando
(`Now listening on`), arriba (`urlBase` responde), falló (el proceso terminó solo; el detalle es la última línea con
"error"), ajeno (otro proceso escucha en el puerto). *Reiniciar* termina sólo el árbol propio y recompila; uno ajeno
(Visual Studio) se corta únicamente con confirmación. Si Visual Studio tiene los archivos tomados, el error de
`dotnet` (MSB3027) se muestra tal cual.

**Sin compilar.** Al lado de *play* / *reiniciar* hay un doble triángulo (`IconosSvg.SinCompilar`, fast-forward) que
levanta con `--no-build`. Sólo levanta: está habilitado con el front *detenido* o *falló* y deshabilitado en cualquier
otro estado (*compilando*, *arrancando*, *arriba*, *ajeno*); se habilita al frenarlo. No hay "reiniciar sin compilar"
desde la barra:

- `ComandoDelFront.De(configuracion, compilar: false)` lo agrega **al final** de los argumentos, así el proyecto sigue
  en `Argumentos[2]`, que es donde lo lee `ChequeoDeInstalacion`.
- Arranca en *arrancando* y no en *compilando* (`ComandoDelFront.Compila`), porque `Now listening on` sólo hace pasar
  de *compilando* a *arrancando*.
- La confirmación para cortar un front ajeno levanta como se pidió (`_reiniciarCompilando`).
- Usa lo último compilado en `Server\bin`, también el WASM del Client. **No toma el código que cambió después**: sirve
  cuando compilaste vos (en Visual Studio, por ejemplo) o cuando no cambió nada. Si nunca se compiló, `dotnet` falla y
  el front queda en *falló* con su mensaje.

## 4 · El lenguaje de caminos

Un camino (`.camino.json`) o un bloque (`.bloque.json`) tiene `motor`, `camino` o `bloque`, `descripcion`, `efectos`,
`tramosQueNoGraban` (sólo sin marcas `graba`, § 9c), **`datos`** y `pasos`. Esquemas: `.pruebas-ui/esquemas/`. **Un nombre, un archivo**: el camino `X` está en `X.camino.json` y el bloque `Tema/X` en `Bloques\Tema\X.bloque.json`; si no coinciden, no carga.

**`datos`** es el contrato con el caso: `tipo` (texto, numero, fecha, siNo, opcion, lista, objeto), `obligatorio`,
`porDefecto`, `requiereSi`, `descripcion`, `ejemplo`, `buscar` (un .sql con valores reales), `valores`, `de`, `campos`.
El camino no carga si usa un `{dato}` que no declara; el caso no corre si le falta un obligatorio, trae uno no
declarado, un tipo que no coincide o una opción fuera de `valores`.

**Pasos**

| Paso | Qué hace |
|---|---|
| `navegar` | `Blazor.navigateTo` (nunca recargar: reinicia el WASM). Con `rutas`, el valor es una clave del mapa |
| `clic`, `dobleClic`, `pasar` | Con los chequeos de su acción; `forzar` saca "recibe el evento". `dobleClic` manda click, click y dblclick (árboles de selección); el grabador lo graba como un solo paso |
| `tipear`, `numero`, `fecha` | Clic, seleccionar todo, tecla por tecla. `numero` y `fecha` salen con Tab; la fecha va dd-MM-yyyy |
| `elegir` | AlgComboBox: abre, filtra, espera la opción, prefiere la exacta, espera que cierre. Con `posicion` (1 es la primera) elige por el lugar en la lista, sin mirar el texto (§ 9d) |
| `buscar` | AlgSearch: tipea la primera palabra de 3 letras (o `tipeo`), elige la opción, gana la exacta |
| `tecla` | Enter, Tab, Escape, Backspace, Delete, flechas, Home, End |
| `esperar` | `quieto`, `espacioDeTrabajo`, `arranque` (recarga la app), milisegundos o un selector (`oculto` para que se vaya) |

`esperar: quieto` (y las acciones nativas que esperan quietud) espera que no haya spinner de Syncfusion **y** que la barra de estado del pie (`AlgGeneralLoader`, `.alg-general-loader.has-message`) no muestre «Procesando…» ni otro mensaje de actividad, las dos cosas sostenidas 700 ms porque el «Procesando…» aparece a los 500 ms de empezar el trabajo. El spinner se deja de mirar al tope del paso (15 s, o su `timeoutMs`), porque algunas pantallas lo dejan girando. La barra se espera hasta 120 s, porque el `GetEntidad` del alta CVT tarda unos 30 s. Sin la barra, el alta CVT daba quieta la pantalla con la operación todavía inicializándose, y la Cuenta seguía deshabilitada. **No volver a mirar sólo el spinner.**
| `verificar` | visible, oculto, habilitado, deshabilitado, texto, contieneTexto, valor, cantidad, url; reintenta 5 s; `no` |
| `captura`, `sql` | Captura con nombre; .sql de la carpeta del caso (o las de arriba hasta la del item), del camino o del incidente (§ 9e) con `contiene` / `noContiene` |
| `paso` | Nombre del tramo (va solo o junto con una acción) |
| `si` / `sino` | Sobre un dato (opcional que falta = falso), `visible`/`oculto`, `valor` de un campo (`es`/`contiene`), `igual` [a, b]; `no` niega |
| `repetir` + `como` | Una vez por elemento de una lista |
| `hasta` | El caso con ese `hasta` termina bien acá; un `hasta` que el camino no tiene falla antes de abrir la app |
| `graba` | Punto de no retorno, con el texto de qué graba lo que sigue. Con «Sólo repetibles» el caso termina bien acá; sin tildar, sigue. Ver § 9c |
| `usar` + `con` | Un bloque; un dato opcional que el caso no trae no se le pasa |
| `accion` | Acción nativa (abajo) |
| `siDefecto` | No es un paso: va junto a uno que hace algo en la pantalla. Rodeo de un defecto registrado y abierto si el paso falla con lo que lo delata (§ 9d) |

**Selectores** (`esquemas/selector.schema.json`): `rol`+`nombre`, `texto`, `etiqueta`, `placeholder`, `titulo`, `testId`,
`dialogo`, `css`; filtros `exacto`, `regex`, `conTexto`, `conTextoExacto`, `sinTexto`, `tiene`, `noTiene`, `dentroDe`,
`n`, `primero`, `ultimo`, `incluirOcultos`. Por defecto sólo elementos visibles. **Estrictos**: dos elementos hacen
fallar el paso. El css es el del browser (`:has()`, `:scope` sí; `:text-is` y `:visible` de Playwright no).

**Chequeos antes de actuar** (semántica de Playwright *actionability*): visible, quieto (misma caja en dos cuadros; si la
página no dibuja, a los 100 ms se mide igual), recibe el evento (`elementFromPoint`), habilitado, editable, no inerte.
Reintentos a los 100, 250, 500 ms y después cada segundo hasta `timeoutMs`.

**Acciones nativas (motor 1)**: `VerificarGrabado`, `VigilarErroresPosteriores`, `ControlarErrorDelBack`, `CerrarAlertas`,
`VolcarGrilla`, `DialogoAnidado`, `EsperarCargaLineal`, `ControlarDescargas` (PDF con PdfPig), y las tres que sumó la
migración de `OperacionCVT`: `SinMapeosDuplicados`, `MarcarEnGrillaVirtual` (baja por la grilla virtual de Trámites
hasta el grupo del pendiente) y `AceptarDialogo` (acepta el último diálogo; si frena, cita el mensaje rojo entre « »).
Una acción nueva es un release de DevTools: el catálogo crece sólo con lo que se repite en más de una pantalla.

## 5 · Sesión

**No hay botón Login.** Una tanda (o la grabación) sin sesión vigente entra sola con la cuenta guardada o, si no
puede (switch apagado, sin cuenta, o el único intento falló), abre la ventana de Edge para entrar a mano y sigue sola al
entrar (`EsperarLoginAsync` lanza `LoginAsync`). Si la ventana se cierra sin entrar (o pasan 15 minutos), la tanda
termina en lugar de esperar para siempre.

Login en **Edge con ventana** sobre el perfil de pruebas (`--app=<urlBase>`). DevTools sólo consulta `Storage.getCookies`
cada 2 s y, con la cookie `__Host-SoftCereal`, lee el localStorage con `DOMStorage.getDOMStorageItems`: no habilita
`Network`, `Input` ni `Runtime` (queda en `login-cdp.txt`), así la contraseña no pasa por DevTools. Guarda cookies y
localStorage cifrados con `ProtectedData` (DPAPI, usuario actual, entropía atada a `urlBase`) en `SESION`; el
vencimiento lo pregunta a `/bff/session` desde el browser sin ventana. Cada arranque y cada contexto aislado restauran
la sesión (`Storage.setCookies`, y el localStorage con un script por documento).

**El localStorage es del origen donde quedó la app, no del de `urlBase`.** `urlBase` es `https://localhost:5590`
(`pruebas.json`, `ConfiguracionDePruebas.UrlBase` y la plantilla): el front redirige `http://localhost:5190` a https
(`UseHttpsRedirection`) y la cookie `__Host-SoftCereal` exige https. Con `urlBase` en http, DevTools leía y reponía el
localStorage de `http://localhost:5190`, que la app nunca usa, y la app arrancaba con el que había dejado en el perfil
una corrida anterior. Ahora:

- Al entrar (a mano o con el login automático) se anota con la sesión el **origen real** de la pestaña de la app
  (`SesionGuardada.Origen`; en el login a mano, la pestaña de `urlBase` o, si redirigió, la del mismo host) y se lee
  el localStorage de ahí. El script de `ScriptDeLocalStorage` corre sólo en ese origen (`OrigenDeLaApp`; una sesión
  vieja sin origen usa el de `urlBase`).
- **Cada tanda que no sigue en una pestaña retenida borra antes el localStorage de ese origen** en el perfil
  (`NavegadorDePruebas.BorrarLocalStorageAsync`, `Storage.clearDataForOrigin`): arranca con el que se guardó al entrar
  y no con lo que dejó la app en otra corrida. Seguir un tramo no lo borra (la pestaña retenida depende de él).
  **No mandar `Storage.clearDataForOrigin` a la sesión del browser**: la primera versión lo hacía y Edge 158 respondió
  «Internal error» (aviso de la tanda del 02/12 a las 17:03). Hoy va por la sesión de una pestaña `about:blank` del
  contexto principal, que se abre y se cierra (`Target.attachToTarget` directo, sin `Pestania`, que quedaría suscripta a
  los eventos del canal). Que el error venga de que el browser no tiene partición de almacenamiento es una hipótesis
  leída de cómo funciona Chromium: si con la pestaña sigue el aviso, el localStorage viejo no se está borrando.
- **Al terminar una tanda el browser se limpia y se cierra, salvo que quede algo para reusar**
  (`ServicioDePruebas.LimpiarYCerrarNavegadorAsync`, en el `finally` de `CorrerAsync`). Limpiar es borrar todas las
  cookies del contexto principal (`NavegadorDePruebas.BorrarCookiesAsync`, `Storage.clearCookies`) y el localStorage del
  origen de la app, y cerrar el proceso (`CerrarNavegadorAsync`). La tanda siguiente lanza un browser nuevo, que repone
  solo la sesión guardada en `SESION` (`NavegadorAsync` → `RestaurarAsync`). La sesión guardada no se borra: lo que se
  limpia es el perfil. Si la tanda **no se detuvo**, no se limpia ni se cierra cuando queda una de estas dos cosas:
  - un tramo corrido solo dejó su pestaña retenida, porque «seguir desde la marca» la necesita viva con su estado;
  - quedó la **app abierta** (ver el punto siguiente).

  **Detener** siempre limpia y cierra. También cierran todo el login (con ventana o automático), descartar la sesión y
  cerrar DevTools.
- **La app queda abierta entre tandas** (`ServicioDePruebas.AppAbierta.cs`, pedido del 04/12). Arrancar la app es lo
  que más tarda. Medido el 04/12 en el primer caso de cada tanda: «Abrir la app» de 28 a 39 s y «Esperar el espacio de
  trabajo» de **128 a 151 s**, porque la app carga caché y metadatos. Los casos siguientes de la misma tanda tardan
  unos 11 s, porque reusan la pestaña. Para que la tanda siguiente también la reuse:
  - Al terminar, cada trabajador deja su pestaña como app abierta (`DejarAppAbierta`) en lugar de cerrarla. Lo hace si
    su último caso terminó bien (`arrancada`: una falla o la sesión vencida la ponen en false), si la tanda no se detuvo
    ni corrió aislada y si no quedó ya otra (con varios trabajadores gana el primero).
  - Al empezar, una tanda que no sigue un tramo retenido la toma (`TomarAppAbiertaAsync`). La condición es que sea el
    mismo browser, que la pestaña siga en el panel, que la URL de la app sea la misma, que la tanda no sea aislada y que
    la **versión del repo de la UI** (`Versiones.DelRepo`, con la huella de lo no commiteado) no haya cambiado. Si la
    UI cambió, la pestaña tiene el wasm viejo. Si no sirve, la cierra y el primer caso arranca la app como siempre.
  - Con la app abierta, el primer caso pasa por `PrepararSiguienteCasoAsync`, que cierra los diálogos y navega a la
    principal, en lugar de `AbrirLaAppAsync`.
  - Con la app abierta **no se borra el localStorage al empezar la tanda**. La app escucha los cambios de ese
    almacenamiento (`softcereal.sesion-cambio` en `seguridad.js`) y cambiaría de sesión.
  - Si `EstadoDeSesionAsync` dice que la sesión no está vigente, la app abierta se cierra antes del login, porque quedó
    con la sesión anterior.
  - No reemplazar la condición de la versión de la UI por «el front responde». Un front reiniciado con código nuevo
    responde igual, y la pestaña seguiría corriendo el wasm de antes.
- `AppRespondeAsync` acepta el certificado de desarrollo en localhost.

Origen del cambio: las corridas del 02/12 (15:19 a 16:08) se cayeron con «An unhandled error has occurred» en
«Confirmar sesión y permisos», justo después de pedir `POST /bff/context`, sin excepción en la consola y con
`/bff/session` en 200. **Que la causa sea el localStorage viejo es una hipótesis**: lo verificado es el desfase de
origen, no que la app se caiga por él. Si con esto se sigue cayendo, mirar la excepción con F12 en el Edge propio.
Cambiar `urlBase` cambia la clave de la sesión guardada: la primera tanda vuelve a entrar. La caída siguió en el login
automático, que entra en un contexto limpio y sin localStorage previo; eso le resta peso a la hipótesis. En `front.log`
aparece «Proxy BFF cancelado por la solicitud entrante: seguridad/contextos ... solicitud cancelada: True»: el que
abortó `POST /bff/context` fue el cliente, no el servidor.

**Causa encontrada el 03/12: no era una caída, sino la espera del wasm.** Corridas 11:01, 11:17 y 11:33 de f3-1
(USER198207), con la sesión válida (`/bff/session` y `POST /bff/context` en 200). Lo que se verificó:

- Todas las que fallaron tienen en la consola, al principio, «still waiting on run dependencies: dependency:
  wasm-instantiate». La de las 10:21, que pasó el arranque, no.
- En el `blazor.webassembly.js` que sirve el front, todo lo que el runtime escribe por stderr pasa por
  `Tt = e => { console.error(e || "(null)"); yt() }`, y `yt()` muestra `#blazor-error-ui`.
- Enganchado al browser de pruebas por el puerto de depuración (ver §3), el stack de esas líneas sale de `Tt`
  (`blazor.webassembly.js:1:51899`). No hubo ninguna excepción.

El runtime escribe esa línea cuando compilar el wasm tarda más de 10 s. Pasa con el browser sin ventana, con la CPU
ocupada (compilando en VS) o con un browser recién lanzado, que todavía no tiene el wasm compilado en caché. En el Edge
propio, con el wasm ya compilado, no aparece. DevTools tomaba el cartel como caída y cerraba la pestaña. Así cortaba los
pedidos en curso (`seguridad/contextos`, `ConsultarMenu`), y en Seguridad aparecían como `OperationCanceledException`,
500 y 503. Esos errores eran consecuencia, no causa. La consola cortada en «leer-respuesta-contexto» era sólo el momento
en que DevTools dejó de mirar. Ahora `CaidaAsync` reconoce este cartel y lo oculta (ver abajo). La recarga que hacía
`ArranqueAsync` cuando veía «wasm-instantiate» se sacó: la segunda carga volvía a tardar y fallaba igual.

**El cartel de Blazor y su excepción** (`EsperasDeLaApp.CaidaAsync`). El cartel `#blazor-error-ui` puede verse antes de
que la excepción llegue a la consola por CDP, o puede no llegar nunca. Antes, DevTools leía la consola una sola vez y
fallaba con «detalle en la consola del registro», aunque esa consola no tuviera nada. Ahora:

- `ExcepcionesDelCartelAsync` espera hasta 3 s, consultando cada 250 ms, a que aparezca en la consola una excepción no
  tolerada (`fail:`, `crit:`, `Exception` o `página:`).
- `MensajeDelCartel` pone en el motivo de la falla las tres primeras líneas de la excepción, hasta 400 caracteres. Si la
  excepción no llegó, el motivo lo dice y manda a mirarla con F12 en el Edge propio.
- Un cartel que se explica sólo con `erroresDeArranqueTolerados` no es una caída (`CaidaAsync` devuelve `null`). En ese
  caso no se espera: las esperas preguntan en cada vuelta y la demora se acumularía.
- **Tampoco es una caída el cartel de la espera del wasm** (`EsperasDeLaApp.EsperaDelWasm`). Si, pasados los 3 s, no
  hay ninguna excepción que no esté tolerada y la consola tiene «still waiting on run dependencies», `CaidaAsync` oculta
  el cartel (`display: none`) y devuelve `null`. El runtime repite la línea cada 10 s mientras espera: si el cartel
  vuelve, se oculta de nuevo. Si en algún momento llega una excepción de verdad, se falla con ella aunque siga la
  espera en la consola. Lo cubre la prueba `MotorContraEdgeTest.ElCartelPorLaEsperaDelWasmNoEsUnaCaida`. **No volver a
  recargar la página por «wasm-instantiate»**: la carga siguiente vuelve a tardar lo mismo.
- Lo usan:
  - `ArranqueAsync`, que si el cartel está tolerado lo cierra y sigue, y si ya lo ocultó la espera del wasm, sigue
    sin tocarlo;
  - `EspacioDeTrabajoAsync`, que falla en el momento en lugar de esperar `arranqueTimeoutMs` a un «Preparando su
    espacio de trabajo» que no se va a ir;
  - el login automático.
- **El login automático no marca las credenciales como fallidas si se cayó la app** (`EntrarSoloAsync`). Las esperas del
  formulario y de la salida del login cortan con la caída. Después de entrar se vuelve a mirar el cartel, porque la caída
  de «Confirmar sesión y permisos» llega con la cookie ya puesta. Queda `login-fallido.png`, el aviso lleva la excepción y
  la próxima tanda vuelve a intentar: no es un intento fallido de contraseña, así que no hay riesgo de bloquear el usuario.

**Login automático.** Es un interruptor a la derecha de las solapas (preferencia `LoginAutomatico` en la base de la
herramienta, prendido por defecto). La llave a su lado es una solapa más, sin texto (`SolapaCuenta`): abre el
formulario de la cuenta en el lugar de las demás solapas, subrayada como ellas, y está verde si hay una cuenta guardada
y roja si no. Después de la llave va el ojo del panel en vivo (`AlternarPanelEnVivo`): lo acopla si está oculto y lo
oculta si se ve; reemplaza al botón «Mostrar el panel en vivo». Apagado, las tandas y la grabación sin sesión vigente abren
Edge con ventana para entrar a mano **aunque haya credenciales guardadas** (`ServicioDePruebas.PuedeEntrarSolo`, que
usan `LoginAsync`, `EsperarLoginAsync` y `EntrarSoloAsync`); las credenciales no se borran. Prendido y con usuario,
contraseña y grupo económico guardados (en la pantalla o en Configuraciones › Pruebas de pantalla), las
tandas entran solas en el browser sin ventana, en un contexto limpio, con los campos `#InicioSesion-Usuario`,
`#InicioSesion-Clave`, `#InicioSesion-GrupoEconomico` y `#InicioSesion-Ingresar` (los de `_pruebas-ui`). Se guardan en
`CREDENCIALES` cifrados con DPAPI (entropía distinta de la sesión). **Un solo intento**: si no entra, queda
`login-fallido.png` en la carpeta de la herramienta y no se reintenta hasta que se guarden de nuevo, porque el login
bloquea el usuario después de varios intentos. Sin credenciales, la tanda abre la ventana de Edge.
- **Con credenciales que se pueden usar, un login automático que falla no abre la ventana de Edge.**
  - `EntrarSoloAsync` devuelve `null` si entró, o el motivo si no. `FallaDelLoginAsync` deja `login-fallido.png`
    (cuando la pestaña responde) y lo avisa.
  - `EsperarLoginAsync` también devuelve el motivo, **sin lanzar**: lanzar frenaba el depurador de Visual Studio en
    ese `throw` y no daba más información. Al arrancar, la tanda termina con «La tanda no pudo correr: …» y los casos
    pendientes quedan sin correr (`NoCorre`). Si la sesión vence en medio de un caso, ese caso falla con el motivo. El
    motivo se guarda en `_loginFallidoEnLaTanda`: los casos siguientes no vuelven a intentar el login.
  - **Sin front no se intenta.** Antes de la sesión, la tanda pregunta `AppRespondeAsync(urlBase)`. Si el front no
    responde, termina con «el front no responde en … Levantalo desde «Front»». `EntrarSoloAsync` hace la misma pregunta,
    porque la grabación también lo usa. Así no se espera el formulario hasta `arranqueTimeoutMs` contra un puerto
    cerrado.
  - `LoginAsync` devuelve `false`.
  - La ventana queda sólo para estos casos: sin credenciales, con credenciales marcadas como fallidas, o con el switch
    apagado.
  - Una excepción durante el login (por ejemplo, una página que no responde) también es un motivo. No marca las
    credenciales como fallidas.
  - Antes, cualquier falla volvía a la ventana sin avisar en la tanda. Pasó el 02/12 a las 17:03, cuando venció la
    sesión del login automático de las 16:28 (las sesiones del BFF duran 30 min).
- El login corre sólo si no hay sesión vigente: una tanda con sesión guardada no pasa por el login. Por eso **guardar
  credenciales descarta la sesión guardada** (`GuardarCredenciales`): la próxima tanda entra con ellas y no con la sesión
  de un login anterior, que puede ser de otro usuario.
- La pestaña del login se suma al panel en vivo mientras se completa (`ConectarAlPanelAsync(pestania, true)`) y al
  terminar el panel vuelve a la pestaña que mostraba.
- El grupo económico va en mayúsculas: se guarda así y se tipea así aunque se haya guardado en minúsculas antes.

## 6 · Trampas verificadas

- **El aviso «La sesión está próxima a vencer» tapa los clics.** Lo muestra la app
  (`Client/Shared/Reautenticacion.razor`) cuando faltan dos minutos para que la sesión venza por inactividad o por su
  duración máxima: un `aside role="status"` fijo abajo a la derecha, con el z-index más alto, justo donde quedan los
  botones de los diálogos. Antes el paso fallaba con «otro elemento recibe el clic: <aside> «La sesión está próxima a
  vencer…»» (f2-4 en la corrida 20261202-183434). Ahora la tanda le pone al actuador `CerrarAvisos` =
  `EsperasDeLaApp.ContinuarLaSesionAsync`, que toca «Continuar trabajando» (renueva la inactividad, como el usuario) y
  espera a que se vaya. `Actuador.PrepararAsync` lo prueba antes del primer intento de cada acción (tipear no exige
  "recibe", y el clic en el campo le llegaría al aviso) y cada vez que el elemento sale tapado, hasta tres veces por
  acción. Si la sesión vence por su duración máxima, «Continuar» no la extiende: el aviso vuelve, la acción falla tapada
  y la tanda maneja el vencimiento como siempre. El login automático, el grabador y los tests no lo cierran
  (`CerrarAvisos` null). No cerrarlo con Escape ni sacándolo del DOM: la app no se entera y vuelve a mostrarlo.

- **El WASM no responde mientras AutoMapper valida la configuración.** Blazor WASM corre en el único hilo de la
  página: «automapper opciones y perfiles» tarda ~18 s y el «sellado» que sigue lo bloqueó más de un minuto (corrida
  20261202-155101). Mientras tanto un `Runtime.evaluate` no contesta y `CanalCdp` corta a los 60 s con «Runtime.evaluate
  no respondió en 60 s», aunque la app esté sana. `Actuador.EsperarAsync` toma ese `TimeoutException` como «todavía
  no» y sigue hasta el timeout de la espera (`arranqueTimeoutMs` en el arranque y el espacio de trabajo); si vence con
  la página ocupada, falla diciendo eso. No subir el timeout de `CanalCdp`: también cubre comandos que sí deben fallar
  rápido. La lentitud del arranque se mide en la consola del registro (líneas `[Acceso reloj ...]`).

- **Pestañas en segundo plano no dibujan** en el browser sin ventana: `requestAnimationFrame` no llega y "quieto" se
  colgaba. Por eso una ventana por pestaña y el respaldo por tiempo en `motor.js`.
- **Matar el proceso principal de Edge no mata a sus hijos**: renderers y GPU quedan vivos. Siempre
  `Kill(entireProcessTree)` del proceso propio. **Nunca matar `msedge.exe` por nombre**: el desarrollador tiene su Edge.
- **Un browser que hereda los handles de su padre deja colgado a quien lee la salida del padre** (pasó con la suite de
  pruebas: un Edge huérfano mantenía abierta la salida de dotnet test). El browser se crea suspendido, hereda sólo los
  extremos del pipe (PROC_THREAD_ATTRIBUTE_HANDLE_LIST) y entra en un job con KILL_ON_JOB_CLOSE antes de correr: si
  DevTools muere, Windows cierra su browser de pruebas. El front no entra en el job.
- **Edge con ventana muestra "Estás usando una marca de línea de comandos no admitida"** por `--host-resolver-rules`:
  la ventana de login y grabación lleva `--test-type`, la marca de las ventanas de automatización.
- **Edge se relanza si hereda una capa de compatibilidad** (`__COMPAT_LAYER`, que Windows le puede poner a DevTools): el
  proceso original termina con código 0 y sigue otro, sin el pipe y con el perfil tomado. Se evita con
  `--edge-skip-compat-layer-relaunch` (`LanzadorDeNavegador.SinRelanzarse`; prueba
  `ConCapaDeCompatibilidadArrancaIgualPorPipe`). Se veía en Instalación como «No arrancó: Process was not started by this
  object…»: ese texto era `ExitCode` sobre un `Process.GetProcessById` sin handle, y tapaba la falla real. Por eso
  `ProcesoConPipe` toma el `SafeHandle` antes de dejar correr al browser.
- **`ProtectedData` viene con .NET 10 para Windows**: referenciar el paquete da NU1510.
- **`Storage.setCookies` rechaza campos que `getCookies` informa** (`size`, `session`): `NavegadorDePruebas.Limpiar`.
- Los iconos del panel lateral llevan `class="ico-bi"` (silueta rellena de Bootstrap Icons): el ícono es `IconosSvg.Robot`.
- La vista de pendientes `OperacionesComerciales.ItemsTramitePendienteVW` **no existe en la base `Algoritmo` de una
  máquina y sí en `AlgoritmoDev`**: si `buscar` de pendientes falla, mirar `baseLocal.base` de `pruebas.json`.
- **sqlcmd por un pipe no respeta `-f 65001` en la salida** (sqlcmd 15): escribe en la página OEM de la consola, así que la «á»
  llega como `0xA0` y, leída en UTF-8, queda «�». Un `sqlContiene` con acentos fallaba con la base correcta (f2-3b de
  USER198207, «Fertilizantes Básicos»). `Corrida/BaseLocal.cs` usa `-o` a un archivo temporal, que sí sale en UTF-8, y
  suma lo que llegue por los pipes (errores de login). **No volver a leer la salida sólo de `StandardOutput`.**

## 7 · Verificado y sin verificar

**Verificado** (53 pruebas en `AlgoritmoDevTools.Tools.PruebasUI.Test`, contra el Edge 158 instalado): pipe sin puerto,
salida bloqueada, pantalla fija, agente sin Headless, clic de verdad (`isTrusted`), selectores estrictos, deshabilitado,
tapado, inerte, oculto, espera de lo que aparece tarde, tipeo con teclas, etiqueta flotante, sólo lectura, `dentroDe` +
`tiene`, verificar que reintenta y vence, screencast; lenguaje (plantillas, validación de caminos y casos, intérprete de
punta a punta, `hasta`, registro); plan y efectos por ítem; búsqueda de casos; historial y exportación; sesión cifrada;
grabador (combo como un `elegir`, contraseña que no sale) y guardado; el repo de pruebas valida entero.

**Sin verificar contra SoftCereal** (hace falta Tye y la UI arriba): el `elegir` en un `AlgComboBox` real 20 veces en los
tres estados del panel, la restauración de `__Host-SoftCereal` sobre `http://localhost`, el login, la grabación con
ventana, los 8 casos de `Base\` migrados y su comparación con `_pruebas-ui`, el panel separado y la pantalla en sí.

## 8 · Deuda conocida

| Qué | Por qué no se hizo |
|---|---|
| Snapshot del DOM navegable en el registro | Fuera de alcance; el registro tiene capturas |
| Descargas en paralelo | `Browser.setDownloadBehavior` es por contexto: dos casos en paralelo del mismo contexto comparten carpeta |
| El buscar de cuentas no filtra habilitadas | `Directorio.Cuenta` no tiene una columna de estado conocida |
| Servidor MCP | Hecho en § 9g (sin compilar ni probar al 04/12) |
| Switch en la pantalla para el puerto de depuración | Por ahora alcanza con `navegador.puertoDeDepuracion` en `pruebas.json` (§ 3). La idea es que el switch valga solo para la sesión de DevTools, que arranque apagado, que pise el json sin guardarse, que muestre un cartel con el puerto mientras está prendido y que se aplique en la próxima tanda. Así nadie se olvida el `true` prendido ni lo commitea |

## 9 · Al cambiar algo

- Un paso o una acción nativa nueva: el intérprete, `CatalogoDeCaminos.Acciones` o `AccionesNativas`, el esquema
  `camino.schema.json` del repo de pruebas y este documento. Si cambia el lenguaje de forma incompatible, subir
  `CatalogoDeCaminos.MotorActual`.
- Una tabla nueva en SQLite: `RepositorioDePruebas` (con `CREATE TABLE IF NOT EXISTS`).

Este documento se actualiza cuando cambie el lenguaje, el motor, la sesión o el formato del historial.

## 9b · Caminos borrador

La skill `caso-prueba` arma el camino de una pantalla que no tiene, leyendo su código en el repo de la UI. Sale con
`"borrador": true` (`Camino.Borrador`): el árbol de casos lo marca "camino borrador" y la skill sólo le arma casos que no
graban. Se corre tramo por tramo desde DevTools y, cuando anda, se le saca la marca.

**Correr por tramos.** Al elegir un caso cuyo camino tiene marcas `hasta`, la pantalla muestra *Tramos del camino*: uno
por marca, en el orden en que aparecen (`Camino.TramosEnOrden`, que junta también los de los bloques), más "hasta el
final" (el caso entero), cada uno con su play. El play corre el caso hasta esa marca **sin tocar el
archivo del caso**: `OpcionesDeCorrida.Tramo` (`TramoPedido`) llega a `Plan.Armar`, que usa `Caso.ConHasta`. Graba si
hay una marca `graba` antes de ese tramo o, en un camino sin marcas, si el tramo no está en `tramosQueNoGraban` (o es el
caso entero), y entonces pide confirmación (`Plan.Paso.Graba`, `ZonaQueGraba.PuedeGrabar`; ver § 9c).

- **Aprobado**: alguna corrida hasta ese tramo dio OK con la `HuellaTramo` actual (`TramoDelCaso.Aprobacion`). **Una
  falla posterior no le saca la aprobación**: pasaba que una corrida que no llegaba ni a abrir la app («Esperar el
  espacio de trabajo») anotaba la falla en el primer tramo, lo dejaba como fallado y deshabilitaba los siguientes hasta
  la próxima corrida buena. Ahora se ve «aprobado el X · después falló el Y en «paso»» en amarillo
  (`TramoDelCaso.FalloDespues`, con `Ultimo` = la última corrida, dé lo que dé). Sólo la pierde si cambian sus pasos. `Versiones.HuellaDelTramo`
  toma los pasos de arriba del camino hasta la marca y los bloques que usan: corregir un paso de un tramo posterior no
  desaprueba los anteriores; corregir uno anterior sí (estado "cambiaron sus pasos"). Si la marca no está arriba del
  todo (dentro de un `si` o de un bloque) la huella es la del camino entero.
- **Habilitado**: el primero siempre; cada uno de los demás cuando el anterior está aprobado
  (`ServicioDePruebas.TramosDelCaso`, `Services/ServicioDePruebas.Tramos.cs`).
- **Una pasada aprueba todo lo que atraviesa**: el intérprete anota en `EjecucionDeCaso.TramosPasados` cada marca
  `hasta` que pasa sin parar, y `ServicioDePruebas.ResultadosDeTramos` deja en la tabla `TRAMOS` (una fila por corrida,
  caso y tramo; `""` = el caso entero) OK en cada una, el resultado de la corrida en su propio `hasta` y, si falló, la
  falla en el primer tramo que no llegó a pasar. Los de más adelante quedan como estaban.
- **Correr todos los tramos** es eso: una sola pasada hasta el final (o, a elección en la confirmación, hasta el último
  tramo del principio que no graba). Aprueba lo mismo que correrlos uno tras otro y no depende de una pestaña que quedó de
  antes. **No** volver a encadenar N corridas para esto: arrancar el WASM N veces no aporta nada.
- **El tramo siguiente sigue en la misma pestaña.** Un tramo corrido solo (una tanda de un caso, no aislada) que llega a
  su marca deja la pestaña parada ahí (`ServicioDePruebas.Retenido`, `TramoRetenido` en `ServicioDePruebas.Tramos.cs`):
  no la cierra el trabajador ni la reusa otro caso, y el panel en vivo la sigue mostrando. El play de un tramo posterior
  pide `TramoPedido.Desde` con esa marca (`DesdeDondeSigue`) y el intérprete, con `EjecucionDeCaso.Desde`, **salta** los
  pasos hasta la marca (sin abrir la app ni pasar por la principal) y sigue desde ahí; las marcas que salta cuentan como
  pasadas, así la falla queda en el tramo correcto. `{corrida}` se resuelve con la corrida del tramo que dejó la pestaña
  (`CorridaDelAmbito`): lo que se tipeó y lo que se verifica coinciden. La pantalla avisa «La pestaña quedó en «X»» con
  un enlace para cerrarla.
  - Sólo se sigue si: es el mismo caso, el tramo pedido está después de la marca, la huella de la marca no cambió (no se
    corrigió un paso de arriba), la pestaña y el browser siguen vivos, y la marca se alcanza por los pasos del camino o
    por `usar` (`Interprete.SePuedeSeguirDesde`). **Una marca dentro de un `si` o un `repetir` no se puede saltar**: para
    saber si se entra o cuántas veces habría que mirar la pantalla. Si no se cumple, la tanda corre desde el principio y
    lo dice en sus avisos.
  - Cualquier otra tanda, Detener o cerrar el browser cierran la pestaña retenida. «Correr todos los tramos» empieza
    siempre de cero. Si la sesión venció a mitad, el reintento corre desde el principio.
  - Trampa: lo que hagas a mano en la pestaña entre un tramo y el siguiente (con el control del panel) cambia el punto
    de partida del siguiente. Para validar de punta a punta, «Correr todos» o cerrar la pestaña antes.
- `RESULTADOS` también guarda `Hasta` y `HuellaTramo` (columnas agregadas con `ALTER TABLE` si faltan), para el
  historial. Al abrir la base, las filas de `RESULTADOS` con `HuellaTramo` que no tienen su fila en `TRAMOS` se copian
  ahí (`INSERT OR IGNORE`, en `RepositorioDePruebas`): pasó con corridas hechas por un DevTools que ya anotaba el tramo
  en `RESULTADOS` pero todavía no escribía `TRAMOS`, y sus tramos aprobados aparecían sin correr. Las corridas sin
  `HuellaTramo` (anteriores a correr por tramos) no aprueban ningún tramo.
- Al pedir un tramo (su play, o «Correr todos» › Todos / Hasta) la pantalla se queda en la lista de tramos (lo del
  browser se ve en el panel en vivo) y **los que se vuelven a correr pierden su estado anterior**: van del siguiente a
  la marca desde la que sigue (o del primero) hasta el pedido (`EnLaTanda` en `PruebasUIPagina.razor.cs`). El que
  corre muestra la rueda en lugar del play y «arrancando» o «corriendo · <paso>»; los que ya pasó en esta corrida,
  «pasó»; los que esperan, la columna en blanco. La rueda baja de tramo con `CasoEnCurso.TramosPasados`, que el
  servicio copia de la ejecución en cada paso. Mientras la tanda arranca (todavía sin `TandaEnCurso`) lo sostiene
  `_tramosPedidos`. Al terminar se releen los estados de la base.
- Un caso con tramos se corre sólo desde la lista de tramos (`PorTramos` en `PruebasUIPagina.razor.cs`): ahí no se
  muestran Correr, Ver el plan, Sólo repetibles ni Paralelo, que son de las tandas de varios casos (una carpeta, la
  regresión) o de un caso sin marcas `hasta`. Quedan Lento y Aislado, que también usan los tramos. Una corrida del
  caso con su `hasta` de archivo (desde una carpeta o la regresión) también cuenta para ese tramo.
- **«Correr lo repetible»**, al lado de «Correr todos los tramos», reemplaza al tilde «Sólo repetibles» para un caso
  con tramos: aparece si el camino tiene alguna marca `graba` (`ServicioDePruebas.PrimeraMarcaDelCaso` →
  `ZonaQueGraba.PrimeraMarca(camino, catalogo, null)`) y corre el caso entero desde el principio con
  `OpcionesDeCorrida.SoloRepetibles` (`CorrerLoRepetible` → `CorrerTramo(último, seguir: false, soloRepetibles: true)`):
  frena bien en la primera marca, sin grabar y sin confirmación, y aprueba las marcas `hasta` que pasó (§ 9c).
- **Elegir una carpeta entera** (una UF, `Base`, un item de `_items`) en el buscador de la solapa Casos:
  - En el árbol, la flecha (`.pruebas-flecha`) abre o cierra la carpeta, y el nombre la elige para correrla. Antes el
    nombre también abría y cerraba, y una carpeta no se podía elegir.
  - Filtrando (`NodosVisibles`), la lista es plana: entran los casos cuyo nombre o ruta coinciden y las carpetas cuyo
    nombre coincide. Las carpetas se muestran con su ruta (`_items\USER198207`) y sin flecha. Escribir `USER198207`
    muestra su carpeta, para correr el item entero, además de sus casos.
- **Descripción breve y completa, y el documento de la carpeta** (`Corrida/DocumentosDeCasos.cs`):
  - La `descripcion` del caso es **Markdown dentro del string del JSON** (los saltos de línea van como `\n`). Su
    primer párrafo es una oración de hasta 160 caracteres; después vienen secciones `##` con el detalle.
  - Al lado del nombre va la breve (`DocumentosDeCasos.Breve`): el primer párrafo, en una línea y sin `#`, `**`, `__`,
    `` ` `` ni `>`. Si pasa de 160 caracteres, se muestra su primera oración o el principio cortado en una palabra.
  - El ícono de renglones (`IconosSvg.Descripcion`, filter-square, `.boton-descripcion`), al final de la breve, abre
    el lector con la `descripcion` entera, con formato. Aparece sólo si hay más
    que la breve (`HayDescripcionCompleta` → `DocumentosDeCasos.HayMasQueLaBreve`): otro párrafo, o un primer párrafo
    que la breve corta.
  - Con una carpeta elegida, el mismo ícono va al lado del nombre y abre su `COBERTURA.md` o, si no tiene, su `README.md`
    (`NodoDeCasos.Documento`, `DocumentosDeCasos.DeLaCarpeta`).
  - Debajo de la carpeta elegida, un desplegable (`<details class="casos-de-la-carpeta">`, cerrado de entrada) lista los
    casos que corre: los suyos y los de sus subcarpetas (`CasosDeLaCarpeta`: casos con la carpeta entre sus
    `Ancestros`), con la subcarpeta si no están directamente en ella (`SubcarpetaDelCaso`). Con «Sólo repetibles»
    marcado lista sólo los que corren así (`NodoDeCasos.Repetible`, `ZonaQueGraba.CorreConSoloRepetibles`: con marcas
    `graba` en su camino, todos; sin marcas, los marcados `repetible`), que son exactamente los que corre: `CorrerAsync`
    arma la tanda con `Planear`, que filtra con lo mismo. Si no queda ninguno, lo dice en lugar del desplegable.
  - **Cada caso de la lista tiene un tilde que decide si corre con la carpeta.** Por ejemplo, se destildan los que ya se
    corrieron solos. Los destildados (`_excluidos`, por archivo) quedan afuera de *Correr* y de *Ver el plan*: la página
    pasa los de la carpeta elegida en `OpcionesDeCorrida.Excluidos` (`ExcluidosDeLaCarpeta`), `Planear` los saca después
    de filtrar los repetibles, y el pedido de la tanda en el historial los nombra («· sin f1, f1-2»).
    - El renglón «Todos» los tilda a todos o, si ya lo están, los destilda.
    - El resumen del desplegable dice cuántos corren y cuántos quedan afuera.
    - Con todos destildados, *Correr* queda deshabilitado (`NadaTildado`).
    - Los tildes se recuerdan mientras la página está abierta, aunque se elija otra cosa y se vuelva.
    - Con un caso o con la regresión (`todos`) no hay lista y no se excluye nada. Cada uno lleva su breve, el
    mismo ícono que abre la descripción entera, si graba o es repetible y, si no valida, «no se puede correr» con el
    problema en el tooltip. El nombre elige el caso, igual que en el árbol (`Elegir`).
  - El lector (`_lectura`, `.lector` en `app.css`) es una superposición. Convierte el Markdown con Markdig
    (`UseAdvancedExtensions`, tablas incluidas) **con `DisableHtml`**, porque el texto lo escribe cualquiera y se
    muestra dentro de DevTools. Se cierra con Esc, con ✕ o con un clic afuera. Con un `.md` de carpeta, el ícono
    `IconosSvg.ArchivoMd` lo abre en el programa asociado a `.md`.
  - **Los enlaces del Markdown no navegan** (`@onclick:preventDefault` en el contenido): uno relativo, por ejemplo a
    un `.sql` de la carpeta, sacaría al WebView de la página de DevTools.
  - Una primera versión ponía el detalle en un `<caso>.md` al lado del JSON. Se descartó: la descripción vive en el
    JSON. La skill `/caso-prueba` escribe la `descripcion` en Markdown. Cambiarla deja la skill instalada
    desactualizada; se actualiza con «Actualizar la skill».
- Los tramos se suponen consecutivos (cada uno contiene al anterior). Un camino con marcas en ramas de un `si` las
  muestra igual en orden de aparición: ahí "se habilita cuando el anterior pasa" puede no tener sentido.

## 9c · La zona que graba: marcas `graba` y «Sólo repetibles»

**El problema.** El `hasta` de un caso dice dónde termina la prueba, pero no dónde se vuelve irreversible. Antes eso
salía de dos cosas cargadas a mano: `repetible` en el caso y `tramosQueNoGraban` en el camino. Ninguna sabe que grabar
puede depender de los datos: en `ServicioFleteACobrarProducto`, el tramo `item-form` graba sólo si la imputación no
existe (el `si` que da de alta la cabecera); si existe, no graba. La marca **no reemplaza al `hasta`**: los dos conviven,
y el caso termina en lo que llegue primero.

**La marca.** `{ "graba": "da de alta la cabecera" }` va en el camino **justo antes de la acción que graba**, dentro del
`si` cuando sólo graba esa rama. Es un punto de no retorno: lo de arriba es repetible. El texto es obligatorio
(`CatalogoDeCaminos.Validar`), porque es lo que se muestra al frenar.

**Al correr** (`Interprete`, `EjecucionDeCaso.FrenarAntesDeGrabar`):
- Con «Sólo repetibles» tildado, el caso termina **bien** en la primera marca que encuentra (`FrenoAntesDeGrabar`): OK
  con el motivo «Frenó antes de grabar: …», en gris en la corrida en vivo. Corre lo repetible de cada caso hasta su
  `hasta`, sin grabar.
- Sin tildar, las marcas no hacen nada: corre todo, también lo que graba, con la confirmación de siempre.
- Como se evalúa al correr, respeta los `si`: con la imputación ya creada, un caso hasta `item-form` llega entero sin
  grabar.
- Siguiendo desde una marca (tramos), las marcas de arriba de la de partida se saltean con lo demás.
- Un caso con tramos no muestra el tilde: tiene el botón «Correr lo repetible» en la lista de tramos (§ 9b).

**Sin correr** (`Lenguaje/ZonaQueGraba.cs`), para la confirmación, el plan, los tramos y la lista de casos:
- `PrimeraMarca(camino, catalogo, hasta)`: la primera marca antes de ese `hasta`, recorriendo en el orden del archivo y
  entrando a **los dos lados** de cada `si`, a los `repetir` y a los bloques. No sabe qué rama va a tomar la pantalla, así
  que puede decir que graba de más, nunca de menos. Ejemplo: el tramo `confirmar-borrado` figura "graba" porque la marca
  de la cabecera está antes, aunque al borrar la cabecera ya existe.
- `PuedeGrabar`: con marcas en el camino lo dicen ellas y **se ignoran** `repetible` y `tramosQueNoGraban`; sin marcas,
  lo de antes (no `repetible`, o un tramo fuera de `tramosQueNoGraban`).
- `CorreConSoloRepetibles`: con marcas o con un `sql` que no es `idempotente` (§ 9e), el caso corre siempre (frena en la primera); si no, sólo si es `repetible`.
  Lo usan `Planear` y la lista de casos de la carpeta, así coinciden.
- `Plan.Armar(..., soloRepetibles: true)` deja `Graba` en falso para todos: ninguno pide confirmación.

**Tramos y huella.**
- Un caso que frenó en una marca aprueba sólo las marcas `hasta` que pasó, no su propio `hasta`, al que no llegó
  (`ResultadosDeTramos(..., frenoAntesDeGrabar)`).
- `Versiones.HuellaDelTramo` saca las marcas `graba` antes de calcular la huella: poner o mover una marca no desaprueba
  los tramos ya aprobados.

**Pantalla.** El árbol, el detalle y la lista de la carpeta dicen «repetible», «graba: …» o, con «Sólo repetibles»,
«frena antes de grabar (…)» (`DescribirGrabacion`, `NodoDeCasos.MarcaGraba`).

**Caminos sin marcas** siguen como antes. Al ponerle marcas a uno, sacarle `tramosQueNoGraban`, que deja de usarse.
`ServicioFleteACobrarProducto` tiene tres: alta de la cabecera, borrar el ítem y grabar el ítem.

**No hacer:**
- No poner la marca después de la acción que graba: frenaría tarde.
- No ponerla antes de un paso que sólo abre o completa un diálogo: frenaría antes de probar lo que no graba.

## 9d · Defectos: registrarlos desde la falla y rodearlos

**Por qué.** Una prueba que tropieza con un defecto que no es del item (del framework, de otro desarrollo) falla siempre
en el mismo paso hasta que lo corrijan, y lo que viene después no se prueba. Ejemplo real (USER198207, caso
`f2-1-imputacion-glifosato-todos-null`): el combo Tipo Flete de `ServicioFleteACobrarProducto` muestra la opción
«<Todos>» en blanco, y el paso «Elegir el Tipo Flete» falla con
`El combo {…} no tiene la opción «<Todos>». Muestra:  | Corto | Largo.`

**Registrar desde la falla.** Una fila en FALLO de En vivo o de Historial y fallas tiene «Registrar defecto»
(`PruebasUIPagina.RegistrarDefectoDe`). Abre un formulario ya cargado por `ServicioDePruebas.ProponerDefecto` →
`RegistroDeDefectos.Proponer`:
- carpeta: la del camino del caso, `Caminos\<Dominio>\<UF>` → `Frontend\<Dominio>\<UF>` (sin camino,
  `Frontend\Infraestructura`); se cambia a mano, también a `Backend\...`;
- estado `reproducido` con la fecha, la corrida y el caso;
- **se detecta por**: `TextoQueLoDelata(motivo)`, la primera oración sin los selectores `{…}`, el fragmento más largo.
  Para el ejemplo da `no tiene la opción «<Todos>»`. Si se edita y ya no está en el motivo, el formulario lo avisa;
- síntoma (el motivo), cómo se reproduce (caso, carpeta, paso, corrida) y encontrado en (item y fecha).

El título es obligatorio. `RegistroDeDefectos.Escribir` toma el próximo número **al guardar** (no el que mostraba el
formulario), escribe `Defectos\<carpeta>\DI-nnn-<tema>.md` con la plantilla de `Defectos\README.md` (`FileMode.CreateNew`:
no pisa) y deja vacíos origen, alcance, propuesta y los textos para Facundo Piriz y el TP. Rechaza una carpeta fuera de
`Defectos\Frontend` o `Defectos\Backend`. Lo que ya corrió queda como corrió: la fila no pasa a DEFECTO, pero dice el número.

**DEFECTO en lugar de FALLO** (`ServicioDePruebas.Terminar`). Una falla cuenta como **DEFECTO** si `Alertas.Detectar`
encuentra un defecto registrado y abierto (`Alerta.Abierta`: el estado no empieza con "corregido") o si el caso es el de
regresión (`defectoConocido`) de uno abierto. Se anota así en `RESULTADOS`, se cuenta aparte («N por defectos
conocidos») y va en amarillo. Al pasar el defecto a `corregido`, la misma falla vuelve a ser FALLO. Exportado a
`historial.jsonl` sigue siendo "FALLÓ", como en `_pruebas-ui`.

**Rodearlo para que el caso siga.** El paso que falla lleva `siDefecto`, con un rodeo por número de defecto:

```json
{ "paso": "Elegir el Tipo Flete", "elegir": { ... }, "valor": "{tipoFlete}",
  "siDefecto": { "DI-020": { "posicion": 1 } } }
```

- El paso corre como siempre. Sólo si falla, y el defecto está registrado, abierto y la falla lo delata
  (`Defecto.Delata`: contiene uno de sus textos; uno sin textos delata cualquier falla), el caso sigue por el rodeo
  (`Interprete.RodeoPara`).
- Un **objeto** cambia claves del mismo paso y lo vuelve a hacer (en el ejemplo, elegir la primera opción, la que sale en
  blanco). Una **lista** son pasos que lo reemplazan.
- Si el rodeo anda, el caso termina OK con «Siguió por el rodeo de DI-020 en «Elegir el Tipo Flete»» en el motivo. Si
  después falla otra cosa, la alerta dice que usó el rodeo.
- Con el defecto corregido (o sin registrar) el rodeo no corre y la falla queda: así se ve si la corrección anduvo. Un
  caso de regresión que pasa por el rodeo de su propio defecto no dispara «YA NO SE REPRODUCE».
- El rodeo carga los defectos por caso (`EjecucionDeCaso.Defectos`): uno registrado a mitad de la tanda vale para los
  casos que siguen.
- `elegir` con `posicion` cierra la lista si quedó abierta por el intento anterior (con un clic en el combo, no con
  Escape, que cerraría también el diálogo) y la vuelve a abrir entera.

**Crear el rodeo desde la falla.** Una fila en FALLO o DEFECTO de En vivo o de Historial y fallas tiene «Crear rodeo»
(`PruebasUIPagina.CrearRodeoDe`). El formulario sale de `ServicioDePruebas.ProponerRodeo`:
- **El paso**: la última entrada con resultado "falla" del `registro.json` del caso (`RegistroDePasos.Leer`), con su
  nombre, su acción (`Tipo`) y su selector ya resuelto. Si lo que falló fue el rodeo mismo, el registro lo nombra
  «Paso (rodeo de DI-nnn)»; `RodeosDeDefectos.NombreDelPaso` le saca eso.
- `RodeosDeDefectos.Buscar` lo ubica en el camino y en los bloques que usa (`usar`, los dos lados de cada `si`, sin
  entrar a los rodeos): la misma acción bajo el último `paso` anunciado con ese nombre (un `{dato}` del nombre vale
  cualquier texto, como lo resolvió el intérprete). Con más de uno, se queda con los de igual selector (un texto con
  `{dato}` vale cualquier valor). Si siguen siendo varios, el formulario los lista para elegir; si no hay ninguno lo
  dice (el camino cambió después de la corrida, o el paso es de una acción nativa).
- **El defecto**: los abiertos, con el que delata el motivo ya elegido. Si se elige uno que no lo delata, avisa que con
  esta falla el rodeo no correría.
- **El rodeo**: `RodeosDeDefectos.Propuesta`. Para `elegir` con «no tiene la opción» propone `{ "posicion": 1 }`; para
  `clic`/`dobleClic` con «otro elemento recibe», `{ "forzar": true }`; si no, `[]` (saltear el paso). Hay botones con
  los rodeos típicos (`RodeosTipicos`) y el texto se puede editar.

Al guardar, `ServicioDePruebas.CrearRodeo` → `RodeosDeDefectos.Escribir` inserta `"siDefecto": { "DI-nnn": … }` justo
antes de la llave que cierra el paso, en la misma línea. Si el paso ya rodea otro defecto, inserta sólo la clave nueva
dentro de ese `siDefecto`. El resto del archivo queda byte por byte: comentarios, formato y BOM. La llave la encuentra
`CierreDelObjeto` con un `Utf8JsonReader` que sigue la ruta del paso (`pasos, 1, pasos, 0`). Rechaza un número que no
sea `DI-nnn`, un rodeo que no sea objeto ni lista y un defecto que el paso ya rodea (eso se cambia a mano). Después
vuelve a cargar los caminos: si el archivo quedó con un error que antes no tenía, lo restaura con los bytes de antes y
muestra el error. Vale desde la próxima corrida, y la huella no cambia: los tramos siguen aprobados.

**Validación** (`CatalogoDeCaminos.ValidarRodeos`): `siDefecto` sólo junto a un paso que hace algo en la pantalla (no en
`si`, `repetir`, `usar`, `hasta` ni `graba`); claves `DI-nnn`; un objeto no trae `paso`, `siDefecto` ni otra acción; una
lista no lleva marcas `hasta` ni `graba` (tampoco adentro de un `si` o un `repetir`). El rodeo corre sólo si el paso falla,
así que ni los tramos ni `ZonaQueGraba` lo ven.

**Huella.** `Versiones.HuellaDelTramo` saca los `siDefecto` como saca las marcas `graba`: agregar un rodeo no desaprueba
los tramos ya aprobados.

**No hacer:**
- No rodear un defecto del propio item: se arregla en el item.
- No dejar un rodeo sin texto que lo delate en el defecto si el paso puede fallar por otra cosa: con un defecto sin
  textos, cualquier falla del paso lo usa.
- No poner en el rodeo algo que grabe: no tiene marcas, así que «Sólo repetibles» no frenaría ahí.
- No reescribir el camino con `JsonNode.ToJsonString` para agregar el rodeo: se pierden los comentarios y el formato.
- No ubicar el paso por el número `N` del registro: cuenta los pasos que corrieron (con `si`, `repetir` y bloques), no la
  posición en el archivo.

**Sin verificar contra SoftCereal:** que elegir la opción en blanco del combo Tipo Flete grabe `null` como «<Todos>».

## 9e · SQL del incidente en los tramos

**El problema.** Las US y los BUG dejan en `.planes\<NRO> - <Título>\` los SQL que hacen falta para probar: permisos,
seeds, configuración. Se corrían a mano antes de probar y nada los ligaba con los casos. Ahora el caso los nombra, cada
uno atado a un tramo, y PruebasUI los corre cuando la corrida llega a ese tramo.

**Forma** (raíz del caso, `Corrida/SqlDeTramo.cs`, `Caso.Sql`):

```json
"sql": [
  { "tramo": "inicio", "archivo": "permiso-suadmin-imputacion-fletes-a-cobrar-por-producto.sql", "idempotente": true },
  { "tramo": "Confirmar la factura", "archivo": "verificar-pendientes.sql", "contiene": ["PENDIENTE"] }
]
```

- `tramo`: `inicio` (antes de abrir la app) o el nombre de una marca `hasta` del camino o de sus bloques. El SQL corre
  **antes de los pasos de ese tramo**: justo después de pasar la marca anterior en `Camino.TramosEnOrden`, o al empezar si
  es el primero.
- `archivo`: nombre del `.sql` o ruta relativa. `contiene` / `noContiene` como en el paso `sql`.
- `idempotente` (opcional, `SqlDeTramo.Idempotente`): `true` si correrlo de nuevo deja la base igual y no toca lo que la
  prueba controla, como el permiso de SUADMIN para un punto de menú nuevo. No cuenta como que graba (ver abajo).
- Varias entradas del mismo tramo corren en el orden de la lista; al empezar, las de `inicio` van primero.

**Dónde se busca** (`Lenguaje/ArchivoSql.Resolver`), en este orden: la carpeta del caso, sus carpetas de arriba hasta
la del item inclusive (`ArchivoSql.CarpetasDeArriba`: `_items\USER198207\Fase2\` → `_items\USER198207\`, gana la más
cercana; fuera de una carpeta de item no sube), la del camino y la del incidente con subcarpetas. Un nombre con carpeta (`seeds\x.sql`) se toma tal cual; uno suelto se busca en todas las
subcarpetas del incidente, y si aparece dos veces es un error que nombra las dos rutas. El mismo resolvedor lo usa el
paso `sql` de los caminos, así un `.sql` del incidente anda igual en el caso y en el camino.

**El incidente** (`Corrida/IncidenteDelCaso.cs`): el de la carpeta del caso (`Casos\_items\USER198207\`, por
`Caso.ItemDe`); fuera de una, los de `items`. Para cada número, todas las carpetas `<planes>\<NRO> - *`: hoy
`BUG197187` y `USER189518` tienen dos. La carpeta de planes sale de `planes` en `pruebas.json` (por defecto
`..\.planes`, `ConfiguracionDePruebas.CarpetaDePlanes`). Va aparte de `repos` para que `Versiones.DeLosRepos` no anote
el estado git de `.planes` en cada resultado.

**Antes de abrir la app** (`ValidadorDeCaso.ValidarSql`, con el mismo mensaje que los datos mal puestos):
- el tramo es `inicio` o está en el camino; si no, el error lista los válidos, `inicio` incluido;
- la marca que abre el tramo se pasa sin mirar la pantalla (`Interprete.SePuedeSeguirDesde`: no está en un `si` ni en
  un `repetir`), porque si no, no se sabe si ni cuántas veces corre;
- el archivo se encuentra una sola vez y no es un `*.Autorizacion.*.deploy.sql`: esos los publica «Update
  database» de Seguridad comparando el build con la base, y correrlos aparte puede pisar esa publicación.

**Al correr** (`Interprete`):
- `SqlAlEmpezarAsync` corre los de `inicio` y los del primer tramo **antes de abrir la app** (o de preparar la pestaña
  para el caso siguiente). `CorrerAsync` los corre si nadie lo hizo antes (`EjecucionDeCaso.SqlAlEmpezarCorrido`).
- Al pasar cada marca `hasta` que no es la pedida, corren los del tramo siguiente (`SqlDeTramo.AntesDe`). Pasada la
  marca del `hasta` del caso no corre nada: el caso ya terminó.
- Siguiendo desde una marca, los de los tramos ya pasados no corren; los del tramo que sigue a la marca, sí.
- Cada uno es un paso propio del registro: tipo `sql`, nombre `SQL antes de «<tramo>»: <archivo>`. Deja
  `sql-<nombre>.txt` en la carpeta del resultado. Si `sqlcmd` falla o un `contiene` no aparece, el caso falla en ese paso
  con el texto de la salida.
- Corren **cada vez** que se llega al tramo: no se recuerda qué corrió. Los scripts tienen que poder correrse más de una
  vez (`IF NOT EXISTS`, `MERGE`).

**Cuenta como que graba.** Un SQL de preparación modifica la base igual que un alta, salvo los marcados `idempotente`
(`SqlDeTramo.Graba` es `!Idempotente`):
- `ZonaQueGraba.PuedeGrabar(..., sql)` da true si la corrida alcanza alguno que graba (`SqlDeTramo.Alcanzadas`: los de
  `inicio` y los de los tramos hasta el `hasta`, inclusive), aunque el caso sea `repetible` o el camino no tenga marcas.
  Los `idempotente` no cuentan: un caso `repetible` con sólo esos no pide confirmación.
- `Plan.Paso.Sql` trae los que van a correr, idempotentes incluidos; la confirmación de la pantalla los lista uno por uno
  con su tramo, para que un borrado nombrado por error se vea antes de correr nada.
- Con «Sólo repetibles» el caso corre siempre que tenga un SQL que graba (`CorreConSoloRepetibles(..., sql)`) y frena
  antes de ese con «Frenó antes de grabar: corre <archivo>»; los `idempotente` de antes corren. Si el que graba es de
  `inicio`, termina bien sin abrir la app. Con sólo idempotentes, el caso corre o no por lo de siempre (`repetible` o
  marcas) y los idempotentes corren con él.
- `Efectos.De` lo deja correr solo, idempotente o no: el SQL toca datos que el camino no declara.
- **No marcar `idempotente`** un SQL que da de alta, borra o consume datos aunque tenga `IF NOT EXISTS`: la marca saca
  el SQL de la confirmación de grabar y lo corre con «Sólo repetibles». Es para permisos y configuración.

**No hace:**
- No lee el `(plan).md` ni corre SQL que el caso no nombra: en la carpeta del incidente conviven preparación,
  diagnóstico, verificación y borrado, y sólo quien arma el caso sabe cuáles hacen falta y cuándo.
- No tiene tramo `fin`: para controlar lo que grabó está `esperado`, o un SQL en el tramo siguiente.
- No deshace lo que hizo el SQL ni corre contra otra base que `baseLocal`.
- Un permiso cambiado a mitad del camino no se ve en una sesión de la app ya abierta: los permisos van en `inicio`.

La skill `caso-prueba` propone los `sql` cuando la carpeta del item tiene SQL de preparación, y no los agrega sin
confirmar. La excepción es el permiso de SUADMIN para un punto de menú nuevo del item: lo agrega siempre, en `inicio`,
primero y con `"idempotente": true`.

**Tests:** `IncidenteDelCasoTest` y `SqlDelIncidenteTest` (resolvedor, lectura, `AntesDe`, `Alcanzadas`, validación,
`ZonaQueGraba` y el plan). La ejecución en el intérprete no tiene test propio: necesita `sqlcmd` y la base.

## 9f · Casos por fase y grilla agrupada

Un item se desarrolla por fases y cada fase deja sus casos. **Convención** (la sigue la skill `caso-prueba`):

```text
Casos\_items\USER198207\
  COBERTURA.md                 ← lo común del item (pantalla, rama, camino, base) y el orden entre fases
  Fase1\COBERTURA.md, f1-*.json, f1-*.sql
  Fase2\COBERTURA.md, f2-*.json, f2-*.sql
```

**El código no reconoce «Fase»: agrupa por carpetas**, se llamen como se llamen. Todo lo de abajo ya andaba con
subcarpetas y no cambió (verificado al implementarlo):

- `BuscadorDeCasos.Buscar` corre una carpeta con sus subcarpetas: pedir `USER198207` trae todas las fases.
- `Caso.ItemDe` toma la última carpeta que se llama como un item: un caso en `Fase2\` sigue siendo de USER198207 y su
  incidente en `.planes` se sigue encontrando.
- La corrida se ordena por **nombre de archivo**, no por carpeta (`BuscadorDeCasos.Todos`): los prefijos `f1-`, `f2-`
  mandan el orden y respetan dependencias como `f2-5` → `f2-3a`/`f2-3b`. **No** ordenar la corrida por carpeta.
- El historial reconoce cada caso por su nombre: mover un caso de carpeta no pierde sus resultados. Por eso dos casos
  no pueden llamarse igual en carpetas distintas (`BuscadorDeCasos.Repetidos`).
- Cada carpeta muestra su `COBERTURA.md` (`DocumentosDeCasos.DeLaCarpeta`).

**Lo que se agregó:**

- **Orden natural** (`Corrida/OrdenNatural.cs`) en `NodoDeCasos.Armar`: el árbol y la grilla muestran `Fase2` antes
  que `Fase10`. Es sólo para mostrar.
- **`.sql` en las carpetas de arriba** hasta la del item (§ 9e): un `.sql` común a dos fases va en la carpeta del item.
- **`GrillaDeCasos`** reemplaza la lista plana que aparecía al elegir una carpeta. Aparece con **cualquier** carpeta
  y con «Todos» (la regresión, sin las carpetas `_*`), pero no con un caso, que sigue abriendo su panel de detalle.
  - Filas: las subcarpetas de lo elegido como grupos (a cualquier profundidad), los casos y, al abrir un caso, sus
    tramos (`ListaDeTramos`, sin «Correr todos los tramos»). Grupos abiertos y casos cerrados al elegir; los tramos se
    leen al abrir el caso.
  - Columnas: caso (con «graba» / «frena antes de grabar», «camino borrador», «no se puede correr», la breve y el
    ícono de la descripción), camino, CP, último resultado y el botón de correr.
  - Grupo: su `COBERTURA.md` y el resumen de `ResumenDeCasos` («5 casos · 3 OK · 1 falló · 1 sin correr · 2 graban»;
    «cortados o con defecto» junta `CORTADO` y `DEFECTO`).
  - **Checks**: los destildados quedan afuera de Correr y del plan (`_excluidos` de la página y
    `OpcionesDeCorrida.Excluidos`). El de un grupo tilda o destilda todo lo de adentro y queda «a medias» con mezcla:
    `indeterminate` es una propiedad, no un atributo, así que la grilla escribe `data-parcial` y
    `devtools.sincronizarParciales` (`wwwroot/app.js`) la pone después de cada dibujado. Se recuerdan **sólo mientras la
    pantalla está abierta**: guardarlos dejaría una fase afuera sin que se note días después.
  - **Correr por fila**: el botón de un grupo corre esa carpeta menos sus destildados; el de un caso, ese caso entero
    (aunque esté destildado); el de un tramo, hasta ese tramo. Usan `PedirCorrer(pedido)` / `Correr(pedido)` de la
    página **sin cambiar lo elegido**, con la misma confirmación de grabar y de SQL, que ahora nombra lo que va a correr.
    Los excluidos se calculan para el pedido de la fila (`ExcluidosDe`), no para lo elegido.
- **`ListaDeTramos`** es la lista de tramos que estaba en la página, movida tal cual: el panel de detalle la usa con
  `ConAcciones` y la grilla sin ellas. Cada instancia lleva su propia confirmación y su tramo pedido; se vuelve a leer
  cuando cambia el archivo o cuando la página vuelve a leer los casos (`Version` = la referencia de `_ultimos`, que se
  rearma en cada lectura). Se suscribe a `ServicioDePruebas.Cambio` porque sus parámetros son simples y la página no la
  redibujaría sola mientras corre una tanda.

**Tests:** `OrdenNaturalTest`, `ResumenDeCasosTest` y los de carpetas de arriba en `SqlDelIncidenteTest`. La grilla y
`ListaDeTramos` no tienen test (no hay proyecto de tests de la UI): se prueban en pantalla.

Esta sección debe actualizarse si cambia la convención de carpetas, el orden de búsqueda de `.sql` o el comportamiento
de la grilla.

## 9g · Servidor MCP y arreglo automático

Claude Code corre, lee y arregla pruebas de pantalla sin que nadie toque la pantalla: DevTools expone sus pruebas como
servidor MCP y la skill `/ejecutar-prueba` hace el ciclo correr → leer la falla → clasificar → arreglar → volver a
correr. Spec: `.planes/DevTools/McpPruebas/McpPruebas - Servidor MCP y arreglo automático de pruebas (plan).md`.

**Estado: implementado sin compilar ni probar** (rama `agregar-pruebas-de-pantalla`, 04/12). Lo primero a verificar es
la Fase 0 de la spec: que un WinExe lanzado por Claude Code lea y escriba stdio (ver «Riesgos»).

### Proceso `--mcp` y pipe

```text
Claude Code ──stdio (MCP)──► DevTools.exe --mcp ──named pipe (JSON por línea)──► DevTools abierto (MainFormBlazor)
                                                                                    └─ ServicioDePruebas, FrontDeLaApp, tye
```

- **Verbo:** `Program.VerboMcp` (`--mcp`, de `RegistroEnClaudeCode.Verbo`). Es la **primera línea** de `Program.Main`:
  no limpia el actualizador, no toca el menú contextual ni abre el widget ni ventana. Lo atiende
  `Shell/Mcp/ServidorMcpPorStdio.cs` con el SDK `ModelContextProtocol` 2.4.1 sobre `Host.CreateEmptyApplicationBuilder`.
  **No usar `Host.CreateApplicationBuilder`:** agrega logging de consola, que escribe en stdout y rompe el protocolo.
- **Herramientas del lado MCP:** `HerramientasDeDevTools` (mismo archivo). Cada una sólo arma los argumentos y los pasa
  por el pipe con `ClienteDelPipe.PedirAsync`; un error vuelve como `McpException` con el código adelante
  (`ocupado: Corriendo f2-4…`). La lógica no está acá.
- **Pipe:** `AlgoritmoDevTools.Mcp.<8 hex>` = SHA-256 de `AppContext.BaseDirectory` en minúsculas y sin barra final
  (`CanalDelMcp.NombreDelPipe`). El `--mcp` del instalado habla con el instalado y el de Debug con el de Debug.
  - Servidor: `Shell/Mcp/ServidorMcpDePruebas.cs`, arranca con `MainFormBlazor` y se corta en su `Dispose`.
    `NamedPipeServerStreamAcl.Create` con acceso **sólo para el SID del usuario actual**, una instancia. Si el pipe ya
    existe (otro DevTools con la misma carpeta), no atiende.
  - Cliente: `Shell/Mcp/ClienteDelPipe.cs`, `PipeOptions.CurrentUserOnly`. Conecta **recién en el primer pedido**: los
    chequeos de salud de `claude mcp get` lanzan `--mcp` y no tienen que abrir DevTools. Los pedidos van de a uno
    (semáforo); si el pipe se corta, reconecta una vez.
  - **DevTools cerrado:** si `\\.\pipe\<nombre>` no existe, lo abre con `ShellExecute` (sin heredar stdio, para no
    ensuciar el canal MCP) y reintenta cada 500 ms durante 60 s; si no, `devtools_no_responde`. Si el pipe existe pero
    está ocupado por otra sesión de Claude, **espera** y no abre otro DevTools.
    **Una sesión de Claude a la vez:** la que conectó primero conserva el pipe mientras esté abierta, y las demás
    terminan en `devtools_no_responde` a los 60 s (visto el 04/12). Para usarlo desde otra, cerrar la que lo tiene.
    Atender varias a la vez se descartó por ahora (04/12).
- **Protocolo:** `PedidoDelMcp(Id, Herramienta, Argumentos)` → `RespuestaDelMcp(Id, Ok, Resultado, Error, Detalle)`,
  una línea JSON cada uno (`CanalDelMcp.Serializar` / `Leer`, camelCase, sin nulos).
- **La lógica de las herramientas** vive en `Services/Mcp/AtencionDelMcp.cs` (PruebasUI) para probarla sin pipe.
  `AtenderAsync` nunca tira: todo error sale como respuesta con código.

### Herramientas

| Herramienta | Argumentos | Devuelve |
|---|---|---|
| `ping` | — | Ruta del ejecutable y nombre del pipe: para ver con qué DevTools se habla |
| `listar_casos` | `filtro?` (contra la ruta relativa) | `pedido`, `carpeta`, `archivo`, `camino`, `graba`, `tramos` (marcas `hasta`) y último resultado |
| `validar` | `pedido?` (sin él, todo el repo) | `{ casos, valido, errores[{ archivo, mensaje }] }`: errores del catálogo y el `Problema` de `Plan.Armar` |
| `correr` | `pedido`, `desde?`, `hasta?`, `lento?`, `aislado?` | `{ corrida }` **enseguida**, o `ocupado`, `no_encontrado`, `no_valida`, `rechazado` |
| `estado` | `corrida?`, `esperar_seg?` (0 a 60) | Actividad, caso y paso en curso, resultados; con `esperar_seg` vuelve antes si la tanda termina |
| `detener` | — | `ServicioDePruebas.Detener()` |
| `leer_falla` | `corrida`, `caso` | El último paso `falla` de `registro.json` (paso, tipo, selector, motivo, intentos, últimas 80 líneas de consola y red, capturas **que existen** con ruta absoluta), `errores.txt`, `notificaciones.txt`, `DesdeElUltimoOk`, defectos que coinciden y las rutas del caso y del camino |
| `estado_del_entorno` | — | Back (`IBackDeLaApp.EstadoAsync`: responde, listos, cuáles no, watch), front, sesión vigente (sólo sin tanda y con la app respondiendo), catálogo de Seguridad y cuántos permisos faltan |
| `reiniciar_front` | — | Reinicia compilando en segundo plano; `ocupado` con tanda, `front_ajeno` si el front no es de DevTools |

- **`correr` no espera la tanda.** Devuelve el id por el callback `alArmar` de `CorrerAsync`, que se llama **después**
  de poner `PreparandoElEntorno` (si se llamara antes, un `correr` inmediato podía no ver la tanda ocupada).
- **El MCP corre desatendido**, también lo que graba en la base o corre SQL que graba: la idea es que Claude Code
  corra, lea y arregle sin que nadie esté mirando. Sólo con la casilla «Preguntar antes de correr lo que graba en la
  base» (Configuraciones › Claude Code, `ConfiguracionDevTools.McpPreguntarAntesDeGrabar`, destildada por defecto)
  DevTools pregunta (`IDialogosDelSistema.Confirmar`: trae la ventana al frente, MessageBox Sí/No con No por defecto),
  y si no se confirma devuelve `rechazado` y no corre nada. La casilla se lee en cada pedido (`MainFormBlazor`).
  **No volver a poner la confirmación fija en `AtencionDelMcp`:** un `correr` que espera un Sí deja colgado el ciclo
  de `/ejecutar-prueba` hasta que alguien vuelve a la máquina. El play de la pantalla sí sigue preguntando siempre.
- **La pantalla relee los resultados al terminar cualquier tanda**, también las que lanzó el MCP
  (`PruebasUIPagina.AlCambio`: cuando `Ocupado` pasa a false, `CargarCasos` y `CargarTramos`). Antes sólo releía tras
  las tandas de sus propios botones, y lo corrido por MCP figuraba «nunca corrió» aunque `RESULTADOS` tuviera los OK
  (visto el 04/12 con f4-11 a f4-17 de USER198207). **Trampa de diagnóstico:** «nunca corrió» en la pantalla no prueba
  que no haya filas; mirar `RESULTADOS` por `Caso` antes de buscar el error en el guardado.
- **Nada devuelve cookies, sesión ni credenciales**, ni el nombre del usuario: `sesion.vigente` y un conteo de permisos.
- **Códigos estables** (`CodigosDelMcp`): `ocupado`, `rechazado`, `no_valida`, `front_ajeno`, `devtools_no_responde`,
  `entorno_no_levanta`, `no_encontrado`, `argumentos`, `interno`. La skill decide por el código, no por el texto.

### Preparar el entorno

`PreparadorDelEntorno.PrepararAsync` corre al principio de `ServicioDePruebas.CorrerAsync`, antes del browser, con
`Actividad.PreparandoElEntorno` (Detener del panel en vivo también la corta). Lo usan el MCP y el play.

| Pieza | Si corre | Si no |
|---|---|---|
| Back (`IBackDeLaApp`, implementado por `UI/Servicios/BackConTye.cs`) | El panel de tye responde: no se toca | `LanzadorDeTye.Levantar(sinCompilar: false)` (compila aunque el Selector diga lo contrario; watch según `LanzadorDeTye.ConWatch`) y espera, consultando cada 5 s, que **todos** los servicios estén `ready`. Si tye ya está arrancando (hay proceso pero el panel no contesta) no lanza otro: espera |
| Front (`FrontParaLaTanda`) | `ChequeoDeInstalacion.AppRespondeAsync`, propio o ajeno: no se toca | `FrontDeLaApp.LevantarAsync` compilando y espera a que responda, cortando si el front pasa a `Fallo` |

- **En orden: back y después front.** Si el back no levanta, el front ni se mira. Los tests se apoyan en eso.
- Esperas: `EsperaDelBack` 10 min, `EsperaDelFront` 8 min. Son estimaciones: medirlas en la primera prueba real.
- Si no levanta: `NoCorre("entorno_no_levanta: el back no levantó. <motivo>")` (o el front, con las últimas 20 líneas
  de `front.log`).
- `ServicioDePruebas.Back` es opcional (`null` en los tests de la librería: se saltea el back).
  `FrontParaPreparar` es el gancho de los tests para no tocar el front real.

### Skill `/ejecutar-prueba`

`Plantilla/ejecutar-prueba/SKILL.md`, recurso `PruebasUI.Plantilla.ejecutar-prueba.SKILL.md`, instalada en
`<repos>\.claude\skills\ejecutar-prueba\` por `PreparadorDelRepoDePruebas` igual que `caso-prueba`
(`PreparadorDelRepoDePruebas.Skills`): se crea si falta, se marca desactualizada si difiere y **nunca se pisa** sin el
botón «Actualizar las skills». Ciclo: `estado_del_entorno` + `validar` → `correr` → `estado` con `esperar_seg: 60` →
`leer_falla` → clasificar (prueba, app, entorno, defecto conocido) → arreglar → volver a correr sólo lo que falló, desde
el tramo que falló. Tope de 3 intentos por pedido. **No commitea.**

### Registro en Claude Code

`Services/Mcp/RegistroEnClaudeCode.cs`. Estado: `claude mcp get devtools` (por `cmd /c`, para encontrar `claude.cmd`);
registrado si sale bien **y** apunta a este ejecutable; código 9009 = Claude Code no está en el PATH. Registrar:
`claude mcp remove devtools --scope user` (falla sin efecto si no estaba) y
`claude mcp add --scope user devtools -- "<Environment.ProcessPath>" --mcp`.

Vive en **Configuraciones › Integración › Claude Code** (`UI/Paginas/Configuraciones.ClaudeCode.cs`),
no en Pruebas de pantalla: se registra DevTools entero, no la pantalla. Pregunta a Claude Code al entrar a la sección
(`claude mcp get` tarda unos segundos) y ofrece «Registrar en Claude Code» cuando Claude Code está y el registro falta o
apunta a otro ejecutable. «Desinstalar de Claude Code» aparece siempre que exista un `devtools` registrado
(`EstadoDelRegistro.HayRegistro`), con este ejecutable o con otro: pide confirmación y corre
`claude mcp remove devtools --scope user` (`RegistroEnClaudeCode.DesinstalarAsync`). Las sesiones de Claude Code ya
abiertas conservan las herramientas hasta cerrarse; las nuevas ya no las tienen. **Sólo saca el registro `--scope user`:**
`claude mcp get` también encuentra uno agregado a mano con `--scope project` o `local`, pero desinstalarlo desde acá
falla y la barra muestra el error de `claude`: ese se saca a mano con su scope.

**Pruebas de pantalla no depende del MCP.** Ni Instalación ni la pantalla lo miran, y sin registrarlo todo se corre
igual desde la pantalla. **No volver a poner el MCP como fila de `ChequeoDeInstalacion`:** sería un requisito de la
pantalla que la pantalla no necesita. Lo único que suma esta sección a la pantalla es la skill `/ejecutar-prueba` en la
lista de skills de Instalación, porque se instala con la carpeta de repos igual que `/caso-prueba`.

### Desvíos de la spec

- **Sin las últimas 20 líneas de tye.** `dev.ps1 run` abre su propia consola (`-NoExit`) y DevTools no captura su
  salida: el motivo de `entorno_no_levanta` del back manda a esa consola. El del front sí trae `front.log`.
- **`IBackDeLaApp` tiene más que lo de la spec:** `ConWatch` y `EstadoAsync` (para `estado_del_entorno`), y hereda de
  `IPiezaDelEntorno`, que comparte con el front.
- **`estado_del_entorno` no informa el Espejo:** el Espejo no existe todavía.
- `AlgoritmoDevTools.Tools.TyeServiceSelector.Test` ahora referencia `AlgoritmoDevTools.UI` para probar `BackConTye`.

### Riesgos y trampas

- **WinExe y stdio (Fase 0):** si `DevTools.exe --mcp` no lee o no escribe stdio al lanzarlo Claude Code, el verbo pasa a
  un proyecto de consola `DevTools.Mcp` y el resto no cambia. Probarlo antes que nada: `ping` desde Claude Code.
- **Cualquier `Console.Write` en el camino de `--mcp` rompe el protocolo.** stdout es del MCP.
- Una tanda que espera un login que nadie hace queda `esperando` en `estado`: la skill lo toma como entorno y se frena.
- La skill edita código en la rama en curso del usuario: el resumen lista cada archivo con el motivo.

### Piezas

| Archivo | Qué es |
|---|---|
| `Shell/Program.cs` | Verbo `--mcp` en la primera línea de `Main` |
| `Shell/Mcp/ServidorMcpPorStdio.cs` | Host MCP por stdio y `HerramientasDeDevTools` |
| `Shell/Mcp/ClienteDelPipe.cs` | Cliente del pipe; abre DevTools si no está |
| `Shell/Mcp/ServidorMcpDePruebas.cs` | Servidor del pipe dentro de DevTools |
| `Shell/DialogosDelSistema.cs` (`Confirmar`) | La confirmación de lo que graba, sólo con `McpPreguntarAntesDeGrabar` |
| `PruebasUI/Services/Mcp/CanalDelMcp.cs` | Mensajes, códigos, nombre del pipe, serialización |
| `PruebasUI/Services/Mcp/AtencionDelMcp.cs` | Las herramientas |
| `PruebasUI/Services/Mcp/RegistroEnClaudeCode.cs` | `claude mcp get/add/remove` |
| `PruebasUI/Services/IBackDeLaApp.cs`, `PreparadorDelEntorno.cs` | Preparar el entorno |
| `UI/Servicios/BackConTye.cs` | El back sobre tye (registrado en `MainFormBlazor`) |
| `UI/Paginas/Configuraciones.ClaudeCode.cs` (+ bloque `Seccion.ClaudeCode` de `Configuraciones.razor`) | Estado del registro y «Registrar en Claude Code» |
| `PruebasUI/Plantilla/ejecutar-prueba/SKILL.md` | La skill |

**Tests:** `Mcp/PreparadorDelEntornoTest`, `Mcp/CanalDelMcpTest`, `Mcp/AtencionDelMcpTest`,
`Corrida/PreparadorDelRepoDePruebasTest` (PruebasUI.Test) y `BackConTyeTest` (TyeServiceSelector.Test). El pipe, el
stdio y el registro en Claude Code no tienen test: se prueban a mano.

**Al cambiar algo:** una herramienta nueva va en `AtencionDelMcp` (lógica), en `HerramientasDeDevTools` (firma y
descripción para Claude) y en la skill si la usa. Un código de error nuevo, en `CodigosDelMcp` y en la tabla de causas
de la skill. Esta sección debe actualizarse cuando cambien las herramientas, sus códigos, el protocolo del pipe, el
preparador del entorno o el registro.

## 10 · Piezas relacionadas

- Carpeta de pruebas: `<repos>\.pruebas-ui\README.md`; la crea `Services/PreparadorDelRepoDePruebas.cs` desde `Plantilla\` si falta.
- Skill: `<repos>\.claude\skills\caso-prueba\SKILL.md`, instalada desde `Plantilla\caso-prueba\SKILL.md`.
- Skill: `<repos>\.claude\skills\ejecutar-prueba\SKILL.md`, instalada desde `Plantilla\ejecutar-prueba\SKILL.md` (§ 9g).
- La herramienta anterior, de referencia: `_pruebas-ui/README.md` (fuera de toda solución).
