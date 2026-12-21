# AlgoritmoDevTools

Suite de utilidades para el desarrollo diario sobre **SoftCerealCore** / **AlgoritmoCore**. Un único `.exe` que hospeda varias herramientas, comparte servicios comunes —SQLite local, perfiles de desarrollo de AlgoritmoCore, conexiones guardadas— y se distribuye sin instalador.

La interfaz se dibuja en HTML con **Blazor Hybrid**, dentro de la misma aplicación de escritorio.

## Requisitos

- Windows 10 o 11.
- **WebView2 Runtime**. Viene con Windows 11 y llega a Windows 10 por Windows Update junto con Edge; en la práctica ya está. Para confirmarlo:
  ```bash
  reg query "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" /v pv
  ```
- .NET 10 SDK para compilar. Para ejecutar el `.exe` final no hace falta nada: va todo incluido.
- `git` en el PATH, que lo usa el Schema Change Detector.
- El repositorio `AlgoritmoCore` clonado. La carpeta se elige en **Configuraciones**; por defecto es `%USERPROFILE%\source\repos`.
- `pandoc` sólo para el Convertidor a Markdown. Sin él, el resto funciona igual.

## Cómo correrlo

```bash
dotnet run --project AlgoritmoDevTools.Shell
```

Generar el ejecutable único:

```bash
dotnet publish AlgoritmoDevTools.Shell -c Release
```

Queda **un solo archivo**, `DevTools.exe`, en `AlgoritmoDevTools.Shell/bin/Release/net10.0-windows/win-x64/publish/`: autocontenido, con el runtime de .NET 10 adentro y sin nada al lado. Se copia a donde sea y corre; no necesita instalador ni permisos de administrador.

> El nombre sale del `<AssemblyName>` del csproj, y es el que el actualizador busca entre los archivos del release. Cambiarlo obliga a cambiar también `NombreDelArchivo` en `Actualizador` y la ruta del `files:` en el workflow.

### Modos de arranque

| Comando | Qué abre |
|---|---|
| sin argumentos | La ventana con la interfaz HTML |
| `--widget` | El widget de bandeja, sin ventana principal |
| verbos del menú contextual | Ejecuta la acción y sale, sin abrir nada |

**La ventana es una sola por usuario** (`Shell/VentanaUnica.cs`). Abrirla otra vez —desde el widget, un acceso directo o el menú de inicio— trae al frente la que ya está abierta, restaurándola si estaba minimizada, en lugar de abrir una segunda: las dos compartirían la configuración, las tareas desacopladas y el estado del entorno, y se pisarían. El proceso nuevo le avisa a la ventana abierta con un evento con nombre y le cede el primer plano (`AllowSetForegroundWindow`); sin eso Windows sólo haría titilar el botón en la barra de tareas.

- **En desarrollo no aplica**: con compilación Debug o con el depurador enganchado no se toma el mutex, así que se puede abrir una copia desde Visual Studio al lado del DevTools instalado sin que una bloquee o traiga al frente a la otra.
- **Después de actualizar**, la versión nueva arranca mientras la anterior todavía se cierra y tiene el mutex. En ese caso espera hasta 30 segundos a que lo suelte, en vez de creer que ya hay otra abierta e irse sin mostrar nada.
- El widget y la barra del entorno tienen su propio mutex y no cuentan: pueden estar corriendo con la ventana abierta o cerrada.

## Las herramientas

Cada una tiene su documento de referencia, con sus reglas, sus decisiones y sus trampas:

| Herramienta | Qué hace | Documento |
|---|---|---|
| **Preparar versión** | Calcular y confirmar la versión local y verificar la entrega consolidada antes del push | [referencia](AlgoritmoDevTools.Integrations.SoftCerealCore/Actualizaciones/README.referencia-tecnica-funcional-preparar-version.md) |
| **Migraciones** (antes Commands Maker) | Comandos `./ef.ps1` por dominio y contexto con el perfil activo, y actualizar (db 31) o crear (db 30) la base del perfil | [referencia](AlgoritmoDevTools.Tools.CommandsMaker/README.referencia-tecnica-funcional-commands-maker.md) |
| **Perfiles de desarrollo** | Perfiles SQL de `dev.ps1`: elegir, crear, verificar, adoptar, crear o actualizar la base | [referencia](AlgoritmoDevTools.Tools.Perfiles/README.referencia-tecnica-funcional-perfiles-de-desarrollo.md) |
| **Schema Change Detector** | Si los commits traídos exigen migraciones | [referencia](AlgoritmoDevTools.Tools.ModelDriftChecker/README.referencia-tecnica-funcional-schema-change-detector.md) |
| **Selector de Servicios (Tye)** | Qué microservicios levanta el entorno local | [referencia](AlgoritmoDevTools.Tools.TyeServiceSelector/README.referencia-tecnica-funcional-selector-de-servicios.md) |
| **Convertidor a Markdown** | Documentos a Markdown para pasarle a un asistente | [referencia](AlgoritmoDevTools.Tools.MarkdownConverter/README.referencia-tecnica-funcional-convertidor-markdown.md) |
| **Disk Cleaner** | Qué ocupa el disco, con qué riesgo tiene borrar cada cosa | [referencia](AlgoritmoDevTools.Tools.DiskCleaner/README.referencia-tecnica-funcional-limpieza-disco.md) |
| **Pruebas de pantalla** | Graba, corre y muestra en vivo las pruebas de pantalla de SoftCereal (caminos y casos en JSON), sobre el Edge instalado sin ventana | [referencia](AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md) |

Transversales:

- [Interfaz HTML](AlgoritmoDevTools.UI/README.referencia-tecnica-funcional-interfaz-html.md) — cómo está armada, qué puede y qué no.
- [Temas](AlgoritmoDevTools.Core/Theming/README.referencia-tecnica-funcional-temas.md) — las cuatro paletas y cómo se aplican.
- [El menú dentro de Visual Studio](AlgoritmoDevTools.Integrations.VisualStudio/README.referencia-tecnica-funcional-menu-visual-studio.md) — los comandos del Commands Maker en el clic derecho de la Consola del Administrador de paquetes.

## Estructura

```
AlgoritmoDevTools/
├── AlgoritmoDevTools.Core/                     Abstracciones y servicios comunes
│   ├── Abstractions/                           IToolStorage
│   ├── Infrastructure/                         ToolStorage, ProcessRunner, Configuracion, RutasDeTrabajo
│   ├── Theming/                                Los cuatro temas y su aplicador
│   └── UI/                                     InputDialog, IconLoader
│
├── AlgoritmoDevTools.Integrations.SoftCerealCore/   Lo propio del stack
│   ├── SecretService.cs                        user-secrets (singleton compartido)
│   ├── SavedConnectionsRepository.cs           Conexiones guardadas
│   ├── DomainRepository.cs                     Dominios, compartidos entre herramientas
│   └── SQLService.cs                           Probar conexión y listar bases
│
├── AlgoritmoDevTools.UI/                       La interfaz en HTML
│   ├── Layout/Shell.razor                      Armazón: lateral, contenido, barra de estado
│   ├── Paginas/                                Una por herramienta, más Inicio y Configuraciones
│   ├── Componentes/                            Piezas compartidas
│   ├── Servicios/                              Lo que la interfaz le pide a la ventana
│   ├── CatalogoDeHerramientas.cs               Qué herramientas hay y qué componente las dibuja
│   └── wwwroot/app.css                         Los temas y todos los estilos
│
├── AlgoritmoDevTools.Shell/                    La aplicación de escritorio
│   ├── MainFormBlazor.cs                       Ventana que hospeda la interfaz HTML
│   ├── ZonaDeArrastre.cs                       Franja para soltar archivos
│   ├── DialogosDelSistema.cs                   Diálogos de Windows
│   └── Program.cs                              Arranque y verbos
│
└── AlgoritmoDevTools.Tools.*/                  Una por herramienta: sus servicios (la pantalla vive en UI/Paginas)
```

## Servicios compartidos

### `PerfilesService.Shared`

Singleton. Dice con qué perfil de desarrollo de AlgoritmoCore se trabaja (`Dev/Config/current` y `Dev/Config/profiles/<perfil>/`) leyendo archivos, sin procesos, y avisa con el evento `Cambio` cuando el perfil cambia, también desde una consola. Reemplazó a `SecretService`: los `dotnet user-secrets` ya no participan en el desarrollo.

**Leer en C#, mutar delegando:** todo lo que escribe perfiles, SQL o Tye pasa por `dev.ps1` (`PerfilesService.Shared.Acciones`). DevTools no reimplementa locks, permisos ni aprovisionamiento. Ver [la referencia de Perfiles](AlgoritmoDevTools.Tools.Perfiles/README.referencia-tecnica-funcional-perfiles-de-desarrollo.md).

### `ToolStorage(toolId)`

Resuelve a `%LOCALAPPDATA%/AlgoritmoDevTools/{toolId}/data.db`. Cada herramienta tiene su SQLite aislado, o comparte uno:

| Clave | Quién la usa |
|---|---|
| `CommandsMaker` | Commands Maker y Schema Change Detector (dominios) |
| `Shared` | Conexiones guardadas: el Disk Cleaner y el alta de perfiles las leen |
| `ModelDriftChecker` | Sólo el detector (baselines) |
| `TyeServiceSelector` | Sin uso desde 27/11/2026: los perfiles de servicios se retiraron (la selección vive en el perfil de desarrollo) |

**La clave es lo que aísla los datos: cambiarla deja a la herramienta sin su historial.**

### `RutasDeTrabajo`

Dónde están los repositorios. Sale de Configuraciones y cae en `%USERPROFILE%\source\repos` si no hay preferencia. **Ninguna herramienta debe volver a armar esa ruta por su cuenta.**

Se resuelve en cada consulta y no se guarda en un campo, para que al cambiarla las herramientas abiertas tomen la nueva sin reiniciar.

### `ConfiguracionDevTools.Compartida`

Las preferencias que valen para toda la aplicación. Una sola instancia: dos leyendo el mismo archivo se pisarían al guardar.

### `ArranqueDelWidget`

Si el widget de bandeja arranca con la sesión de Windows. Se prende desde Configuraciones, que es donde está todo lo demás que la aplicación deja puesto en el sistema; el menú del widget no lo repite.

Acá viven el nombre de la entrada, el verbo y el nombre del mutex, porque los usan los dos extremos: esta pantalla para saber si hay un widget y para levantarlo, y el widget al nacer para asegurarse de ser uno solo.

**Lo que queda residente es el widget, no la ventana**: al iniciar sesión deja el ícono en la bandeja, sin abrir nada.

El tilde aparece apagado cuando la entrada existe pero apunta a otro ejecutable —publicaste el exe en otra carpeta—, para que al prenderlo se regenere contra el que está corriendo.

La sección también dice si hay un widget corriendo y lo levanta si no, para no tener que cerrar sesión y volver a entrar. Se pregunta por el **mutex** y no por los procesos: el mismo ejecutable corre la ventana y los verbos del menú contextual, así que encontrar un proceso con ese nombre no dice nada.

**Los íconos.** El del ejecutable y la ventana es el engranaje a color. El de la bandeja no: a 16 píxeles un engranaje con degradado es una mancha, así que hay dos versiones de un solo trazo en `AlgoritmoDevTools.Shell/Assets/`. **El nombre dice sobre qué fondo van, no de qué color son**: `bandeja-clara.ico` lleva el trazo oscuro y `bandeja-oscura.ico` el blanco.

Cuál se usa lo decide `TemaDeWindows.BarraDeTareasOscura()`, y es **el único lugar donde manda el tema de Windows y no el de DevTools**: el ícono vive en la barra de tareas, así que lo que tiene que contrastar es ese fondo. Un ícono blanco sobre una barra clara no se ve, aunque la ventana esté en modo oscuro. El widget escucha `SystemEvents.UserPreferenceChanged` y lo cambia en caliente; sin eso quedaría del color anterior hasta que alguien lo reinicie.

### `MenusContextuales`

Qué herramientas dejan sus acciones en el clic derecho de Windows. Vive en Configuraciones, con una casilla por herramienta.

Antes cada pantalla tenía sus botones de agregar y quitar, y para saber qué había puesto en el explorador había que recorrerlas una por una. El menú es uno solo —todas cuelgan de la misma raíz `DevTools` y comparten su presupuesto— así que decidirlo repartido no tenía mucho sentido.

**Prender y apagar es todo lo que hay.** Qué muestra cada grupo lo sigue armando la herramienta con lo que tenga guardado en ese momento, y lo reescribe sola cuando eso cambia: agregar una conexión la hace aparecer en el menú sin pasar por Configuraciones. Por eso acá no se guarda nada — el registro de Windows ya dice qué está instalado, y preguntárselo es más barato que mantener una copia que se puede desincronizar.

**El presupuesto es de 16 ítems en todo el árbol**, submenús incluidos y contando lo que hay adentro, y es compartido entre las herramientas que cuelgan de `DevTools`. Pasarse no da ningún error: el explorador dibuja los primeros 16 y descarta el resto en silencio, así que el síntoma es "me faltan opciones" sin nada que lo explique. La sección muestra cuántos van usados y avisa al llegar al tope. El Markdown Converter no cuenta: su verbo cuelga de la extensión del archivo, no de la raíz.

Para sumarle una herramienta: una entrada más en `MenusContextuales.Todos`, con cómo se pregunta, se instala y se quita su menú.

### `TransferenciaDeConfiguracion`

Arma y lee el archivo con el que un usuario le pasa su configuración a otro. Está en Configuraciones, y existe porque alguien que recién entra arranca con todo vacío: los trece dominios, las conexiones a cada servidor y los perfiles de servicios, todo a mano.

**Se elige qué llevar.** Al exportar aparece un árbol con una rama por herramienta: la herramienta, sus opciones y sus elementos uno por uno. Arranca todo marcado —lo normal es querer pasar todo, y desmarcar lo que sobra es menos trabajo que marcar lo que falta— menos las contraseñas. Desde ahí se puede dejar afuera la conexión a producción o un perfil que se armó para una prueba puntual.

Para sumarle una herramienta al árbol: su lista en `SeleccionDeExportacion`, llenarla en `PrepararSeleccion`, leerla en `Armar` y colgar un `<RamaDeExportacion>` más en la pantalla.

**Qué puede viajar y qué no.** Van las tres cosas que sirven igual en cualquier máquina:

| Va | De dónde sale |
|---|---|
| Conexiones guardadas | `Shared` → `SavedConnections` |
| Dominios | `CommandsMaker` → `DOMINIOS` |
| Perfiles del selector de servicios | `TyeServiceSelector` → `Profiles` |

Queda afuera, a propósito, todo lo que es de la máquina o del avance personal de cada uno: los dominios usados recientemente, el baseline de migraciones —dice hasta qué commit migró uno—, el tema y la carpeta de repositorios. Importar cualquiera de esos le cambiaría al que recibe algo que no es suyo.

**Las contraseñas sólo van si se piden.** Están guardadas en texto plano, así que un archivo con contraseñas adentro es una credencial y hay que tratarlo como tal. El tilde arranca apagado en cada exportación —no se recuerda a propósito— y la pantalla avisa cuando se enciende. Las conexiones con autenticación de Windows nunca la llevan, aunque tengan una guardada: cada uno entra con su cuenta.

La contraseña se lee del repositorio recién al escribir el archivo, y sobre **copias** de lo que muestra el árbol. Escribirla sobre el árbol la dejaría puesta: alcanzaría con marcar el tilde, exportar, desmarcarlo y volver a exportar para que el segundo archivo las llevara igual, sin que nada en pantalla lo dijera.

**Importar agrega, nunca pisa.** El que importa puede tener la misma conexión con otra contraseña, dominios propios o un perfil con el mismo nombre y otros servicios adentro; sobrescribirlos sería romperle lo que ya tenía andando. Lo repetido se cuenta y se informa, así el número que ve no tiene por qué dar con el del archivo. Importar dos veces el mismo archivo no duplica nada.

El archivo es un JSON con un número de `Formato`: uno más nuevo que el que entiende la aplicación se rechaza con un mensaje en vez de leerse a medias.

### `BarraDeEstado`

El canal por el que una pantalla escribe en la barra de abajo. **Los avisos van ahí, no a un renglón dentro de la vista**: son estado de la aplicación, no contenido.

### `ProcessRunner`

`RunDotnet` y `RunPowerShell`, con stdout y stderr en UTF-8, `DOTNET_CLI_UI_LANGUAGE=en` y `Kill(entireProcessTree)` al cancelar.

**Si vas a llamar a `dotnet`, usá `RunDotnet` y no `RunPowerShell` con un `dotnet` adentro**: son dos procesos para el mismo comando, y se nota.

---

# Agregar una herramienta nueva

## 1. El proyecto

```bash
dotnet new classlib -n AlgoritmoDevTools.Tools.MiTool
```

En el `.csproj`:

```xml
<TargetFramework>net10.0-windows</TargetFramework>
<UseWindowsForms>true</UseWindowsForms>
<Nullable>enable</Nullable>
<ImplicitUsings>enable</ImplicitUsings>
```

Referenciar `AlgoritmoDevTools.Core`, y `Integrations.SoftCerealCore` si necesita secretos o conexiones.

## 2. Los servicios

Van en `Services/`, **sin nada de interfaz adentro**. Es lo que permitió migrar las cinco herramientas a HTML sin tocarlos.

Reglas:

- **Todo I/O fuera del hilo de interfaz.** Git, `dotnet`, SQL y archivos van en `Task.Run`, con `CancellationToken` donde haya un botón de detener.
- **Patrón `TryXxx`.** Las operaciones de red y de disco devuelven un resultado con `Error` en lugar de tirar. Evita que el depurador rompa en "user-unhandled" al cruzar un `await`.
- **Las rutas de repositorio salen de `RutasDeTrabajo`.** Nunca `%USERPROFILE%\source\repos` escrito a mano.
- **El almacenamiento, por `ToolStorage`** con una clave propia, o una existente si los datos se comparten de verdad.

## 3. La pantalla

Un componente en `AlgoritmoDevTools.UI/Paginas/MiToolPagina.razor`, con **el código en su `.razor.cs`**: en el `.razor` sólo markup y sus `@using`.

```csharp
public partial class MiToolPagina : IDisposable
{
    [Inject] private MiServicio Servicio { get; set; } = default!;
    [Inject] private BarraDeEstado Barra { get; set; } = default!;
}
```

Estándares de la pantalla:

- **Título con `<TituloDePagina>`**, que trae el signo de pregunta con la explicación. Sin subtítulo debajo: lo que haya que aclarar va en ese tooltip.
- **Cada sección se encabeza con `<TituloDeGrupo>`**, que trae el mismo signo de pregunta. Ninguna sección lleva arriba un párrafo que la explique: ese texto ocupa lugar todas las veces para algo que se lee una sola, así que va adentro del signo, donde aparece sólo cuando alguien lo busca.
- **Los avisos van a `BarraDeEstado`**, no a un renglón propio. Limpiala en `Dispose`. Vale para los dos finales de una operación: "exportado" y "no se pudo exportar" van los dos a la barra.
- **Las confirmaciones son bloques dentro de la página.** El visor no muestra `alert`, `confirm` ni `prompt`: devuelven falso o nulo al instante.
- **El botón que despliega un bloque también lo cierra**, y abrir uno cierra el otro.
- **Ningún color escrito a mano.** Todo sale de las variables del tema; un literal queda igual en las cuatro paletas.
- **Clases ya disponibles**: `btn btn-primario`, `btn btn-secundario`, `campo`, `fila`, `chk`, `lista-chk`, `salida`, `confirmacion`, `metadatos`, `tarjeta`, `sub`, `estado-exito` / `estado-error` / `estado-advertencia` / `estado-neutro`. La clase `grupo` la pone `<TituloDeGrupo>`: no se escribe a mano.
- **Una sola acción primaria por pantalla.** Si todo es primario, nada lo es.

## 4. Registrarla

En `MainFormBlazor.RegistrarServiciosDeHerramientas`:

```csharp
servicios.AddSingleton(new MiServicio(new ToolStorage("MiTool")));
```

En `CatalogoDeHerramientas.Todas`, respetando el orden en que se muestran:

```csharp
new HerramientaUI(
    "MiTool",                        // Id: el mismo que usa ToolStorage
    "Mi Herramienta",                // Nombre en el panel lateral
    "Qué hace, en una línea.",       // Va al signo de pregunta del título
    IconosSvg.MiIcono,
    typeof(Paginas.MiToolPagina)),
```

Y el ícono en `IconosSvg`: **un ícono de Bootstrap Icons, con el path copiado tal cual en `<svg class="ico-bi" viewBox="0 0 16 16">`**. Sin `ico-bi` el panel lo pinta con contorno y se ve deformado. El formato de los íconos de botón, el `<summary>` que lleva cada constante y la trampa completa están en [Interfaz HTML](AlgoritmoDevTools.UI/README.referencia-tecnica-funcional-interfaz-html.md), «Los íconos».

Si la herramienta necesita algo configurable, una entrada más en `Configuraciones.Secciones` y su bloque en el markup. La pantalla es un menú a la izquierda con el contenido al lado, y las secciones de un mismo grupo tienen que ir seguidas en la lista: el agrupado sale de ahí.

Si la herramienta deja algo en el menú contextual del explorador, una entrada más en `MenusContextuales.Todos`. **La pantalla de la herramienta no lleva botones para eso**: prender y apagar los menús se hace desde Configuraciones, en un solo lugar. Lo que sí queda en la pantalla es volver a escribir el menú cuando cambia el dato que lo alimenta —un `Sincronizar` después de cada alta o baja—, porque el menú es estático y si no sigue mostrando lo viejo.

## 5. Lo que no puede hacer la interfaz HTML

Vale la pena saberlo antes de diseñar la pantalla:

| No puede | Cómo se resuelve |
|---|---|
| Saber la ruta en disco de un archivo elegido o soltado | `IDialogosDelSistema` abre el diálogo de Windows; para arrastrar, la franja de `ZonaDeArrastre` |
| Mostrar `alert`, `confirm`, `prompt` | Bloques dentro de la página |
| Abrir una ventana de Windows | Lo hace la ventana, por un servicio del espacio `UI/Servicios` |

El patrón es siempre el mismo: una interfaz en `AlgoritmoDevTools.UI/Servicios/`, su implementación en el Shell, y registro en `MainFormBlazor`.

> **Un diálogo de Windows no se abre en el acto: hay que esperarlo.** Los tres métodos de `IDialogosDelSistema` devuelven `Task` y van con `await`. No es por rendimiento. Un diálogo modal corre su propio bucle de mensajes, y abrirlo mientras el visor está entregando el clic es volver a entrar en el navegador mientras trabaja: WebView2 **aborta el proceso entero**, sin excepción, sin mensaje y sin nada que se pueda atrapar. La ventana desaparece y listo. `DialogosDelSistema.Diferir` lo deja para el siguiente ciclo del bucle, ya fuera del aviso.

## 6. Documentarla

Una herramienta nueva deja su documento en su propia carpeta:

```
AlgoritmoDevTools.Tools.MiTool/README.referencia-tecnica-funcional-mi-tool.md
```

Y una fila en la tabla de este README. Lo que tiene que decir: qué hace, las reglas en vigor, dónde guarda, las decisiones que no conviene revisitar, qué deberían cubrir las pruebas y la deuda conocida. **Las trampas verificadas son lo más valioso**: un síntoma que no se parece a su causa ahorra una tarde entera.

## 8. La lista completa

Los siete pasos de arriba son el camino mínimo. Esta es la lista entera de lugares que tocar, para que no quede ninguno a medias: **lo que falte no rompe la compilación**, simplemente la herramienta no aparece donde debería y nadie se entera hasta que alguien la busca.

| Hay que | Dónde | ¿Siempre? |
|---|---|---|
| Crear el proyecto | `AlgoritmoDevTools.Tools.MiTool` | Sí |
| Referenciarlo | csproj del Shell y de `AlgoritmoDevTools.UI` | Sí |
| Darle su almacenamiento | `new ToolStorage("MiTool")`, con una clave que no cambie nunca | Si guarda algo |
| Registrar sus servicios | `MainFormBlazor.RegistrarServiciosDeHerramientas` | Si guarda algo |
| Escribir la pantalla | `AlgoritmoDevTools.UI/Paginas/MiToolPagina.razor` + `.razor.cs` | Sí |
| Anotarla en el catálogo | `CatalogoDeHerramientas.Todas`, en el orden en que va en el menú | Sí |
| Sumar su ícono | `IconosSvg`: ícono de Bootstrap Icons en `<svg class="ico-bi" viewBox="0 0 16 16">` | Sí |
| Sumar su menú del explorador | `MenusContextuales.Todos`, y un `Sincronizar` en la pantalla tras cada alta o baja | Si deja algo en el clic derecho |
| Sumar lo suyo al archivo que se exporta | `SeleccionDeExportacion`, `PrepararSeleccion`, `Armar` y una `<RamaDeExportacion>` más | Si guarda algo que le sirva a otro |
| Sumar su sección de ajustes | `Configuraciones.Secciones` y su bloque en el markup | Si tiene algo configurable |
| Escribir su documento | `README.referencia-tecnica-funcional-mi-tool.md`, en su carpeta | Sí |
| Anotarla en la tabla de herramientas | Este README | Sí |

**Lo que no hay que hacer**: poner botones de "agregar al menú contextual" en la pantalla de la herramienta —eso vive en Configuraciones—, escribir colores a mano, ni dejar los avisos en un renglón de la vista.

Los avisos tienen dos canales y ninguno es un renglón en la pantalla: la **barra de estado** para el estado actual de lo que se está mirando, y una **pastilla** para lo que termina cuando el usuario ya se fue a otra herramienta. Cuál usar y cuándo, en la sección 5.2 de [Interfaz HTML](AlgoritmoDevTools.UI/README.referencia-tecnica-funcional-interfaz-html.md).

## Convenciones

- **Idioma**: interfaz y mensajes en español rioplatense (voseo). Código y comentarios en español cuando es contexto de negocio.
- **Comentarios**: sólo cuando aportan. Explican el *por qué*, no el *qué*.
- **Archivos nuevos**: UTF-8 **con BOM**. Sin él, Visual Studio lee con la codificación ANSI y los acentos de los comentarios se ven rotos; el compilador no avisa.
- **Miembros de una línea** con `=>`; con más de una sentencia, llaves. El cuerpo de un `if` va con llaves salvo una guarda de salida temprana.

## Widget de bandeja

El **mismo ejecutable** con `--widget`, sin ventana principal. Deja en la bandeja contra qué servidor y base apunta el proyecto, y a mano lo más usado: elegir el perfil de desarrollo, los tres comandos de migración del dominio elegido.

No es un proyecto aparte: es una rama del arranque, así que comparte binario y código. Instancia única por `Mutex`. El estado se relee al abrir el menú y tras cada acción, **nunca por sondeo**.

> **Al desarrollar, corré el widget desde el publish y no desde `bin\Debug`.** Un widget residente mantiene los DLL tomados y cualquier compilación falla con `MSB3027`. Por eso el menú tiene **Salir** a mano.

## Actualizaciones

La aplicación se actualiza sola desde los releases de GitHub. El repositorio es público, así que la consulta no lleva credenciales: nada que embeber en el ejecutable ni que repartirle al equipo.

**Sacar una versión** son tres pasos:

```bash
# 1. subir el <Version> de AlgoritmoDevTools.Shell.csproj, commitear y pushear a master
# 2. etiquetar con el mismo numero, con la v adelante
git tag -a v1.2.0 -m "Titulo corto de la version

- Que cambio, contado para quien lo va a usar
- Una linea por cosa" && git push origin v1.2.0
```

**El mensaje de la etiqueta es lo que lee el usuario.** El workflow lo copia tal cual al cuerpo del release, y eso es lo que la pantalla de Actualizaciones muestra **antes** de bajar nada: es la única oportunidad de contarle qué va a cambiar. Tiene que entenderse sin el código al lado, y se lee en texto plano —la pantalla no interpreta markdown—, así que viñetas con guión y poco más. Anotada con `-a` y con mensaje: una etiqueta liviana deja el release en blanco.

`generate_release_notes` por su cuenta no alcanzaba, y por eso las primeras versiones salieron mudas: arma la lista a partir de los pull requests, y acá se pushea derecho a master, así que dejaba el release con el enlace de comparación y nada más. Sigue puesto, debajo del mensaje, porque el enlace es útil.

Y verificar que haya salido, porque si el workflow falla nadie se entera: no hay release y las instalaciones siguen viendo la anterior.

```bash
gh run list --limit 1
gh release view v1.2.0
```

El workflow `.github/workflows/publicar.yml` compila, publica el `.exe` y crea el release. **La etiqueta tiene que coincidir con el `<Version>`**: es el número que queda adentro del ejecutable y con el que cada instalación decide si la de GitHub es más nueva que la suya. Si no coinciden, el workflow falla antes de publicar nada, en vez de dejar un release que nadie va a poder usar para actualizar.

**Del lado de la aplicación**, el armazón pregunta al arrancar —después de los secretos y sin esperar la respuesta— y lo avisa con una **pastilla** abajo a la derecha, con el botón para actualizar. En Configuraciones está la versión instalada y el botón para forzar la revisión y para instalar. Mientras no haya nada más nuevo no se muestra nada: no hay por qué anunciar que uno está al día.

El aviso estuvo primero como un bloque en el inicio, y por eso se mudó: **ahí sólo lo veía el que pasaba por el inicio**, y quien abría la aplicación y se iba derecho a una herramienta no se enteraba nunca. La pastilla la pone `Shell.RefrescarAvisoDeVersion` y vive en el armazón, así que aparece esté el usuario donde esté. Se avisa una vez por situación: cerrarla la cierra de verdad y no vuelve con el siguiente chequeo, porque para volver a ella está Configuraciones. Los dos canales de aviso —la barra de estado y las pastillas— están comparados en la sección 5.2 de `AlgoritmoDevTools.UI/README.referencia-tecnica-funcional-interfaz-html.md`.

Una vez bajada, el aviso cambia: ya no queda nada por descargar y lo único que falta es reiniciar, así que el botón pasa a ser **Reiniciar ahora**, en la pastilla y en Configuraciones. Cierra la ventana y vuelve a abrir el ejecutable, sin que nadie tenga que hacerlo a mano. Quien tenga algo a medio hacer en otra pantalla simplemente no lo toca: la versión nueva ya está puesta y empieza a correr la próxima vez que se abra.

El cierre no es inmediato sino diferido con `BeginInvoke`, por el mismo motivo que los diálogos de Windows: se llama desde un clic que el visor todavía está entregando, y destruir el navegador adentro de su propio aviso cierra el proceso de mala manera. Está contado en `DialogosDelSistema`, en el Shell.

**Cómo se reemplaza a sí mismo.** Un ejecutable en uso no se puede sobrescribir, pero Windows sí deja **renombrarlo**, y esa es toda la maniobra: el actual se corre a `DevTools.exe.anterior` y el nuevo ocupa su lugar. Por eso la actualización no necesita cerrar el widget: sigue andando desde el renombrado. El `.anterior` se borra en el siguiente arranque, que es cuando ya nadie lo está ejecutando.

**El widget se cierra y vuelve con la versión nueva.** Mientras el widget viejo siga corriendo, el `.anterior` no se puede borrar y la bandeja sigue siendo la versión vieja. Por eso, al abrir la ventana (sin argumentos, `--html` o tras `--reinicio`) con ejecutables viejos en la carpeta (`Actualizador.HayAnteriores`), `Program` cierra el widget si está corriendo (`ArranqueDelWidget.CerrarParaActualizar`), borra los viejos insistiendo unos segundos (`LimpiarAnterior(insistir: true)`, porque el proceso tarda un instante en soltar el archivo) y lo vuelve a levantar desde el ejecutable nuevo.

- El cierre es el mismo que **Salir** del menú: el widget escucha el evento con nombre `AlgoritmoDevTools.Widget.Cerrar` y saca su ícono de la bandeja. Se espera hasta 10 segundos a que suelte su mutex.
- Un widget de la 1.3.1 o anterior no escucha ese evento: a ése se lo termina, reconocido por descarte (mismo ejecutable, arrancó antes y no tiene ventana; la ventana y la barra sí tienen). Su ícono puede quedar en la bandeja hasta pasarle el mouse. No se lo puede reconocer por la ruta: Windows sigue informando la del arranque aunque el archivo se haya renombrado.
- **No hacerlo con `--widget`**: sería el widget nuevo cerrando al que lo precede y lanzando otro más.
- **La barra del entorno también corre del ejecutable viejo** y no se toca: cerrarla corta el control de un entorno que puede estar levantado. Su `.anterior` se borra en el primer arranque después de que se cierre.

**El reinicio espera al proceso que actualizó.** El ejecutable nuevo se arranca con `--reinicio <numero-de-proceso>` y lo primero que hace es esperar a que ése termine —hasta diez segundos— antes de tocar el `.anterior`. Sin esa espera los dos conviven un instante: el nuevo va a borrar el viejo cuando el viejo todavía se está ejecutando, no puede, y queda en la carpeta hasta el arranque siguiente. Eso es lo que hacía parecer que habían quedado dos DevTools instalados.

Mientras no se pueda borrar —el widget abierto, sin ir más lejos, que corre del mismo archivo— el `.anterior` queda con el atributo de oculto. Sigue funcionando igual para quien lo está ejecutando y desaparece de la carpeta, que es lo único que importaba: a la vista era un segundo ejecutable de 55 MB con el nombre casi igual al bueno.

**Un ejecutable en uso tampoco se deja borrar, y Windows no lo avisa como tal.** Si el widget quedó abierto de una actualización anterior está corriendo del `.anterior`, y el intento de borrarlo para reutilizar el nombre falla con un **acceso denegado**, no con un error de archivo en uso, que es lo que uno esperaría. La actualización entera se caía ahí diciendo que no había permiso para escribir en la carpeta, con la carpeta perfecta. Por eso al viejo se le busca un nombre libre —`.anterior`, y si está tomado `.anterior2`— en vez de insistir con uno solo, y el arranque borra todos los que pueda.

El orden importa y está probado: se baja a un temporal primero, y si el segundo paso falla el viejo vuelve a su nombre. Una descarga cortada o una carpeta sin permiso de escritura dejan todo como estaba. Cuando Windows rechaza la escritura, el mensaje dice **en cuál de los dos pasos** fue —crear el archivo de la descarga o reemplazar el ejecutable— y en qué carpeta: son permisos distintos, y saber cuál falló es la diferencia entre poder arreglarlo y volver a probar a ciegas.

**Para probarlo sin publicar**, la variable de entorno `DEVTOOLS_RELEASES` reemplaza la dirección que se consulta. Sin ella puesta, que es lo normal, se consulta GitHub.

Apuntándola a un servidor local que devuelva este JSON se recorre el camino entero —el aviso, la descarga y el reemplazo— sin publicar nada:

```json
{
  "tag_name": "v9.9.9",
  "body": "Lo que se muestra en la pantalla.",
  "assets": [
    { "name": "DevTools.exe", "browser_download_url": "http://localhost:51888/DevTools.exe" }
  ]
}
```

**Para ver sólo el aviso** —la pastilla, sin descargar ni reemplazar nada— no hace falta nada de eso. Alcanza con el `bin` de siempre, el JSON de arriba en una carpeta y la variable puesta en la sesión que abre la aplicación:

```powershell
# en la carpeta con el latest.json, dejar sirviendo:  py -m http.server 8781 --bind 127.0.0.1
$env:DEVTOOLS_RELEASES = "http://127.0.0.1:8781/latest.json"
& .\AlgoritmoDevTools.Shell\bin\Debug\net10.0-windows\win-x64\DevTools.exe
```

Basta con que el `tag_name` sea mayor que el `<Version>` del csproj. La variable vale para esa sesión de PowerShell, así que cerrarla deja todo como estaba; el `assets` tiene que estar igual, aunque no se vaya a descargar: un release sin el ejecutable adentro se descarta y no avisa nada.

**Para probar el camino entero**, en cambio, hay que compilar dos binarios con versiones distintas: uno viejo que hace de instalado y uno nuevo que el servidor entrega como release.

```bash
dotnet publish AlgoritmoDevTools.Shell -c Release -p:Version=0.9.0 -o <carpeta-vieja>
dotnet publish AlgoritmoDevTools.Shell -c Release -o <carpeta-release>
```

Así se verificó esta función: el ejecutable de la carpeta vieja termina con el mismo hash que el del release y, al tocar **Reiniciar ahora**, la ventana vuelve sola corriendo la versión nueva. La carpeta queda con un único ejecutable: el arranque esperó a que terminara el proceso anterior y recién entonces borró el `.anterior`.

El caso del widget se prueba aparte, porque es el que fallaba: se abre el widget, se corre el ejecutable a `.anterior` con el widget andando —que es el estado en que lo deja una actualización— y recién entonces se actualiza. Tiene que completarse igual, usando `.anterior2`, y la carpeta queda con el ejecutable nuevo y el `.anterior` que el widget sigue ejecutando.

## Publish

```xml
<RuntimeIdentifier>win-x64</RuntimeIdentifier>
<PublishSingleFile>true</PublishSingleFile>
<SelfContained>true</SelfContained>
<EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>
<IncludeAllContentForSelfExtract>true</IncludeAllContentForSelfExtract>
<DebugType>embedded</DebugType>
```

`IncludeAllContentForSelfExtract` no es opcional: es lo que WebView2 necesita para convivir con el archivo único.

**El contenido web no entra solo en el `.exe`.** `PublishSingleFile` deja afuera los recursos estáticos —el `index.html`, `app.css`, `blazor.webview.js`—: el SDK da por sentado que atrás hay un servidor web que los va a leer del disco, así que los copia a una carpeta `wwwroot` al lado del ejecutable y los marca como excluidos del archivo único, sin propiedad que lo evite. Un `.exe` repartido sin esa carpeta abre una ventana en blanco que dice *There is no content at*.

Lo resuelve el target `EmbeberElContenidoWeb`, que los incrusta como recursos del ensamblado antes de compilar, y `ContenidoWebEmbebido`, que se los sirve al visor por la misma ruta que pediría un navegador. El target de limpieza borra después los `.pdb`, los `.xml`, el `.staticwebassets.endpoints.json` y la carpeta `wwwroot` que el publish deja igual, de manera que **lo único que queda es el ejecutable**.

El proyecto del Shell usa **`Microsoft.NET.Sdk.Razor`** aunque sea una aplicación de escritorio. Con el SDK común no genera su manifiesto de recursos estáticos y la ventana abre en blanco, sin ningún error.

## Deuda conocida

| Qué | Estado |
|---|---|
| `System.Security.Cryptography.Pkcs` 9.0.4 con vulnerabilidad **alta** ([GHSA-846f-f764-76mx](https://github.com/advisories/GHSA-846f-f764-76mx)) y otra moderada | Llega como transitiva de `Microsoft.Data.SqlClient` 6.1.3, así que se arregla subiendo esa, y ese salto de major **merece su propio cambio**: la librería ya cambió defaults de cifrado entre versiones y tanto el Secrets Manager como el Commands Maker dependen de ese comportamiento |

**El detalle que importa de esta deuda no es el paquete, es cómo apareció.** Estuvo invisible todo el tiempo porque el feed interno `packages.algoritmo.com.ar` no respondía, y con el feed caído el SDK **no audita nada**: en lugar de avisar, emite un `NU1900` diciendo que no pudo consultar los datos de vulnerabilidad.

O sea que un build sin advertencias de seguridad puede significar dos cosas muy distintas:

```bash
# Esto NO prueba que no haya paquetes vulnerables si el feed no contesta.
dotnet build -c Release

# Esto sí: lo pregunta y falla si no puede.
dotnet list package --vulnerable --include-transitive
```

Conviene correr el segundo antes de dar por buena una verificación de seguridad, y desconfiar de cualquier `NU1900` en la salida: mientras esté, la auditoría no está corriendo.

## Planes de actualización

La herramienta usa el checkout de Core configurado en **Configuraciones → Repositorios**. **Cargar versión** muestra su rama, commit y origen acreditado y actualiza los resultados guardados por Core, incluidos los ensayos hechos por CLI. Git puede pedir autenticación al cargar la versión. La pantalla se abre en **Planear**, seguida de **Preparar SQL** y **Preparar referencia**.

En **Planear**, elegí la referencia de origen sellada y el perfil de la candidata. La versión destino debe ser posterior al origen. Puede diferir de la que declara el checkout en `version.json`. Un plan nuevo fija el commit actual para tomar las fuentes de los catálogos. Podés revisar el esquema, ordenar el SQL general y excluir catálogos antes de guardar.

Si se recreó la referencia sellada, usá **Volver a comparar con la referencia actual** desde el plan oficial. Core vuelve a comprobar la misma referencia y candidata, conserva las decisiones guardadas y marca las diferencias que cambiaron para revisión. Después generá una vista previa. Si coincide con el archivo existente, **Asociar upgrade.sql al plan** registra la coincidencia y conserva el archivo. Si difiere, podés guardar el SQL nuevo antes de ensayar.

En **Preparar SQL** podés seleccionar el actualizador, el instalador, ambos o ninguno. **SQL del plan** permite generar una vista previa y guardar ese contenido como `Deploy/Database/UpgradePlans/<destino>/upgrade.sql`. **Ensayar este archivo** prueba los bytes del checkout, incluidas las ediciones externas. Los bloques SQL se pueden plegar y copiar.

Después de editar un archivo por fuera de DevTools, **Cargar versión** vuelve a leer el plan y actualiza la fecha de modificación de los archivos y las huellas del SQL.

Para el instalador, elegí el perfil administrativo y usá **Crear base para generar install.sql**, o cargá el acta de una base preparada. **Generar install.sql** guarda el borrador en `Deploy/Database/Installations/<destino>/`. Podés editar el archivo y usar **Ensayar install.sql del checkout** para acreditar sus bytes en una base vacía. Core actualiza el manifiesto al aprobar. La opción **Agregar los archivos al índice de Git si el ensayo se aprueba** viene marcada por defecto. **Conservar la base si el ensayo se aprueba** muestra el servidor y el catálogo de la copia conservada.

Después de ejecutar el instalador, DevTools muestra por separado el resultado de comparar esquema, permisos y datos iniciales con la captura de la base de extracción. Si hay diferencias, se informan junto al ensayo y la CLI conserva la última entrega aprobada y el índice Git.

Los ensayos activos se recuperan al reabrir DevTools. El estado distingue los bytes actuales de una revisión anterior preparada en el índice. Cuando Git falla, la pantalla muestra el motivo y permite reintentar el agregado de la revisión aprobada. Para una versión publicada se ofrece un ensayo aislado desde el tag. El commit queda a cargo de quien consolida.

La [documentación de Core](https://github.com/AlgoritmoCore/AlgoritmoCore/blob/DBDeployAutomation/Deploy/Database/UpgradePlanning/README.md) describe los comandos equivalentes y los requisitos de SQL Server.
