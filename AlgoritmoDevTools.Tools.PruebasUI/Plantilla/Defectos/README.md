# Defectos que no son del item

Registro de trabajo de los defectos que aparecen probando un item pero **no son de ese item**: del framework de UI o del
backend compartido, de un componente compartido, de un recurso que falta o de otro desarrollo ya integrado. No se
arreglan en el item. El TP sigue siendo el registro oficial: acá se trabaja el defecto hasta que se avisa y se
corrige, y se anota su número del TP cuando lo tenga.

Los bugs del propio item no van acá: van en el plan del item.

## Dónde va cada uno

Un archivo por defecto, con los nombres de dominio y UF del código (los mismos de `Caminos\` y `Casos\`):

```
Defectos\
  Frontend\
    Infraestructura\                        framework de UI y componentes compartidos (Alg*, MVVM, autorización)
    <Dominio>\<UF>\                         lo de una pantalla: OperacionesComerciales\OperacionesCVT
  Backend\
    Infraestructura\                        Shared: reglas, repositorios, eventos, UoW
    <Micro>\<UF>\                           Cereales\Aplicaciones, Cereales\MovimientoGranos, Interop\SENASA
```

El nombre del archivo es `DI-nnn-tema-corto.md`. El número es único en toda la carpeta: `PruebasUI.exe defectos` lista
todos, avisa si hay uno repetido y dice cuál es el próximo.

## Estados

| Estado | Cuándo |
|---|---|
| **sospecha** | se vio leyendo código o en un plan, sin reproducirlo |
| **reproducido** | una prueba lo reproduce (tiene caso de regresión o se vio en una corrida) |
| **avisado** | ya se le avisó a Facundo Piriz (o al autor, si es de una US) y quedó escrito en el TP |
| **corregido** | se corrigió: con el commit, y el caso de regresión pasa |

La línea **Estado:** empieza con uno de esos cuatro y sigue con el detalle (fechas, a quién se avisó, número del TP).

## Qué hacer cuando la herramienta muestra una ALERTA

1. Confirmar que no es del item: con el caso, con el código y con el commit que lo introdujo (`git log -S`). Si ya se
   corrigió en master, se deja escrito en el plan y en el TP del item y se pide re-test, sin escribir código.
2. Si la alerta dice **NUEVO**, o la falla es de un defecto que no tiene texto propio, registrarlo con «Registrar
   defecto» en la fila de la falla (En vivo o Historial y fallas): DevTools arma el archivo con el próximo número, la
   carpeta del camino y el texto que lo delata sacado del motivo, y deja para completar origen, alcance, propuesta y los
   textos. A mano, con el próximo número y la plantilla de abajo.
3. **Avisarle a Facundo Piriz** con el texto técnico y **dejarlo escrito en el TP** con el texto funcional (sin clases
   ni archivos). Los manda el desarrollador; Claude los deja redactados y no publica. Si el defecto es de una US y no del
   framework, alcanza con avisarle al que la hizo.
4. Dejar un caso de regresión con `"defectoConocido": "DI-nnn"` en `Casos\<Dominio>\<UF>\Defectos\`, que espere el
   comportamiento correcto: falla mientras el defecto siga y pasa cuando se corrija (la herramienta lo avisa).
5. No arreglarlo en el item, salvo que sea la causa del item: ahí se arregla acotado, con tests, y se avisa igual.
6. Si no deja seguir la prueba, rodearlo en el paso que falla del camino con `"siDefecto": { "DI-nnn": ... }` (un objeto
   con lo que cambia en el paso, como `{ "posicion": 1 }` para elegir la primera opción de un combo, o una lista de
   pasos). El rodeo corre sólo si el paso falla con el texto que lo delata y el defecto no está corregido.

Mientras el defecto no esté **corregido**, la falla que lo delata cuenta como **DEFECTO**, no como FALLO: no es una
falla nueva. Al pasarlo a corregido, el rodeo deja de correr y la misma falla vuelve a ser FALLO.

## Plantilla

```markdown
# DI-nnn · Título corto del defecto

- **Estado:** sospecha · detalle
- **Se detecta por:** `texto que lo delata en la falla o en la consola` (sólo si tiene un texto propio)
- **Síntoma:** qué ve el usuario.
- **Cómo se reproduce:** pantalla, datos y caso de regresión, si lo hay.
- **Origen:** archivo:línea y commit que lo introdujo.
- **Alcance:** qué otras pantallas o componentes tienen lo mismo.
- **Propuesta:** cómo se arreglaría.
- **Encontrado en:** item y fecha.
- **Texto para Facundo Piriz:** técnico, con archivos y commits.
- **Texto para el TP:** funcional, sin clases ni archivos.
```

La herramienta lee estos archivos: el número y el título salen del encabezado, la alerta muestra la línea **Estado:**, y
los textos entre comillas invertidas de **Se detecta por:** son los que la disparan. Un defecto sin texto propio (de
comportamiento) no se detecta solo: lo cubre su caso de regresión.
