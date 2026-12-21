---
name: caso-prueba
description: Arma el JSON de un caso de prueba de pantalla de SoftCerealCore (carpeta .pruebas-ui) con todos los datos que pide su camino, buscados en la base local; si la pantalla no tiene camino, arma también un camino borrador leyendo el código de la pantalla. Usar cuando el usuario pide un caso nuevo en palabras ("un remito a El Tejar desde un pedido, hasta el ítem, para USER200177") o escribe /caso-prueba.
---

# /caso-prueba — un caso de prueba con datos reales

Armás un caso (`.pruebas-ui\Casos\...\<nombre>.json`) y, si la pantalla todavía no tiene camino, también su camino
borrador. **No corrés nada**: correr se hace desde DevTools (Pruebas de pantalla), donde se confirma lo que graba. El
pedido del usuario viene como argumento.

Esta skill la instala DevTools en `<repos>\.claude\skills\caso-prueba\` (la copia de referencia está en
`AlgoritmoDevTools\AlgoritmoDevTools.Tools.PruebasUI\Plantilla\caso-prueba\SKILL.md`): un cambio se hace allá.

Referencia del lenguaje (pasos, datos, selectores, acciones nativas):
`AlgoritmoDevTools\AlgoritmoDevTools.Tools.PruebasUI\README.referencia-tecnica-funcional-pruebas-ui.md`.

## Dónde está todo

Las rutas de esta skill son relativas a la carpeta de repos (donde está abierto Claude Code):

- `.pruebas-ui\` — las pruebas: `Caminos\`, `Bloques\`, `Casos\`, `Defectos\`, `esquemas\`, `pruebas.json`.
- `Algoritmo.SoftCerealCore.UI\` — el front, de donde salen los caminos nuevos (el de `repos.ui` en `pruebas.json`).

**Si `.pruebas-ui\` no existe**, decí que DevTools la crea con su estructura al abrir Pruebas de pantalla (o en
Instalación › Revisar) y, si el usuario no quiere esperar, creá vos las carpetas `Caminos`, `Bloques`, `Casos`,
`Defectos` y `esquemas` y un `pruebas.json` con `urlBase` `https://localhost:5590`, `repos.ui`
`..\\Algoritmo.SoftCerealCore.UI`, `repos.back` `..\\AlgoritmoCore` y `baseLocal` `localhost,1433` / `Algoritmo`. Los
esquemas los completa DevTools.

## Pasos, siempre en este orden

1. **Elegí el camino** por la pantalla pedida: buscalo en `.pruebas-ui\Caminos\<Dominio>\<UF>\*.camino.json` (las seis
   pantallas de Compras y Ventas son `OperacionCVT`, con el dato `pantalla`). **Si no hay camino para esa pantalla,
   armalo** siguiendo "Si la pantalla no tiene camino", más abajo, y seguí con el paso 2 sobre ese camino.
2. **Leé la sección `datos` del camino.** Es la única fuente de qué datos pide el caso: tipo, obligatorio, `requiereSi`,
   `valores` de las opciones y `buscar`. Los datos de los bloques que usa llegan por `con` desde los del camino.
3. **Mirá los casos que ya existen** en la carpeta destino y en `Base\` de esa UF. El caso nuevo cambia algo respecto de
   los otros (cuenta, producto granel / envasado / con partida, depósito, desde trámite o a mano) y su nombre no se
   repite en todo `.pruebas-ui\Casos\` (buscalo).
4. **Buscá valores reales** corriendo los `.sql` de `buscar` de cada dato con sqlcmd, contra la base de `pruebas.json`
   (`baseLocal`: el servidor y la base salen de ahí, no los supongas; cada máquina puede tener otra, como
   `AlgoritmoDev`), **siempre con la seguridad por fila en bypass** en la misma conexión:

   ```powershell
   $rls = "SET NOCOUNT ON; EXEC sp_set_session_context @key=N'GrupoEconomicoId', @value=-1; EXEC sp_set_session_context @key=N'EmpresaId', @value=-1;"
   Set-Content -Encoding utf8 "$env:TEMP\rls.sql" $rls
   sqlcmd -E -S "<baseLocal.servidor>" -d <baseLocal.base> -I -b -f 65001 -y 0 -i "$env:TEMP\rls.sql" -i ".pruebas-ui\Caminos\...\sql\pendientes-con-saldo.sql"
   ```

   Preferí las cuentas y productos de siempre (pedidos de El Tejar, Agropecuaria Patricios y Agrupación Fortines; compras
   a Atanor; Cipermetrina y Glifosato), pero con un pendiente que tenga saldo **hoy** en esta base. Dos casos que graban
   no comparten pendiente. Los números de pendientes son de la base de cada uno: **nunca los copies de otro caso**.
   Si sqlcmd no está, la base no contesta o la consulta no trae nada (puede ser otra base), decilo y no inventes valores.
5. **Escribí el JSON** (UTF-8) en la carpeta que corresponde:
   - `.pruebas-ui\Casos\_items\<ITEM>\Fase<N>\` mientras dura el item (sin "#": `USER200177\Fase2`), en la fase que
     se está desarrollando, con el prefijo `f<N>-` en el nombre. Si el usuario no dice la fase, preguntala; si el item
     todavía no tiene fases, la primera es `Fase1`. Un `.sql` que usan casos de varias fases va en la carpeta del item;
     uno de una sola fase, en la de la fase (se busca en la carpeta del caso y en las de arriba hasta la del item);
   - `.pruebas-ui\Casos\<Dominio>\<UF>\Base\` o `...\<CasoDeUso>\` si se pide para la regresión, con `"items"`.

   Nombre funcional con prefijo (`c2-recpro-desde-ocpro`); los que frenan antes que los que graban. Campos:
   - `camino`, `descripcion` **en Markdown** (ver abajo), `cp` si el item tiene plan de pruebas;
   - `hasta` con el tramo donde termina la prueba (sin `hasta` si llega al final). Si el camino tiene marcas `graba`,
     no hace falta cortarlo antes de grabar: «Sólo repetibles» frena en la primera marca, y `repetible` no se usa;
     sin marcas, `repetible: true` sólo si no graba ni consume pendientes;
   - `datos` sólo con claves que el camino declara; `esperado` (`mensajeItem`, `mensaje`, `sqlContiene`...) si aplica;
   - `sql` si la carpeta del item en `.planes\<ITEM> - <Título>\` tiene SQL de preparación (permisos, seeds,
     configuración) que la prueba necesita. **Listá los que encontraste y proponé cuáles y en qué tramo; no los agregues
     sin que el usuario confirme.** Cada entrada es `{ "tramo": "inicio", "archivo": "<nombre>.sql" }`: `inicio` corre
     antes de abrir la app y una marca `hasta` del camino, antes de los pasos de ese tramo. Corren cada vez que se llega
     al tramo, así que tienen que poder correrse más de una vez. Nunca los `*.Autorizacion.*.deploy.sql` (los cubre
     «Update database» de Seguridad) ni los de diagnóstico o borrado. Un caso con `sql` cuenta como que graba, salvo
     que todos los que alcanza estén marcados `"idempotente": true`. Esa marca es sólo para los que dejan la base igual
     al correrlos de nuevo y no tocan lo que la prueba controla (permisos, configuración); nunca para un alta, un
     borrado o algo que consume pendientes, aunque tenga `IF NOT EXISTS`.
   - **el permiso de SUADMIN, siempre y sin preguntar**, cuando la pantalla es un punto de menú nuevo del item o
     SUADMIN no la tiene asignada en la base local:
     `{ "tramo": "inicio", "archivo": "permiso-suadmin-<funcionalidad>.sql", "idempotente": true }` como primera entrada de `sql`. Es la única excepción a «no los agregues sin que el usuario confirme». Cómo armarlo,
     en «Permiso de SUADMIN para un punto de menú nuevo».
   La `descripcion` es **Markdown** dentro del string del JSON (los saltos de línea van como `\n`):
   - **primer párrafo**: una sola oración de hasta 160 caracteres con qué prueba y si graba. DevTools la muestra al lado
     del nombre del caso;
   - después, separadas por una línea en blanco, secciones `## ` con el detalle: qué prueba, de dónde sale cada dato
     **y su saldo** (una tabla Dato | Valor), hasta dónde corre y por qué, qué graba y qué consume, de qué otro caso
     depende, cómo se controla lo grabado. Listas y `código` para nombres de campos y valores. DevTools la muestra con
     formato desde el ícono que va al lado de la breve.
6. **Anotá el caso en el `COBERTURA.md` de su fase** (`_items\<ITEM>\Fase<N>\COBERTURA.md`; crealo si no existe): una
   fila con CP, caso, qué varía, si frena o graba y qué consume; y, si graba, el SELECT con que se controla lo que grabó.
   El `COBERTURA.md` de la carpeta del item guarda sólo lo común (pantalla, rama, camino, base de datos) y el orden entre
   fases; si no existe, crealo con eso y una línea por fase que diga qué cubre.
7. **Validá** el caso contra `.pruebas-ui\esquemas\caso.schema.json` y contra la sección `datos` del camino
   (obligatorios, tipos, `valores` de las opciones, `requiereSi`, ninguna clave de más, un `hasta` que el camino tenga,
   cada `sql` en `inicio` o en un tramo del camino y con un archivo que se encuentre en la carpeta del caso, en las de
   arriba hasta la del item, en el camino o, una sola vez, en la carpeta del item en `.planes`).
   Si no valida, corregilo antes de entregarlo.
8. **Entregá** la lista de archivos escritos y cómo correrlo: DevTools › Pruebas de pantalla › Casos, elegir el caso, la fase
   o la carpeta del item: la grilla muestra fases › casos › tramos y corre lo tildado o una fila sola. Si graba, recordá que la corrida graba de verdad en la base local.
   Si escribiste o reusaste un `permiso-suadmin-*.sql`, decilo en la lista con la funcionalidad que habilita y avisá
   que la primera corrida que lo asigna necesita una sesión nueva (ver la sección que sigue).

## Permiso de SUADMIN para un punto de menú nuevo

`CatalogoAutorizacion.json` crea la funcionalidad, sus acciones y la opción de menú, pero no la asigna a ningún rol: eso
es un dato de cada base (`Seguridad.RolFuncionalidadAccion`). Sin la asignación la opción existe pero no se ve, y el
caso falla al navegar al menú. Por eso todo caso de una pantalla nueva del item lleva el script que la habilita.

1. **Sacá el código de la funcionalidad del catálogo**, sin modificarlo:
   `AlgoritmoCore\Microservicios\Seguridad\Algoritmo.Seguridad.Infrastructure\DataBases\Seeding\Autorizacion\CatalogoAutorizacion.json`.
   Buscá la opción de menú cuyo `Destino` es la ruta de la pantalla (el `@page` del `.razor`, la que navega el camino):
   su `Funcionalidad` es el código (por ejemplo `ventas-generales.facturacion-de-fletes`). Si la ruta no está en el
   catálogo, decilo y no armes el script: la pantalla no tiene opción de menú en esa rama.
2. **Fijate si ya está asignada**, con la seguridad por fila en bypass:
   ```sql
   EXEC sp_set_session_context N'GrupoEconomicoId', -1; EXEC sp_set_session_context N'EmpresaId', -1;
   SELECT COUNT(*) FROM Seguridad.RolFuncionalidadAccion rfa
     JOIN Seguridad.FuncionalidadAccion fa ON fa.Id = rfa.FuncionalidadAccionId
     JOIN Seguridad.Funcionalidad f ON f.Id = fa.FuncionalidadId
     JOIN Seguridad.UsuarioRol ur ON ur.RolId = rfa.RolId
     JOIN Seguridad.Usuario u ON u.Id = ur.UsuarioId
    WHERE f.Codigo = N'<funcionalidad>' AND (u.Login = N'SUADMIN' OR u.Codigo = N'SUADMIN');
   ```
   Si la funcionalidad es nueva del item (aparece en el diff de la rama), el script va aunque hoy dé más de 0: otra
   base no la va a tener. Si es vieja y ya está asignada, no hace falta.
3. **Reusá o escribí el archivo** `permiso-suadmin-<funcionalidad sin el grupo>.sql` (por ejemplo
   `permiso-suadmin-facturacion-de-fletes.sql`) en la carpeta del item, `.pruebas-ui\Casos\_items\<ITEM>\`: es común a
   todas las fases y el caso lo encuentra subiendo desde la suya. Si ya existe ahí, reusalo. Si existe en la carpeta del
   item en `.planes`, copialo. Si no, escribilo con esta plantilla, cambiando sólo `@Funcionalidad`; una pantalla con
   más de una funcionalidad lleva un archivo por cada una.
4. **Agregalo al `sql` de cada caso de esa pantalla**, en `inicio`, primero y con `"idempotente": true`. No duplica y
   dice «Ya estaba» o «Asignada», así que corre en cada corrida sin daño. Por la marca no cuenta como que graba: el caso
   corre con «Sólo repetibles» igual que sin el script (el permiso corre y después frena en la primera marca `graba`).
5. **La primera vez que asigna hace falta una sesión nueva**: el menú se arma al iniciar sesión y DevTools reusa la
   sesión guardada. Después de la primera corrida que da «Asignada», descartá la sesión guardada (o usá «Dar permisos»
   en DevTools, que asigna y la descarta) y volvé a correr.

```sql
-- Base local: asigna la funcionalidad @Funcionalidad a los roles del usuario SUADMIN, para que vea su punto de menú.
-- CatalogoAutorizacion.json crea la funcionalidad y la opción de menú, pero no la asigna a ningún rol.
-- Idempotente. Después de la primera asignación hay que iniciar sesión de nuevo: el menú se arma al entrar.
-- Uso local: no va a la PR ni a producción.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Funcionalidad nvarchar(200) = N'<grupo>.<funcionalidad>';
DECLARE @Login nvarchar(100) = N'SUADMIN';

DECLARE @Grupos TABLE (GrupoEconomicoId int);
INSERT INTO @Grupos VALUES (1), (2), (3), (4), (5), (6), (7);

CREATE TABLE #Resultado (GrupoEconomicoId int, Rol nvarchar(100) COLLATE DATABASE_DEFAULT, Accion nvarchar(100) COLLATE DATABASE_DEFAULT, Estado nvarchar(30) COLLATE DATABASE_DEFAULT);

DECLARE @ge int;
DECLARE cGe CURSOR LOCAL FAST_FORWARD FOR SELECT GrupoEconomicoId FROM @Grupos;
OPEN cGe;
FETCH NEXT FROM cGe INTO @ge;
WHILE @@FETCH_STATUS = 0
BEGIN
    EXEC sp_set_session_context N'GrupoEconomicoId', @ge;
    EXEC sp_set_session_context N'EmpresaId', NULL;

    DECLARE @FuncionalidadId int = (SELECT Id FROM Seguridad.Funcionalidad WHERE Codigo = @Funcionalidad);

    IF @FuncionalidadId IS NOT NULL
    BEGIN
        BEGIN TRANSACTION;

        INSERT INTO #Resultado (GrupoEconomicoId, Rol, Accion, Estado)
        SELECT @ge, r.Codigo, ISNULL(fa.AccionEstandar, CAST(fa.AccionId AS nvarchar(20))),
               CASE WHEN EXISTS (SELECT 1 FROM Seguridad.RolFuncionalidadAccion x WHERE x.RolId = r.Id AND x.FuncionalidadAccionId = fa.Id)
                    THEN N'Ya estaba' ELSE N'Asignada' END
          FROM Seguridad.Usuario u
          JOIN Seguridad.UsuarioRol ur ON ur.UsuarioId = u.Id
          JOIN Seguridad.Rol r ON r.Id = ur.RolId
          CROSS JOIN Seguridad.FuncionalidadAccion fa
         WHERE (u.Login = @Login OR u.Codigo = @Login)
           AND fa.FuncionalidadId = @FuncionalidadId;

        INSERT INTO Seguridad.RolFuncionalidadAccion (RolId, FuncionalidadAccionId)
        SELECT DISTINCT r.Id, fa.Id
          FROM Seguridad.Usuario u
          JOIN Seguridad.UsuarioRol ur ON ur.UsuarioId = u.Id
          JOIN Seguridad.Rol r ON r.Id = ur.RolId
          CROSS JOIN Seguridad.FuncionalidadAccion fa
         WHERE (u.Login = @Login OR u.Codigo = @Login)
           AND fa.FuncionalidadId = @FuncionalidadId
           AND NOT EXISTS (SELECT 1 FROM Seguridad.RolFuncionalidadAccion x WHERE x.RolId = r.Id AND x.FuncionalidadAccionId = fa.Id);

        COMMIT;
    END

    FETCH NEXT FROM cGe INTO @ge;
END
CLOSE cGe; DEALLOCATE cGe;

EXEC sp_set_session_context N'GrupoEconomicoId', NULL;

IF NOT EXISTS (SELECT 1 FROM #Resultado)
    PRINT N'No se asignó nada: revisar que exista la funcionalidad ' + @Funcionalidad + N' y el usuario ' + @Login + N'.';

SELECT GrupoEconomicoId AS GE, Rol, Accion, Estado FROM #Resultado ORDER BY GE, Rol, Accion;

DROP TABLE #Resultado;
```

## Si la pantalla no tiene camino: armarlo desde el código

El camino sale del código de la pantalla, no de la imaginación.

1. **Ubicá la pantalla** en el front: `Algoritmo.SoftCerealCore.UI\Dominios\<Dominio>\View\Unidades Funcionales\<UF>\*.razor`
   y su ViewModel en `...\Dominios\<Dominio>\ModelViewModel\Unidades Funcionales\<UF>\`. Leé antes los `.md` de esas
   carpetas: suelen tener mapeada la pantalla. La ruta sale del `@page` (o de la entrada del menú que la abre).
2. **Reusá lo que ya existe**: los bloques de `.pruebas-ui\Bloques\` (por ejemplo `CVT/ElegirCuenta`, `CVT/CargarNumero`)
   y los pasos y selectores de los caminos de la misma UF o de pantallas parecidas. Un bloque nuevo sólo si la pieza la
   van a usar dos pantallas.
3. **Elegí los selectores con lo que dice el código**, en el orden del motor: `rol` + `nombre` para botones, `etiqueta`
   con el texto del rótulo (`AlgLabel`, `Label`, la etiqueta flotante de Syncfusion), y `css` con ids de la pantalla
   (`input[id$='-Cuenta']`) sólo si no alcanza. Nunca ids generados (`grid_123456`) ni guids. Lo que se elige con doble clic (el árbol
   de `AlgJerarquiaItemSelectorDialog`) va con `dobleClic`. Los combos de Syncfusion (`AlgComboBox`, `SfDropDownList`)
   van con `elegir`; los buscadores (`AlgSearch*`) con `buscar`; los numéricos con
   `numero`; las fechas con `fecha`. Si un texto de la pantalla sale de un recurso (`T(...)`), buscá el texto real en
   `SoftCerealCore.resx`.
4. **Declará todos los datos** que el camino lee en `datos` (tipo, obligatorio, `descripcion`) y, para los que tienen
   valores en la base (cuentas, productos, pendientes), un `.sql` de `buscar` en
   `.pruebas-ui\Caminos\<Dominio>\<UF>\sql\` con las columnas reales (consultá `INFORMATION_SCHEMA.COLUMNS`; no inventes
   nombres de tablas ni columnas).
5. **Partilo en tramos** con `hasta` (cabecera, items, item...), con `paso` antes de cada tramo y `esperar: quieto`
   después de cada acción que va al back. Si graba, que termine con `VerificarGrabado` y `VigilarErroresPosteriores`.
   **Poné una marca `{ "graba": "<qué graba>" }` justo antes de cada acción que graba** (aceptar, grabar, confirmar un
   borrado), dentro del `si` si sólo graba esa rama: con «Sólo repetibles» el caso frena ahí, bien. No pongas
   `tramosQueNoGraban`: con marcas no se usa.
6. **Declará `efectos`** (qué lee y qué escribe), con el mismo criterio que los caminos de la misma UF.
7. **Marcalo `"borrador": true`** y empezá la `descripcion` con "Borrador armado desde el código: falta correrlo por
   tramos." Va en `.pruebas-ui\Caminos\<Dominio>\<UF>\<Pantalla>.camino.json`.
8. **Validalo** contra `.pruebas-ui\esquemas\camino.schema.json` y que cada `{dato}` que usa esté en `datos`.

El caso que armes para un camino borrador **no graba**: va con el `hasta` del primer tramo y `repetible: true`, aunque el
pedido sea grabar. Decile al usuario que lo corra desde DevTools tramo por tramo (cambiando el `hasta`), que ajuste lo
que falle y que recién ahí saque `"borrador"` y arme casos que graben.

Si la pantalla es muy dinámica y el código no alcanza para saber qué hay en ella (se arma con datos del back, o la
mitad es JavaScript), decilo y proponé grabarla desde DevTools (Pruebas de pantalla › Grabar) en lugar de adivinar.

## Reglas

- SQL local siempre con la seguridad por fila en bypass.
- Datos habituales pero variados; dos casos que graban no comparten pendiente.
- Lo grabado no se borra.
- Sin nombres personales en los casos ni en las descripciones.
- No cambies caminos ni bloques que ya existen y no son borrador: si al caso le falta algo que el camino no sabe hacer,
  decilo. Sí podés crear un camino nuevo (borrador) para una pantalla que no tiene.
- Si el caso va a tropezar con un defecto registrado en `.pruebas-ui\Defectos\` que no es del item, no lo esquives con
  otros datos: mirá si el paso del camino ya tiene su rodeo (`"siDefecto": { "DI-nnn": ... }`) y, si no, decilo. El
  rodeo lo agrega el desarrollador.
- No uses `_pruebas-ui` (la herramienta vieja): todo va en `.pruebas-ui`.
