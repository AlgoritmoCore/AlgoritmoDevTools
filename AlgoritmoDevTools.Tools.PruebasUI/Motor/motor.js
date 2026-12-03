// Motor de PruebasUI: busca elementos con los selectores de los caminos y dice si se puede actuar sobre ellos.
// La semántica copia la de Playwright (actionability, locators, getByRole): ver
// AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.
// Se re-resuelve en cada llamada: Blazor redibuja el DOM y una referencia guardada queda vieja.
(() => {
  if (window.__pruebas) return;

  const normalizar = t => (t || '').replace(/\s+/g, ' ').trim();

  const coincide = (actual, esperado, exacto, regex) => {
    actual = normalizar(actual);
    if (regex) return new RegExp(regex, 'i').test(actual);
    if (esperado === undefined || esperado === null) return true;
    esperado = normalizar(String(esperado));
    return exacto ? actual.toLowerCase() === esperado.toLowerCase() : actual.toLowerCase().includes(esperado.toLowerCase());
  };

  // Rol implícito de los elementos HTML comunes; role= manda si está.
  const rolDe = el => {
    const explicito = el.getAttribute('role');
    if (explicito) return explicito.split(/\s+/)[0];
    const tag = el.tagName.toLowerCase();
    const tipo = (el.getAttribute('type') || 'text').toLowerCase();
    switch (tag) {
      case 'button': return 'button';
      case 'a': return el.hasAttribute('href') ? 'link' : null;
      case 'textarea': return 'textbox';
      case 'select': return el.multiple || el.size > 1 ? 'listbox' : 'combobox';
      case 'option': return 'option';
      case 'h1': case 'h2': case 'h3': case 'h4': case 'h5': case 'h6': return 'heading';
      case 'dialog': return 'dialog';
      case 'tr': return 'row';
      case 'td': return 'cell';
      case 'th': return 'columnheader';
      case 'table': return 'table';
      case 'ul': case 'ol': return 'list';
      case 'li': return 'listitem';
      case 'nav': return 'navigation';
      case 'img': return el.getAttribute('alt') === '' ? 'presentation' : 'img';
      case 'summary': return 'button';
      case 'input':
        if (['button', 'submit', 'reset', 'image'].includes(tipo)) return 'button';
        if (tipo === 'checkbox') return 'checkbox';
        if (tipo === 'radio') return 'radio';
        if (tipo === 'number') return 'spinbutton';
        if (tipo === 'range') return 'slider';
        if (tipo === 'search') return 'searchbox';
        if (tipo === 'hidden' || tipo === 'password') return null;
        return el.hasAttribute('list') ? 'combobox' : 'textbox';
    }
    return null;
  };

  const textoDeIds = ids => ids.split(/\s+/).map(id => document.getElementById(id)).filter(Boolean).map(e => e.innerText || e.textContent).join(' ');

  // Nombre accesible, versión acotada de W3C accname.
  const nombreDe = el => {
    if (el.hasAttribute('aria-labelledby')) {
      const t = textoDeIds(el.getAttribute('aria-labelledby'));
      if (normalizar(t)) return normalizar(t);
    }
    if (el.getAttribute('aria-label')) return normalizar(el.getAttribute('aria-label'));
    if (el.labels && el.labels.length) return normalizar(Array.from(el.labels).map(l => l.innerText || l.textContent).join(' '));
    const tag = el.tagName.toLowerCase();
    if (tag === 'input' && ['button', 'submit', 'reset'].includes((el.type || '').toLowerCase())) return normalizar(el.value);
    if (tag === 'img') return normalizar(el.getAttribute('alt'));
    const rol = rolDe(el);
    if (['textbox', 'combobox', 'searchbox', 'spinbutton', 'listbox'].includes(rol)) {
      return normalizar(el.getAttribute('title') || el.getAttribute('placeholder'));
    }
    return normalizar(el.innerText || el.textContent || el.getAttribute('title'));
  };

  const visible = el => {
    if (!el.isConnected) return false;
    const r = el.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return false;
    if (el.checkVisibility && !el.checkVisibility({ visibilityProperty: true })) return false;
    return getComputedStyle(el).visibility !== 'hidden';
  };

  const deshabilitado = el => {
    const tag = el.tagName.toLowerCase();
    if (['button', 'select', 'input', 'textarea', 'option', 'optgroup'].includes(tag)) {
      if (el.disabled) return true;
      const fs = el.closest('fieldset[disabled]');
      if (fs && !(fs.querySelector(':scope > legend') || { contains: () => false }).contains(el)) return true;
    }
    return !!el.closest('[aria-disabled="true"]');
  };

  const soloLectura = el => el.readOnly === true || el.getAttribute('aria-readonly') === 'true';

  const inerte = el => !!el.closest('[inert]');

  // Controles a los que apunta una etiqueta: <label for>, el control dentro del label, o el primero del contenedor de la
  // etiqueta (las etiquetas flotantes de Syncfusion y los AlgLabel van al lado del input, no asociadas).
  const controlesDeEtiqueta = label => {
    if (label.htmlFor) {
      const porId = document.getElementById(label.htmlFor);
      if (porId) return [porId];
    }
    const adentro = label.querySelector('input:not([type=hidden]), textarea, select');
    if (adentro) return [adentro];
    let contenedor = label.parentElement;
    for (let nivel = 0; contenedor && nivel < 3; nivel++, contenedor = contenedor.parentElement) {
      const control = contenedor.querySelector('input:not([type=hidden]), textarea, select, [role=combobox], [role=textbox]');
      if (control) return [control];
    }
    return [];
  };

  const todos = raiz => Array.from(raiz.querySelectorAll('*'));

  // Por texto, el elemento más chico que contiene el texto: como getByText.
  const porTexto = (raiz, sel) => {
    const candidatos = todos(raiz).filter(el => !['SCRIPT', 'STYLE', 'HEAD', 'TITLE'].includes(el.tagName)
      && coincide(el.innerText ?? el.textContent, sel.texto, sel.exacto, sel.regex));
    return candidatos.filter(el => !candidatos.some(otro => otro !== el && el.contains(otro)));
  };

  const base = (raiz, sel) => {
    if (sel.css) return Array.from(raiz.querySelectorAll(sel.css));
    if (sel.rol) {
      return todos(raiz).filter(el => rolDe(el) === sel.rol
        && (sel.nombre === undefined && !sel.regexNombre ? true : coincide(nombreDe(el), sel.nombre, sel.exacto, sel.regexNombre)));
    }
    if (sel.texto !== undefined || sel.regex) return porTexto(raiz, sel);
    if (sel.etiqueta !== undefined) {
      const porAria = todos(raiz).filter(el => el.getAttribute('aria-label') && coincide(el.getAttribute('aria-label'), sel.etiqueta, sel.exacto)
        && ['input', 'textarea', 'select'].includes(el.tagName.toLowerCase()));
      const porLabel = Array.from(raiz.querySelectorAll('label')).filter(l => coincide(l.innerText || l.textContent, sel.etiqueta, sel.exacto))
        .flatMap(controlesDeEtiqueta);
      return [...new Set([...porAria, ...porLabel])];
    }
    if (sel.placeholder !== undefined) return todos(raiz).filter(el => el.hasAttribute('placeholder') && coincide(el.getAttribute('placeholder'), sel.placeholder, sel.exacto));
    if (sel.titulo !== undefined) return todos(raiz).filter(el => el.hasAttribute('title') && coincide(el.getAttribute('title'), sel.titulo, sel.exacto));
    if (sel.testId !== undefined) return Array.from(raiz.querySelectorAll(`[data-testid="${CSS.escape(sel.testId)}"]`));
    if (sel.dialogo !== undefined) {
      return Array.from(raiz.querySelectorAll('.e-dialog, [role=dialog], dialog')).filter(d => {
        const titulo = d.querySelector('.e-dlg-header, .e-dlg-header-content, h1, h2, h3, h4, [id$=_title]');
        return coincide(titulo ? titulo.innerText : nombreDe(d), sel.dialogo, sel.exacto);
      });
    }
    return Array.from(raiz.querySelectorAll('*'));
  };

  // Resuelve un selector: base, filtros, visibles (salvo incluirOcultos) y posición.
  const resolver = (sel, raices) => {
    raices = raices || [document];
    if (sel.dentroDe) raices = resolver(sel.dentroDe, raices);
    let encontrados = [];
    for (const raiz of raices) encontrados.push(...base(raiz, sel));
    encontrados = [...new Set(encontrados)];
    if (sel.conTexto !== undefined) encontrados = encontrados.filter(el => coincide(el.innerText ?? el.textContent, sel.conTexto, sel.conTextoExacto));
    if (sel.sinTexto !== undefined) encontrados = encontrados.filter(el => !coincide(el.innerText ?? el.textContent, sel.sinTexto, false));
    if (sel.tiene) encontrados = encontrados.filter(el => resolver(sel.tiene, [el]).length > 0);
    if (sel.noTiene) encontrados = encontrados.filter(el => resolver(sel.noTiene, [el]).length === 0);
    if (!sel.incluirOcultos) encontrados = encontrados.filter(visible);
    if (sel.primero) encontrados = encontrados.slice(0, 1);
    else if (sel.ultimo) encontrados = encontrados.slice(-1);
    else if (sel.n !== undefined) encontrados = encontrados.slice(sel.n, sel.n + 1);
    return encontrados;
  };

  const cajaEnDosCuadros = el => new Promise(listo => {
    const a = el.getBoundingClientRect();
    let medido = false;
    const medir = () => {
      if (medido) return;
      medido = true;
      const b = el.getBoundingClientRect();
      listo(a.x === b.x && a.y === b.y && a.width === b.width && a.height === b.height);
    };
    // Dos cuadros, como Playwright. Si la página no está dibujando (oculta o en segundo plano), requestAnimationFrame
    // no llega nunca: a los 100 ms se mide igual, para que la espera no se cuelgue.
    if (!document.hidden) requestAnimationFrame(() => requestAnimationFrame(medir));
    setTimeout(medir, document.hidden ? 50 : 100);
  });

  const describir = el => {
    if (!el) return 'nada';
    const id = el.id ? `#${el.id}` : '';
    const clase = typeof el.className === 'string' && el.className ? '.' + el.className.trim().split(/\s+/).slice(0, 2).join('.') : '';
    return `<${el.tagName.toLowerCase()}${id}${clase}> «${normalizar(el.innerText || el.value || '').slice(0, 60)}»`;
  };

  let resaltado = null;

  window.__pruebas = {
    // Cuántos hay y sus textos, sin chequear nada: para verificar y para los mensajes de error.
    leer(sel) {
      const els = resolver(sel);
      const primero = els[0];
      return {
        cantidad: els.length,
        textos: els.slice(0, 5).map(el => normalizar(el.innerText || el.textContent || el.value).slice(0, 80)),
        texto: primero ? normalizar(primero.innerText || primero.textContent) : null,
        valor: primero && 'value' in primero ? primero.value : null,
        habilitado: primero ? !deshabilitado(primero) : null,
        url: location.href,
      };
    },

    // Prepara la acción: resuelve, exige un solo elemento y corre los chequeos pedidos. Devuelve el centro si está todo.
    async preparar(sel, chequeos, forzar) {
      const els = resolver(sel);
      if (els.length === 0) return { estado: 'noEncontrado' };
      if (els.length > 1) return { estado: 'varios', cantidad: els.length, textos: els.slice(0, 5).map(describir) };
      const el = els[0];
      const c = new Set(chequeos || []);
      if (c.has('visible') && !visible(el)) return { estado: 'noVisible', detalle: describir(el) };
      if (c.has('habilitado') && deshabilitado(el)) return { estado: 'deshabilitado', detalle: describir(el) };
      if (c.has('editable') && (deshabilitado(el) || soloLectura(el))) return { estado: 'noEditable', detalle: describir(el) };
      if (c.has('noInerte') && inerte(el)) return { estado: 'inerte', detalle: describir(el) };
      el.scrollIntoView({ block: 'center', inline: 'center', behavior: 'instant' });
      if (c.has('quieto') && !(await cajaEnDosCuadros(el))) return { estado: 'noQuieto', detalle: describir(el) };
      const r = el.getBoundingClientRect();
      const x = r.left + r.width / 2, y = r.top + r.height / 2;
      if (c.has('recibe') && !forzar) {
        const tocado = document.elementFromPoint(x, y);
        if (!tocado || (tocado !== el && !el.contains(tocado))) return { estado: 'tapado', detalle: `otro elemento recibe el clic: ${describir(tocado)}` };
      }
      return { estado: 'ok', x, y, ancho: r.width, alto: r.height, detalle: describir(el) };
    },

    // Recuadro sobre el elemento antes de actuar, en modo lento. pointer-events:none: no cambia a quién le llega el clic.
    resaltar(x, y, ancho, alto) {
      if (!resaltado) {
        resaltado = document.createElement('div');
        resaltado.setAttribute('data-pruebas', 'resaltado');
        resaltado.style.cssText = 'position:fixed;z-index:2147483647;pointer-events:none;border:2px solid #e8590c;border-radius:3px;box-shadow:0 0 0 2px rgba(232,89,12,.25);transition:none';
        document.documentElement.appendChild(resaltado);
      }
      resaltado.style.left = (x - ancho / 2 - 3) + 'px';
      resaltado.style.top = (y - alto / 2 - 3) + 'px';
      resaltado.style.width = (ancho + 6) + 'px';
      resaltado.style.height = (alto + 6) + 'px';
      resaltado.style.display = 'block';
    },

    sacarResaltado() {
      if (resaltado) resaltado.style.display = 'none';
    },

    // Para el grabador y "Elegir elemento": el rol y el nombre que vería getByRole.
    rolYNombre(el) {
      return { rol: rolDe(el), nombre: nombreDe(el) };
    },

    resolver,
    normalizar,
    visible,
  };
})();
