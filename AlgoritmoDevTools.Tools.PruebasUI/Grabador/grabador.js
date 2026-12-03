// Grabador de PruebasUI: escucha lo que hace el desarrollador en la app y lo manda a DevTools como pasos del lenguaje
// de caminos. Elige el selector como el codegen de Playwright (rol + nombre, texto, etiqueta, placeholder, título,
// testId y recién al final css) y lo afina hasta que encuentre un solo elemento. Un combo de Syncfusion (abrir, filtrar
// y elegir) se graba como un solo "elegir". Nada que se tipee en un campo de contraseña sale de la página.
// Referencia: AlgoritmoDevTools.Tools.PruebasUI/README.referencia-tecnica-funcional-pruebas-ui.md.
(() => {
  if (window.__grabador || window.top !== window) return;
  const p = () => window.__pruebas;
  const enviar = paso => { try { window.__pruebasGrabar(JSON.stringify(paso)); } catch (e) { /* sin enlace todavía */ } };
  const esDeLaFranja = el => !!(el && el.closest && el.closest('[data-pruebas-franja]'));
  const esContrasenia = el => el && el.tagName === 'INPUT' && (el.type || '').toLowerCase() === 'password';
  const generado = id => !id || /\d{3,}|[0-9a-f]{8}-[0-9a-f]{4}|^e-|_(?:input|popup|options)/i.test(id);

  const unico = sel => { try { return p().resolver(sel).length === 1; } catch (e) { return false; } };

  // Los candidatos en el orden de Playwright; el primero que encuentra un solo elemento gana.
  const candidatos = el => {
    const lista = [];
    const { rol, nombre } = p().rolYNombre(el);
    if (rol && nombre && nombre.length <= 80) lista.push({ rol, nombre, exacto: true });
    const texto = p().normalizar(el.innerText || '');
    if (texto && texto.length <= 60 && !['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName)) lista.push({ texto, exacto: true });
    if (['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName)) {
      const etiqueta = etiquetaDe(el);
      if (etiqueta) lista.push({ etiqueta, exacto: true });
      if (el.placeholder) lista.push({ placeholder: el.placeholder, exacto: true });
    }
    if (el.title) lista.push({ titulo: el.title, exacto: true });
    if (el.dataset && el.dataset.testid) lista.push({ testId: el.dataset.testid });
    if (!generado(el.id)) lista.push({ css: '#' + CSS.escape(el.id) });
    const clases = typeof el.className === 'string' ? el.className.trim().split(/\s+/).filter(c => c && !/^e-(focus|active|hover|input-focus)/.test(c)).slice(0, 3) : [];
    lista.push({ css: el.tagName.toLowerCase() + clases.map(c => '.' + CSS.escape(c)).join('') });
    return lista;
  };

  // La etiqueta de un control: <label for>, el label que lo envuelve, o la etiqueta flotante de Syncfusion al lado.
  const etiquetaDe = el => {
    if (el.labels && el.labels.length) return p().normalizar(el.labels[0].innerText);
    if (el.getAttribute('aria-label')) return p().normalizar(el.getAttribute('aria-label'));
    let contenedor = el.parentElement;
    for (let n = 0; contenedor && n < 3; n++, contenedor = contenedor.parentElement) {
      const label = contenedor.querySelector('label');
      if (label && p().normalizar(label.innerText)) return p().normalizar(label.innerText);
    }
    return null;
  };

  // Lo que acota un selector que encuentra varios: el diálogo donde está, o la fila de la grilla.
  const acotadores = el => {
    const lista = [];
    const dialogo = el.closest('.e-dialog, [role=dialog], dialog');
    if (dialogo) {
      const titulo = dialogo.querySelector('.e-dlg-header, .e-dlg-header-content, h1, h2, h3, h4');
      if (titulo && p().normalizar(titulo.innerText)) lista.push({ dialogo: p().normalizar(titulo.innerText), exacto: true });
    }
    const fila = el.closest('tr');
    if (fila) {
      const celda = Array.from(fila.cells || []).map(c => p().normalizar(c.innerText)).find(t => t && t.length <= 40);
      if (celda) lista.push({ rol: 'row', tiene: { texto: celda, exacto: true } });
    }
    return lista;
  };

  const selectorDe = el => {
    const lista = candidatos(el);
    for (const sel of lista) if (unico(sel)) return sel;
    for (const acotador of acotadores(el)) {
      for (const sel of lista) {
        const acotado = Object.assign({}, sel, { dentroDe: acotador });
        if (unico(acotado)) return acotado;
      }
    }
    // Último recurso: el índice, que el desarrollador puede reemplazar en la revisión.
    const sel = lista[0];
    const todos = p().resolver(sel);
    return Object.assign({}, sel, { n: Math.max(0, todos.indexOf(el)) });
  };

  // El elemento "accionable" de un clic: el botón o el control, no el span o el ícono de adentro.
  const accionable = el => el.closest('button, a, [role=button], [role=tab], [role=menuitem], [role=option], li.e-list-item, input, select, textarea, summary, label, td, .e-ddl') || el;

  let comboPendiente = null;   // { selector } mientras el popup del combo está abierto
  let modo = null;             // null | 'elegir' | 'visible' | 'texto' | 'valor'
  let nombreDePaso = null;

  const pasoCon = obj => {
    if (nombreDePaso) { obj.paso = nombreDePaso; nombreDePaso = null; actualizarFranja(); }
    enviar(obj);
  };

  document.addEventListener('click', e => {
    if (esDeLaFranja(e.target) || !e.isTrusted) return;
    const el = accionable(e.target);
    if (modo) {
      e.preventDefault(); e.stopPropagation();
      const sel = selectorDe(el);
      if (modo === 'elegir') mostrar(`Selector: ${JSON.stringify(sel)}`);
      else if (modo === 'visible') pasoCon({ verificar: sel, visible: true });
      else if (modo === 'texto') pasoCon({ verificar: sel, texto: p().normalizar(el.innerText || el.value || '') });
      else if (modo === 'valor') pasoCon({ verificar: sel, valor: el.value ?? '' });
      cambiarModo(null);
      return;
    }
    const opcion = e.target.closest('.e-popup-open li.e-list-item');
    if (opcion) {
      const valor = p().normalizar(opcion.innerText);
      if (comboPendiente) { pasoCon({ elegir: comboPendiente.selector, valor, _tipo: comboPendiente.tipo }); comboPendiente = null; return; }
      pasoCon({ clic: selectorDe(opcion) });
      return;
    }
    const combo = e.target.closest('.e-ddl');
    if (combo && !combo.closest('.e-popup')) {
      const control = combo.querySelector('input:not([type=hidden])') || combo;
      comboPendiente = { selector: selectorDe(control), tipo: 'elegir' };
      return;
    }
    if (['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName)) return; // el valor se graba en "change"
    pasoCon({ clic: selectorDe(el) });
  }, true);

  // El doble clic llega como click, click y dblclick: se graba un "dobleClic" y la revisión saca los dos clics de antes.
  document.addEventListener('dblclick', e => {
    if (esDeLaFranja(e.target) || !e.isTrusted || modo) return;
    const el = accionable(e.target);
    if (['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName)) return;
    pasoCon({ dobleClic: selectorDe(el), _anularClics: 2 });
  }, true);

  document.addEventListener('change', e => {
    const el = e.target;
    if (esDeLaFranja(el) || !e.isTrusted || !['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName)) return;
    if (esContrasenia(el)) return;                       // nunca sale de la página
    if (el.closest('.e-popup')) return;                  // el filtro de un combo: el valor sale de la opción
    const sel = selectorDe(el);
    const valor = el.value ?? '';
    // Un buscador (AlgSearch) que eligió una opción ya quedó grabado como elegir; acá sólo los campos de texto.
    if (el.closest('.e-numerictextbox, .e-numeric')) pasoCon({ numero: sel, valor });
    else if (el.closest('.e-datepicker, .e-date-wrapper')) pasoCon({ fecha: sel, valor: valor.replace(/-/g, '/') });
    else if ((el.type || '').toLowerCase() === 'checkbox') pasoCon({ clic: sel });
    else pasoCon({ tipear: sel, valor });
  }, true);

  // Un buscador (AlgSearch): se tipea y se elige de la lista; se graba como "buscar".
  document.addEventListener('input', e => {
    const el = e.target;
    if (!e.isTrusted || esDeLaFranja(el) || esContrasenia(el) || el.tagName !== 'INPUT') return;
    if (el.closest('.e-autocomplete, .e-input-group') && (el.placeholder || '').toLowerCase().includes('caracteres')) {
      comboPendiente = { selector: selectorDe(el), tipo: 'buscar' };
    }
  }, true);

  document.addEventListener('keydown', e => {
    if (!e.isTrusted || esDeLaFranja(e.target) || esContrasenia(e.target)) return;
    if (e.key === 'Enter' || e.key === 'Escape') pasoCon({ tecla: e.key });
  }, true);

  // ── La franja ────────────────────────────────────────────────────────────────────────────────────────────────
  let franja, aviso;
  const cambiarModo = m => { modo = m; actualizarFranja(); };
  const mostrar = t => { if (aviso) aviso.textContent = t; };
  const actualizarFranja = () => {
    if (!franja) return;
    franja.querySelectorAll('button[data-modo]').forEach(b => b.style.outline = b.dataset.modo === modo ? '2px solid #e8590c' : '');
    mostrar(modo ? 'Hacé clic en el elemento.' : nombreDePaso ? `El próximo paso se llama «${nombreDePaso}».` : 'Grabando. Cerrá la ventana para terminar.');
  };
  const armarFranja = () => {
    if (franja || !document.body) return;
    franja = document.createElement('div');
    franja.setAttribute('data-pruebas-franja', '1');
    franja.style.cssText = 'position:fixed;z-index:2147483647;left:50%;bottom:10px;transform:translateX(-50%);display:flex;gap:6px;align-items:center;padding:6px 10px;background:#1f2622;color:#fff;font:12px sans-serif;border-radius:6px;box-shadow:0 2px 10px rgba(0,0,0,.35)';
    const boton = (texto, accion, m) => {
      const b = document.createElement('button');
      b.textContent = texto; if (m) b.dataset.modo = m;
      b.style.cssText = 'font:12px sans-serif;padding:3px 8px;border:0;border-radius:4px;background:#3a4540;color:#fff;cursor:pointer';
      b.addEventListener('click', ev => { ev.preventDefault(); ev.stopPropagation(); accion(); });
      franja.appendChild(b);
    };
    boton('Elegir elemento', () => cambiarModo(modo === 'elegir' ? null : 'elegir'), 'elegir');
    boton('Verificar visible', () => cambiarModo(modo === 'visible' ? null : 'visible'), 'visible');
    boton('Verificar texto', () => cambiarModo(modo === 'texto' ? null : 'texto'), 'texto');
    boton('Verificar valor', () => cambiarModo(modo === 'valor' ? null : 'valor'), 'valor');
    const entrada = document.createElement('input');
    entrada.placeholder = 'Nombre del próximo paso';
    entrada.style.cssText = 'font:12px sans-serif;padding:3px 6px;border:0;border-radius:4px;width:180px';
    entrada.addEventListener('keydown', ev => { if (ev.key === 'Enter') { nombreDePaso = entrada.value.trim() || null; entrada.value = ''; actualizarFranja(); } ev.stopPropagation(); });
    franja.appendChild(entrada);
    boton('Corte (hasta)', () => { const t = prompt('Nombre del tramo (hasta):'); if (t) enviar({ hasta: t }); });
    aviso = document.createElement('span');
    aviso.style.cssText = 'margin-left:6px;opacity:.85;max-width:420px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap';
    franja.appendChild(aviso);
    document.body.appendChild(franja);
    actualizarFranja();
  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', armarFranja); else armarFranja();
  new MutationObserver(() => { if (franja && !franja.isConnected) { franja = null; armarFranja(); } }).observe(document.documentElement, { childList: true, subtree: false });

  window.__grabador = { cambiarModo };
})();
