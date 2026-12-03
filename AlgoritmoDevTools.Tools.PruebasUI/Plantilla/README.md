# .pruebas-ui

Las pruebas de pantalla de SoftCerealCore: cómo se recorre cada pantalla (**caminos** y **bloques**) y con qué datos
(**casos**). Las corre la herramienta **Pruebas de pantalla** de DevTools, sobre el Edge instalado y sin ventana, con un
panel en vivo que se incrusta, se separa o se oculta.

El diseño completo (el motor, el lenguaje de caminos, las acciones nativas, las trampas verificadas) está en
`AlgoritmoDevTools/AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md`. Este README
es para quien escribe casos.

## Estructura

```
Caminos\<Dominio>\<UF>\<Pantalla>.camino.json   un recorrido por pantalla, con su sección "datos"
Caminos\<Dominio>\<UF>\sql\*.sql                 los "buscar" de esos datos (valores reales de la base local)
Caminos\_grabaciones\                           lo que deja el grabador, sin repasar
Bloques\<Tema>\<Bloque>.bloque.json             piezas que usan varios caminos (CVT/ElegirCuenta...)
Casos\<Dominio>\<UF>\<CasoDeUso>\*.json          la regresión; el item, en "items"
Casos\<Dominio>\<UF>\Base\                       los casos de base de la pantalla
Casos\_items\<ITEM>\                             lo de cada item, con su COBERTURA.md (no entra en "todos")
Defectos\                                       defectos que no son del item (ver Defectos\README.md)
esquemas\                                       para que VS Code autocomplete y marque errores
pruebas.json                                    la app, los tiempos, la base y el navegador
```

Va en la carpeta de repos, al lado de `AlgoritmoCore` y `Algoritmo.SoftCerealCore.UI`. Si no existe, DevTools la crea
con esta estructura al abrir Pruebas de pantalla, y también instala la skill `/caso-prueba` en
`<repos>\.claude\skills\caso-prueba\`, que es donde la ve Claude Code abierto en la carpeta de repos.

## Un caso nuevo

- **Con Claude Code abierto en la carpeta de repos:** `/caso-prueba remito de ventas a El Tejar desde un pedido, hasta el ítem,
  para USER200177`. La skill lee los `datos` del camino, busca valores reales en la base, escribe el JSON, lo anota en
  el `COBERTURA.md` del item y lo valida. No corre nada: se corre desde DevTools.
- **A mano:** copiar el caso más parecido y cambiarle los datos. VS Code marca lo que no valida contra el esquema;
  DevTools marca lo que no valida contra los `datos` del camino.
- **Pantalla sin camino:** la skill `/caso-prueba` arma un camino **borrador** leyendo el código de la pantalla en el
  repo de la UI (`"borrador": true`, por tramos) y un caso que no graba. Se corre tramo por tramo desde DevTools, se
  ajusta y recién ahí se le saca `"borrador"`. Si la pantalla es muy dinámica, grabarla desde DevTools (Pruebas de
  pantalla › Grabar) y revisarla antes de guardar.

## Reglas

- **Cada corrida que graba, graba de verdad en la base local.** Lo que no graba es `"repetible": true`.
- Los números de pendientes son de la base de cada uno: se buscan con los `.sql` de `buscar`, nunca se copian de otro
  caso. Siempre con la seguridad por fila en bypass.
- Datos de siempre (El Tejar, Agropecuaria Patricios, Agrupación Fortines, Atanor; Cipermetrina, Glifosato, Urea), pero
  cada caso de una tanda cambia algo respecto de los otros. Dos casos que graban no comparten pendiente.
- Lo grabado no se borra. Sin nombres personales en los casos.
- Los nombres de caso no se repiten en todo `Casos\`: el historial reconoce cada caso por su nombre.
- Un caso está probado cuando pasa dos veces seguidas con el mismo código, una con *Aislado*. Si graba, además el
  camino vigiló los errores posteriores al commit y lo grabado se controló con el SELECT del `COBERTURA.md`.
