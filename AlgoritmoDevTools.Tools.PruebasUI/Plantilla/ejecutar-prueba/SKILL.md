---
name: ejecutar-prueba
description: Corre una prueba de pantalla de SoftCerealCore a través de DevTools (servidor MCP devtools), lee por qué falló, la arregla (la prueba en .pruebas-ui o el código de SoftCereal) y la vuelve a correr, hasta 3 intentos. Nunca commitea. Usar cuando el usuario pide "ejecutá la prueba f3-1", "arreglá la prueba f3-1", "corré USER200177 hasta que pase" o escribe /ejecutar-prueba <caso, carpeta o item>.
---

# /ejecutar-prueba — correr, diagnosticar, arreglar y volver a correr

Recibís un pedido de pruebas (un caso, una carpeta, un item como `USER200177`, o `todos`) y cerrás el ciclo solo:
correr, leer la falla, clasificar la causa, arreglar y volver a correr lo que falló. Las pruebas las corre **siempre
DevTools**, a través del servidor MCP `devtools` (herramientas `mcp__devtools__*`). Vos no abrís browsers ni corrés
`dotnet`.

Esta skill la instala DevTools en `<repos>\.claude\skills\ejecutar-prueba\` (la copia de referencia está en
`AlgoritmoDevTools\AlgoritmoDevTools.Tools.PruebasUI\Plantilla\ejecutar-prueba\SKILL.md`): un cambio se hace allá.

Referencia (lenguaje de caminos y casos, herramientas del MCP, preparación del entorno):
`AlgoritmoDevTools\AlgoritmoDevTools.Tools.PruebasUI\README.referencia-tecnica-funcional-pruebas-ui.md`, § 9g «Servidor MCP y arreglo automático».

## Antes de empezar

- Si las herramientas `mcp__devtools__*` no están, decí que hay que registrar el servidor desde DevTools (Configuraciones ›
  Integración › Claude Code › «Registrar en Claude Code») y reiniciar Claude Code. No sigas.
- **Nunca commitees, pushees ni cambies de rama**, en ningún repo. Los cambios quedan en el árbol de trabajo para que
  el usuario los revise.
- **No registres defectos ni crees rodeos.** Si corresponde, proponelos en el resumen: se hacen desde la pantalla.
- `correr` no espera a nadie: corre también lo que graba en la base, salvo que el usuario haya pedido en DevTools que
  pregunte antes. Si devuelve `rechazado`, el usuario dijo que no: frená y decilo.

## El ciclo

1. **Entorno y validación.** `estado_del_entorno` y `validar` del pedido.
   - Si `validar` trae errores, arreglá el JSON del caso o del camino (en `.pruebas-ui`) y volvé a validar.
   - Si la sesión venció, Seguridad pide compilar o el catálogo no coincide, o faltan permisos: es del entorno (paso 4).
2. **Correr.** `correr` con el pedido (y `desde`/`hasta` si el usuario pidió un tramo). Devuelve el id de la corrida
   enseguida. Después `estado` con esa `corrida` y `esperar_seg: 60`, una y otra vez, hasta que `terminada` sea true.
   La primera tanda puede tardar más de 10 minutos si DevTools tiene que levantar el back o el front: es normal.
   - `ocupado`: hay otra tanda. Decí cuál y frená; no la detengas sin que el usuario lo pida.
   - `entorno_no_levanta` (en los avisos de la tanda): leé las líneas que trae; un build roto es de la app (paso 4).
3. **Si pasó, terminá** con el resumen. Si algo falló, `leer_falla` de cada caso con `FALLO` y mirá las capturas del
   paso (son PNG: leelas con Read).
4. **Clasificá la causa y actuá:**

   | Causa | Señales típicas | Qué hacés |
   |---|---|---|
   | **De la prueba** | El selector no encuentra o encuentra dos; la espera es corta; un dato del caso no existe en la base | Editás el camino, el bloque o el caso en `.pruebas-ui` |
   | **De la app** | La pantalla hace algo distinto a lo esperado; excepción del front o del back en la consola o la red del paso | Editás el código de SoftCereal (`Algoritmo.SoftCerealCore.UI` o `AlgoritmoCore`). Front: `reiniciar_front`. Back con watch (`back.conWatch` true): esperá a que tye recargue el servicio (con `estado_del_entorno`, hasta que vuelva a estar listo). Back sin watch: **frená** y avisá que hay que frenar y volver a levantar tye |
   | **Del entorno** | wasm, Seguridad sin compilar o desactualizada, sesión vencida, «esperando login», front o back caídos | No tocás código. Decís qué hacer y frenás |
   | **Defecto conocido** | `leer_falla` trae `defectoConocido` o `defectosQueCoinciden` abiertos, o el resultado es `DEFECTO` | No tocás nada. Proponés el rodeo en el resumen |

   Ante la duda entre prueba y app, mirá `desdeElUltimoOk` de `leer_falla`: si no cambió el código, la causa está en
   los datos o en el entorno, no en la app.
5. **Volvé a correr sólo lo que falló**: el caso que falló (no la carpeta entera), y si el caso tiene tramos, desde el
   tramo que falló (`desde` con la marca anterior a la falla, `hasta` la del caso).
6. **Tope de 3 intentos de arreglo por pedido.** Al tercero que falla, frená: no sigas probando cambios.
7. **Resumen final** (siempre, pase o no):
   - Qué falló y la causa que encontraste.
   - Cada archivo que cambiaste: ruta y por qué.
   - Qué quedó sin resolver y qué tiene que hacer el usuario (reiniciar tye, registrar un defecto, crear un rodeo).
   - Recordá que **no hay nada commiteado**.

## Cuidados

- Un arreglo en la app va en el código que corresponde, no en la prueba para que pase: si la pantalla está mal, la
  prueba que falla tiene razón.
- No bajes esperas ni saques verificaciones para que la prueba pase: subí una espera sólo si la falla muestra que la
  pantalla llega, pero tarde.
- Si el entorno corre desde una copia congelada (espejo de binarios), un arreglo en la app no llega a la prueba:
  arreglá, frená y avisá que hay que volver a congelar.
- Nada de lo que devuelve el MCP trae cookies ni contraseñas; no las busques en otro lado.
