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
   - `.pruebas-ui\Casos\_items\<ITEM>\` mientras dura el item (sin "#": `USER200177`);
   - `.pruebas-ui\Casos\<Dominio>\<UF>\Base\` o `...\<CasoDeUso>\` si se pide para la regresión, con `"items"`.

   Nombre funcional con prefijo (`c2-recpro-desde-ocpro`); los que frenan antes que los que graban. Campos:
   - `camino`, `descripcion` **en Markdown** (ver abajo), `cp` si el item tiene plan de pruebas;
   - `hasta` con el tramo donde termina la prueba (sin `hasta` si llega al final). Si el camino tiene marcas `graba`,
     no hace falta cortarlo antes de grabar: «Sólo repetibles» frena en la primera marca, y `repetible` no se usa;
     sin marcas, `repetible: true` sólo si no graba ni consume pendientes;
   - `datos` sólo con claves que el camino declara; `esperado` (`mensajeItem`, `mensaje`, `sqlContiene`...) si aplica.
   La `descripcion` es **Markdown** dentro del string del JSON (los saltos de línea van como `\n`):
   - **primer párrafo**: una sola oración de hasta 160 caracteres con qué prueba y si graba. DevTools la muestra al lado
     del nombre del caso;
   - después, separadas por una línea en blanco, secciones `## ` con el detalle: qué prueba, de dónde sale cada dato
     **y su saldo** (una tabla Dato | Valor), hasta dónde corre y por qué, qué graba y qué consume, de qué otro caso
     depende, cómo se controla lo grabado. Listas y `código` para nombres de campos y valores. DevTools la muestra con
     formato desde el ícono que va al lado de la breve.
6. **Anotá el caso en el `COBERTURA.md` del item** (crealo si no existe): una fila con CP, caso, qué varía, si frena o
   graba y qué consume; y, si graba, el SELECT con que se controla lo que grabó.
7. **Validá** el caso contra `.pruebas-ui\esquemas\caso.schema.json` y contra la sección `datos` del camino
   (obligatorios, tipos, `valores` de las opciones, `requiereSi`, ninguna clave de más, un `hasta` que el camino tenga).
   Si no valida, corregilo antes de entregarlo.
8. **Entregá** la lista de archivos escritos y cómo correrlo: DevTools › Pruebas de pantalla › Casos, elegir el caso (o
   la carpeta del item) y Correr. Si graba, recordá que la corrida graba de verdad en la base local.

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
