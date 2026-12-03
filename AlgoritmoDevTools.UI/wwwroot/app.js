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


/*
  Pruebas de pantalla: el panel en vivo. Los cuadros del browser de pruebas llegan como JPEG en base64
  y se ponen directo en la imagen: pasarlos por el dibujado de Blazor recargaría el diff con cada cuadro.
  Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.
*/
window.devtools.anchoDe = function (elemento) {
    return elemento ? Math.round(elemento.getBoundingClientRect().width) : 0;
};

// Avisa al panel en vivo cuando cambia su ancho (ventana agrandada, divisor, ventana separada), en píxeles reales
// de la pantalla, para que pida cuadros de ese tamaño. Espera a que el cambio se asiente para no reiniciar el
// screencast en cada paso del arrastre.
window.devtools.observarAncho = function (elemento, componente) {
    if (!elemento || elemento.dataset.observado || !window.ResizeObserver) return;
    elemento.dataset.observado = '1';
    var espera = null;
    var ultimo = 0;
    new ResizeObserver(function (entradas) {
        var ancho = Math.round(entradas[0].contentRect.width * (window.devicePixelRatio || 1));
        if (!ancho || Math.abs(ancho - ultimo) < 16) return;
        clearTimeout(espera);
        espera = setTimeout(function () {
            ultimo = ancho;
            componente.invokeMethodAsync('AnchoCambiado', ancho).catch(function () { });
        }, 250);
    }).observe(elemento);
};

// Control manual del panel en vivo: con data-control="1", el mouse sobre la imagen y el teclado con el foco en el
// panel van al browser de pruebas. La posición se manda de 0 a 1 sobre la parte de la imagen que se ve (object-fit:
// contain deja franjas a los costados o arriba y abajo); el servicio la pasa a coordenadas de la página. Los eventos
// se encadenan para que lleguen en el orden en que pasaron.
window.devtools.armarControlManual = function (pantalla, idImagen, componente) {
    if (!pantalla || pantalla.dataset.controlArmado) return;
    pantalla.dataset.controlArmado = '1';
    var cola = Promise.resolve();
    var ultimoMovimiento = 0;

    function activo() { return pantalla.dataset.control === '1'; }
    function enviar(metodo, args) {
        cola = cola.then(function () {
            return componente.invokeMethodAsync.apply(componente, [metodo].concat(args)).catch(function () { });
        });
    }
    function modificadores(e) { return (e.altKey ? 1 : 0) | (e.ctrlKey ? 2 : 0) | (e.metaKey ? 4 : 0) | (e.shiftKey ? 8 : 0); }
    function boton(e) { return ['left', 'middle', 'right'][e.button] || 'none'; }
    function posicion(e) {
        var imagen = document.getElementById(idImagen);
        if (!imagen || !imagen.naturalWidth) return null;
        var r = imagen.getBoundingClientRect();
        var escala = Math.min(r.width / imagen.naturalWidth, r.height / imagen.naturalHeight);
        var ancho = imagen.naturalWidth * escala, alto = imagen.naturalHeight * escala;
        var fx = (e.clientX - (r.left + (r.width - ancho) / 2)) / ancho;
        var fy = (e.clientY - (r.top + (r.height - alto) / 2)) / alto;
        return fx < 0 || fy < 0 || fx > 1 || fy > 1 ? null : [fx, fy];
    }
    function raton(tipo, e, clics, dx, dy) {
        var p = posicion(e);
        if (!p) return false;
        enviar('Raton', [tipo, p[0], p[1], tipo === 'mouseMoved' ? 'none' : boton(e), e.buttons, clics, modificadores(e), dx || 0, dy || 0]);
        return true;
    }

    pantalla.addEventListener('mousedown', function (e) {
        if (!activo()) return;
        e.preventDefault();
        pantalla.focus();
        raton('mousePressed', e, e.detail || 1);
    });
    pantalla.addEventListener('mouseup', function (e) {
        if (!activo()) return;
        e.preventDefault();
        raton('mouseReleased', e, e.detail || 1);
    });
    pantalla.addEventListener('mousemove', function (e) {
        if (!activo()) return;
        var ahora = Date.now();
        if (ahora - ultimoMovimiento < 40 && !e.buttons) return;
        ultimoMovimiento = ahora;
        raton('mouseMoved', e, 0);
    });
    pantalla.addEventListener('wheel', function (e) {
        if (!activo()) return;
        if (raton('mouseWheel', e, 0, e.deltaX, e.deltaY)) e.preventDefault();
    }, { passive: false });
    pantalla.addEventListener('contextmenu', function (e) { if (activo()) e.preventDefault(); });
    pantalla.addEventListener('dragstart', function (e) { if (activo()) e.preventDefault(); });

    function tecla(baja, e) {
        if (!activo()) return;
        e.preventDefault();
        var escribe = baja && e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey;
        var texto = escribe ? e.key : (baja && e.key === 'Enter' ? '\r' : null);
        enviar('Tecla', [baja, e.key, e.code, e.keyCode || 0, texto, modificadores(e)]);
    }
    pantalla.addEventListener('keydown', function (e) { tecla(true, e); });
    pantalla.addEventListener('keyup', function (e) { tecla(false, e); });
};

window.devtools.mostrarCuadro = function (id, base64) {
    var imagen = document.getElementById(id);
    if (imagen) imagen.src = 'data:image/jpeg;base64,' + base64;
};

// El divisor entre la pantalla de Pruebas de pantalla y el panel: arrastrarlo cambia el ancho del panel, y
// al soltar se le avisa al componente para que lo guarde y pida los cuadros del ancho nuevo.
window.devtools.armarDivisor = function (divisor, panel, componente) {
    if (!divisor || !panel || divisor.dataset.armado) return;
    divisor.dataset.armado = '1';
    divisor.addEventListener('mousedown', function (evento) {
        if (evento.button !== 0) return;
        evento.preventDefault();
        var inicioX = evento.clientX;
        var inicioAncho = panel.getBoundingClientRect().width;
        function mover(e) {
            var ancho = Math.max(320, Math.min(window.innerWidth - 420, inicioAncho + (inicioX - e.clientX)));
            panel.style.width = ancho + 'px';
        }
        function soltar() {
            document.removeEventListener('mousemove', mover);
            document.removeEventListener('mouseup', soltar);
            componente.invokeMethodAsync('AnchoDelPanelCambiado', Math.round(panel.getBoundingClientRect().width));
        }
        document.addEventListener('mousemove', mover);
        document.addEventListener('mouseup', soltar);
    });
};
