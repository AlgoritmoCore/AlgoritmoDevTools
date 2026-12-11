// Lo poco que no se puede resolver desde Blazor.
window.devtools = window.devtools || {};

/*
  Deja las casillas que mandan sobre otras en el estado intermedio —ni tildada ni vacía—, que es el
  que avisa que ahí adentro hay algunos elegidos y otros no.

  Va por acá y no desde el componente porque "intermedio" no es un atributo del HTML: es una
  propiedad que sólo existe en el elemento ya creado, así que no hay forma de pedirla desde el
  marcado. El componente deja escrito data-parcial y esto lo traduce después de cada dibujado.
*/
window.devtools.sincronizarParciales = function () {
    document.querySelectorAll('input[type=checkbox][data-parcial]').forEach(function (casilla) {
        casilla.indeterminate = casilla.getAttribute('data-parcial') === 'true';
    });
};


// La barra del entorno no tiene marco, asi que arrastrarla no lo hace Windows solo. Tampoco sirve
// el hit-test del formulario: el visor ocupa toda la ventana y se queda con el mouse. Entonces la
// pagina avisa que se empezo a arrastrar desde la zona de agarre y el host se encarga del resto,
// que es el mismo camino que usa la franja de archivos arrastrados.
//
// Colapsada, la pestana entera es zona de agarre: se la puede llevar a donde no moleste. Que un
// clic sin movimiento la despliegue lo resuelve el host comparando la posicion antes y despues,
// porque el arrastre lo maneja Windows con su bucle modal y el clic no vuelve aca.
document.addEventListener('mousedown', function (evento) {
    if (evento.button !== 0) return;
    if (!evento.target.closest('.barra-agarre, .barra-solapa')) return;

    if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage('barra:mover');
    }
});


/*
  Tooltip con el formato de la aplicación para todo lo que tiene `title` (botones, íconos, combos,
  casillas). El globo del sistema sale con su demora y su aspecto de Windows y desentona con los de
  la navegación y los signos de pregunta (data-tooltip), que siguen el tema.

  El texto se mueve de `title` a `data-titulo` al pasar el mouse, así el del sistema no aparece
  encima. Si Blazor vuelve a escribir `title` (cambió el texto), se toma ese en el próximo paso.
  Se dibuja en un solo elemento fijo al documento: dentro de un grupo de botones con overflow
  oculto un ::after quedaría recortado.

  La barra del entorno queda con el del sistema: su ventana mide lo que la barra y el globo no
  tendría dónde dibujarse.
*/
(function () {
    var globo = null;
    var actual = null;

    function textoDe(elemento) {
        var titulo = elemento.getAttribute('title');
        if (titulo) {
            elemento.setAttribute('data-titulo', titulo);
            elemento.removeAttribute('title');
        }
        return elemento.getAttribute('data-titulo');
    }

    function mostrar(elemento) {
        var texto = textoDe(elemento);
        if (!texto) return;
        if (!globo) {
            globo = document.createElement('div');
            globo.className = 'tooltip-app';
            globo.setAttribute('role', 'tooltip');
        }
        // Dentro del contenedor del tema: ahí están --tooltip-fondo y el resto de los colores.
        var contenedor = elemento.closest('[data-tema]') || document.body;
        if (globo.parentNode !== contenedor) contenedor.appendChild(globo);
        globo.textContent = texto;
        globo.style.left = '0px';
        globo.style.top = '0px';
        globo.classList.add('visible');

        // Debajo del elemento y dentro de la ventana; si abajo no entra, arriba.
        var caja = elemento.getBoundingClientRect();
        var ancho = globo.offsetWidth, alto = globo.offsetHeight, margen = 8;
        var x = Math.min(Math.max(caja.left, margen), window.innerWidth - ancho - margen);
        var y = caja.bottom + 6;
        if (y + alto > window.innerHeight - margen) y = Math.max(caja.top - alto - 6, margen);
        globo.style.left = x + 'px';
        globo.style.top = y + 'px';
        actual = elemento;
    }

    function ocultar() {
        if (globo) globo.classList.remove('visible');
        actual = null;
    }

    document.addEventListener('mouseover', function (evento) {
        var elemento = evento.target.closest('[title], [data-titulo]');
        if (!elemento || elemento.closest('.barra, .barra-solapa, .barra-panel')) return;
        if (elemento !== actual) mostrar(elemento);
    });
    document.addEventListener('mouseout', function (evento) {
        if (actual && !actual.contains(evento.relatedTarget)) ocultar();
    });
    // Un clic suele cambiar la pantalla: el globo no se queda colgado sobre lo que vino después.
    document.addEventListener('mousedown', ocultar, true);
    document.addEventListener('scroll', ocultar, true);
})();
window.algPlanesDeActualizacion = (() => {
    const listeners = new Map();
    let ultimoId = 0;
    return {
        alVolver(referencia) {
            const id = String(++ultimoId);
            const volver = () => referencia.invokeMethodAsync('VolverAConsolidacion').catch(() => {});
            listeners.set(id, volver);
            window.addEventListener('focus', volver);
            return id;
        },
        quitar(id) {
            const volver = listeners.get(id);
            if (volver) window.removeEventListener('focus', volver);
            listeners.delete(id);
        }
    };
})();
