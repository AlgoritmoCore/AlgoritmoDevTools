# Handoff DevTools · Consolidar el SQL de una versión

**Planes de actualización** trabaja sobre el checkout de AlgoritmoCore elegido en **Configuraciones → Repositorios**. DevTools muestra las decisiones, el avance y los resultados. Core compara los catálogos, escribe los artefactos, ejecuta los ensayos y agrega los archivos acreditados al índice de Git. El commit de entrega queda a cargo de quien consolida.

Esta pantalla requiere PowerShell 7, igual que **Preparar versión**. Ver «PowerShell 7».

## PowerShell 7

**Es el predeterminado para todo lo que DevTools corre de AlgoritmoCore.** `LanzadorDevPs1.Ejecutable()` lo busca en
este orden:
1. `SOFTCEREALCORE_PWSH`, si apunta a un archivo que existe;
2. `pwsh.exe` en el PATH;
3. `%ProgramFiles%\PowerShell\7\pwsh.exe`, donde lo deja el instalador MSI;
4. `%LOCALAPPDATA%\Microsoft\WindowsApps\pwsh.exe`, donde lo deja el paquete MSIX (winget o la Store).

Si no hay ninguno, depende de quién lo pide:
- **Planes de actualización** (`dev.ps1 db`) y **Preparar versión** (`Dev/Prepare-Release.ps1`) lo requieren
  (`requierePowerShell7: true`): tira `InvalidOperationException`.
- **El resto** (Migraciones, Perfiles, restaurar una base, la consola de `dev.ps1 run`) corre con Windows PowerShell 5.1.

**La búsqueda es la misma en los dos casos.** Antes, los pasos 3 y 4 no corrían para el resto: con PowerShell 7
instalado pero fuera del PATH, Planes usaba 7 y Migraciones 5.1.

Los diagnósticos propios de DevTools (`ProcessRunner.RunPowerShell`, el arreglo elevado y la limpieza del entorno de
Tye) usan Windows PowerShell a propósito: viene con Windows y no corren scripts de AlgoritmoCore.

**Un solo aviso revisa todo.** `AvisoPowerShell7` (`AlgoritmoDevTools.UI/Componentes/`) va en Migraciones, Perfiles de
desarrollo, Planes de actualización y Preparar versión. Al abrir la pantalla revisa tres cosas, y si están todas no
muestra nada:

| Qué revisa | Con qué | Botón |
|---|---|---|
| PowerShell 7 instalado | `InstaladorDePowerShell7.Disponible()` | **Instalar PowerShell 7** |
| Windows Terminal instalado | `TerminalDeWindows.Instalada()` | **Instalar Windows Terminal** |
| PowerShell 7 es su predeterminado | `TerminalDeWindows.PowerShell7PorDefecto()` | **Usar PowerShell 7 por defecto** |

El botón resuelve todo lo que falte, en ese orden: instalar también deja PowerShell 7 como predeterminado.

Sin PowerShell 7, Planes y Preparar versión quedan bloqueadas (`Ocupado` / `Ocupada`). Al instalarlo, cargan lo que no
pudieron cargar al abrir (`AlInstalarPowerShell7`). Lo demás avisa, pero no bloquea.

Las dos instalaciones corren `winget install --id <paquete> --exact --source winget` aceptando los acuerdos, sin
preguntas (`InstaladorDePowerShell7.InstalarConWingetAsync`).

**winget lo instala como MSIX** (visto con la 7.7.1): queda en `WindowsApps`, no en `Program Files`. Puede cambiar de
una versión a otra, por eso se buscan los dos lugares.

- **No hace falta reiniciar DevTools.** Aunque el PATH del proceso no se entere de la instalación, los pasos 3 y 4
  encuentran `pwsh.exe`.
- **No decidir por el código de salida de winget**, sino por `Disponible()`: lo que importa es que DevTools lo
  encuentre.
- **Sin winget** (`Win32Exception`), la barra manda a instalar «Instalador de aplicación» desde Microsoft Store.
- **Salir de la pantalla no corta la instalación**: cortar winget a mitad de camino es peor que dejarlo terminar.
  Sólo se calla el aviso final.

**Trampa (vista el 21/12): Preparar versión lanzaba `"pwsh"` a secas.** Sin PowerShell 7 en el PATH, eso daba
`Win32Exception` («El sistema no puede encontrar el archivo especificado») al pasar de Planes a Preparar versión.
**No volver a lanzar `pwsh` por nombre:** cualquier script nuevo que necesite PowerShell 7 pasa por
`LanzadorDevPs1.Ejecutable(requierePowerShell7: true)` y su pantalla muestra `AvisoPowerShell7`.

Esta sección debe actualizarse si cambia cómo se resuelve PowerShell 7 o si otra pantalla pasa a necesitarlo.

## Windows Terminal

Que PowerShell 7 sea «el predeterminado» quiere decir que sea el perfil predeterminado de Windows Terminal: el que se
abre al pegar los comandos `./ef.ps1` que arma Migraciones. Lo maneja `TerminalDeWindows`
(`AlgoritmoDevTools.Integrations.SoftCerealCore/Perfiles/`).

- **Qué cambia:** sólo `defaultProfile` en `settings.json`. **No volver a serializar el archivo:** admite comentarios y
  se perderían.
- **Copia:** la configuración anterior queda al lado, en `settings.json.antes-de-devtools`.
- **Dónde busca:** la versión estable y la Preview (`%LOCALAPPDATA%\Packages\...\LocalState`), y la instalada sin
  paquete (`%LOCALAPPDATA%\Microsoft\Windows Terminal`).
- **Instalada pero nunca abierta:** todavía no hay `settings.json`; se crea con el predeterminado solo.
- **Un perfil propio que abre `pwsh` también vale**, no sólo el que genera Windows Terminal.
- **Configuración ilegible:** no se avisa, porque no se puede saber. Al apretar el botón, nunca se escribe un resultado
  que no se reconozca como válido.

`{574e775e-4f2a-5b96-ac1e-a2962a402336}` es el perfil que Windows Terminal genera solo al encontrar PowerShell 7. Puede
no figurar todavía en `profiles.list`: aparece la próxima vez que se abre la terminal.

**Límite conocido:** si el usuario desactivó ese generador (`disabledProfileSources`), el perfil no existe y la terminal
abre con otro.

## Módulo SqlServer

Los scripts de base de AlgoritmoCore cargan `Utils/DataBase/AlgFunctions.psm1`, que corta si no encuentra el módulo
SqlServer: «No está disponible el módulo SqlServer, necesario para ejecutar los comandos contra la base de datos». Los
usan `db 30` y `db 31` (`30_MigrationsAddUpdate.ps1`, `31_MigrationsIncrementalAddUpdate.ps1` y los de `Migrations/`).
Desde DevTools los corren tres pantallas:
- **Migraciones** (`CommandsMakerPagina`);
- **Perfiles de desarrollo**;
- **Planes de actualización** (`db 30` arma las bases de referencia).

**Cada PowerShell tiene su carpeta de módulos.** `Install-Module -Scope CurrentUser` instala en un lugar distinto
según cuál lo corre:
- Windows PowerShell 5.1: `Documentos\WindowsPowerShell\Modules`;
- PowerShell 7: `Documentos\PowerShell\Modules`.

Por su cuenta, PowerShell 7 no mira la carpeta de 5.1. Y para todo `dev.ps1`, no sólo para Planes,
`LanzadorDevPs1.Ejecutable()` usa `pwsh.exe` si está en el PATH. Así, a quien tenía SqlServer sólo para 5.1, instalar
PowerShell 7 le cortaba `db 31` en la etapa `ToolRestore`, antes de tocar la base («La preparación SQL no comenzó»).

**La solución es el botón del aviso**, que instala el módulo también para PowerShell 7.

**Trampa: probar sólo desde Visual Studio esconde el problema.** El 21/12, la misma migración falló con el DevTools del
Escritorio y anduvo con el de Debug abierto desde Visual Studio, que cargó el módulo de la carpeta de 5.1. La
explicación más probable es que el de Debug heredó un `PSModulePath` con esa carpeta. Los cambios en esto se prueban
abriendo DevTools fuera de Visual Studio.

**El aviso.** `AvisoModuloSqlServer` (`AlgoritmoDevTools.UI/Componentes/`) va en las tres pantallas.
- **Al abrir, pregunta solo** con `ModuloSqlServer.DisponibleAsync`, que prueba `Import-Module SqlServer` en el mismo
  PowerShell que va a usar la pantalla. Si carga, no muestra nada. **No cambiarlo por `Get-Module -ListAvailable`:** una
  versión vieja, instalada para 5.1, puede figurar en PowerShell 7 y no cargar.
- **Si falta**, muestra el aviso con el botón **Instalar el módulo SqlServer** al lado.
- **El botón** corre `Install-Module -Name SqlServer -Scope CurrentUser -AllowClobber -Force`, en el mismo PowerShell
  (`ModuloSqlServer.InstalarAsync`). Al terminar, vuelve a preguntar.
- **Permisos:** `-Scope CurrentUser` no pide permiso de administrador.
- **Windows PowerShell 5.1** necesita además TLS 1.2 y el proveedor NuGet, que el script instala si falta.
- **`-NonInteractive`:** cualquier pregunta que no cubra `-Force` falla, en vez de dejar el proceso colgado esperando
  respuesta.
- **No bloquea la pantalla:** sin el módulo, el script corta antes de tocar nada.
- **Planes de actualización** pasa `RequierePowerShell7="true"`, porque corre `dev.ps1` con `Ejecutable(true)`. Las otras
  dos pantallas usan `Ejecutable()`.
- **Una vez que el módulo está, no se vuelve a preguntar** mientras DevTools siga abierto. `ModuloSqlServer` recuerda
  qué ejecutables ya lo tienen.

**No mirar sólo la carpeta de un PowerShell.** Hay que preguntarle al ejecutable que corre `dev.ps1`: es lo único que
coincide con lo que va a pasar al migrar.

Esta sección debe actualizarse si otra pantalla pasa a correr scripts de base o si cambia el PowerShell que elige
`LanzadorDevPs1`.

## Flujo vigente

1. **Cargar versión** consulta la rama, el commit destino, el origen acreditado y el estado de publicación. Recarga el plan y actualiza las fechas de modificación de `plan.json`, `upgrade.sql` e `install.sql`, además de las huellas del SQL. También recupera resultados de ensayos ejecutados por CLI.
2. **Planear** compara un origen sellado con la candidata. La versión destino debe ser posterior al origen y puede diferir de la declarada en `version.json`. El plan oficial se guarda en `Deploy/Database/UpgradePlans/<destino>/plan.json`. Ahí se revisan las decisiones de esquema, la política de collation, los complementos y reemplazos por operación y el SQL general del salto. El SQL general puede ordenarse antes del esquema o después de los pasos automáticos. Si se recreó el origen sellado, **Volver a comparar con la referencia actual** conserva las decisiones guardadas y marca las diferencias que cambiaron.
3. **Preparar SQL** permite seleccionar el actualizador, el instalador, ambos o ninguno.
   - **Actualización a la versión**. **Generar SQL del plan** abre una vista previa. **Guardar upgrade.sql** la guarda junto al plan. Si coincide con el archivo existente, **Asociar upgrade.sql al plan** registra la coincidencia. Si hay una edición externa que se reemplazaría, la app pide confirmación. **Ensayar este archivo** ejecuta el `upgrade.sql` actual en una copia descartable del origen. Los pasos automáticos del salto incluyen autorización, roles iniciales, recursos y **Permisos de funciones nuevas**. Este último requiere el catálogo de autorización.
   - **Instalación de la versión**. **Crear base para generar install.sql** prepara una base de extracción para el checkout y el destino seleccionados. También se puede cargar un acta compatible de una base ya preparada. **Generar install.sql** guarda el borrador en `Deploy/Database/Installations/<destino>/`. **Ensayar install.sql del checkout** ejecuta el archivo actual en una base vacía y compara esquema, permisos y datos iniciales con la captura de extracción. Al aprobar, Core actualiza `manifest.json`. El instalador ofrece los pasos automáticos de autorización, roles iniciales y recursos.
   - Después de editar SQL externamente, usá **Cargar versión** y ensayá el archivo del checkout. Ambos ensayos directos usan la huella observada y ejecutan los bytes actuales sin regenerarlos. Las vistas de SQL permiten plegar y copiar el contenido. Los pasos automáticos se inspeccionan y se pueden incluir o excluir según el artefacto.
   - **Agregar los archivos al índice de Git si el ensayo se aprueba** viene marcada por defecto. **Conservar la base si el ensayo se aprueba** viene desmarcada. Si se conserva, DevTools muestra servidor y catálogo.
   - **Reiniciar preparación de la versión** muestra primero el impacto en el checkout y en el índice. Conserva el plan por defecto y aplica los cambios después de confirmar la vista previa.
4. **Preparar referencia** prepara o sella un catálogo a partir de un tag publicado o del commit del checkout. La pantalla de versión publicada habilita consulta en solo lectura y ensayo histórico de la entrega del tag.

## Contrato de `dev.ps1 db`

Los siguientes comandos se ejecutan en el checkout configurado. Las opciones entre corchetes dependen del perfil, del estado actual o de una elección del usuario.

| Acción | Comando y parámetros que usa DevTools |
| --- | --- |
| Cargar versión | `delivery-status -Version <destino> [-InteractiveGit]` |
| Consultar tags y referencias | `list-upgrade-tags [-NonInteractiveGit]` y `list-references [-Profile <perfil>] [-ProfileServer]` |
| Generar plan | `plan-upgrade -From <origen> -ToVersion <destino> -TargetCommit <commit> -Profile <candidata> -ReferenceDatabase <base> [-ReferenceProfile <perfil>] [-TargetDatabase <base>] -InteractiveGit` |
| Volver a comparar | `plan-upgrade` con origen, destino y commit fijados, más `-ReplanReference -ExpectedPlanSha256 <huella> -InteractiveGit` |
| Leer y guardar decisiones | `review-upgrade -Plan <plan> [-InteractiveGit] [-Edit <lote.json>]`. El lote usa `edits` y, cuando cambian esas secciones, `dataSteps` con `dataStepsToken` o `catalogSteps` con `catalogStepsToken`. |
| Previsualizar actualización | `test-upgrade -Plan <plan> -Preview [-KeepDraft]`. Devuelve el SQL y su huella. Con borrador persistido devuelve `draftId`. |
| Guardar o asociar actualización | `test-upgrade -Plan <plan> -SaveDraft <draftId> -ExpectedSha256 <huella> -ExpectedCheckoutSha256 <huella-o-absent> -InteractiveGit [-ReplaceEditedSql]`. DevTools reconoce el resultado `mode: saved`. |
| Ensayar actualización del checkout | `test-upgrade -Plan <plan> -UseCurrentSql -ExpectedSha256 <huella> [-Profile <perfil>] [-Stage] [-KeepTrialDatabase]`. Para reintentar Git, usa la huella aprobada con `-Stage`. |
| Crear la base de extracción | `30 -From <commit> -ToVersion <destino> -Database <catálogo> -Profile <perfil> -Seal` |
| Generar instalador | `build-install -From <commit> -Profile <perfil> -ReferenceDatabase <base> -PreparationReport <acta> -ExcludeCatalogs <lista-o-none> -GenerateOnly [-ToVersion <destino>] [-ExpectedSha256 <huella>] [-ReplaceEditedSql]` |
| Ensayar instalador del checkout | `build-install -From <commit> -ToVersion <destino> -Profile <perfil> -ExcludeCatalogs <lista-o-none> -UseCurrentSql -ExpectedSha256 <huella> [-PreparationReport <acta>] [-Stage] [-KeepTrialDatabase]`. El reintento de Git usa los mismos datos de versión, perfil y exclusiones con `-Stage` y reutiliza la entrega acreditada. |
| Preparar o sellar referencia | `30 -From <tag-o-commit> -Database <catálogo> [-Seal] [-Building] [-Profile <perfil>] [-ExpectedCommit <commit>] [-Remote <remoto>]` y `seal-reference -From <commit> -Database <catálogo> -PreparationReport <acta>` con las opciones de destino que correspondan. |
| Ensayar una entrega publicada | `test-published-delivery -Version <destino> -Kind <install-o-upgrade> [-Profile <perfil>] [-KeepTrialDatabase]` |
| Reiniciar preparación | `reset-preparation -Version <destino> -InteractiveGit [-DiscardPlan] [-ConfirmToken <token>]`. La consulta devuelve `reset` con rama, commit, acciones y token. La confirmación devuelve `appliedAt` y, cuando corresponde, `backup`. |

El lanzador agrega `-Result <json>` y lee el resultado estructurado aunque el comando termine con error. Para las operaciones desacopladas de SQL agrega `-ProgressJson`. Las acciones de actualización e instalación permiten la autenticación Git con `-InteractiveGit`. Las etapas llegan por stderr como `[ETAPA] <json>` con `sequence`, `stage`, `status`, `message` y `details`. DevTools conserva la salida de consola y recupera el seguimiento al reabrir.

### Estado y acreditación

- `delivery-status` devuelve identidad de rama y versión, `publication.status`, plan y origen, huellas actuales y de generación, resultado del ensayo y estado del índice. Incluye un objeto `installation` con su propio estado y validación. DevTools usa `current` y `stagedCurrent` para distinguir el archivo vigente de una revisión anterior en el índice.
- El resultado de ensayo distingue `trial.ok` de `git.status`. Si SQL aprueba y Git falla, la interfaz muestra el diagnóstico y ofrece reintentar el agregado. En éxito muestra la rama y los archivos agregados. Para instalación, `validation` identifica la base de extracción, la huella ensayada y las diferencias de esquema, permisos o datos iniciales.
- Core protege las versiones publicadas y verifica las huellas antes de acreditar o agregar los archivos. Ante un estado de publicación desconocido, DevTools muestra el diagnóstico y bloquea las acciones de escritura.

[Guía de uso](../README.md#planes-de-actualización) · [Pantalla de consolidación](../AlgoritmoDevTools.UI/Paginas/PlanesDeActualizacionPagina.razor) · [Integración con Core](../AlgoritmoDevTools.Integrations.SoftCerealCore/Actualizaciones/PlanesDeActualizacionService.cs) · [Pruebas del contrato](../AlgoritmoDevTools.Integrations.SoftCerealCore.Test/PlanesDeActualizacionTest.cs)
