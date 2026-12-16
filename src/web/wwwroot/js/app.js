// Interop mínimo de la app web (Fase 1). Sin dependencias.
window.sisWeb = {
  reducirMovimiento: function () {
    return window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  },
  // Entrega 2: el seguimiento del pedido solo consulta con la pestaña visible.
  visible: function () {
    return document.visibilityState !== 'hidden';
  }
};

// Tema: ?tema=pos usa el rojo del POS WPF; ?tema=comida vuelve a la paleta cálida. Se recuerda en este navegador.
(function () {
  try {
    var pedido = new URLSearchParams(window.location.search).get('tema');
    if (pedido) { window.localStorage.setItem('sisweb.tema', pedido); }
    if (window.localStorage.getItem('sisweb.tema') === 'pos') {
      document.documentElement.setAttribute('data-tema', 'pos');
    }
  } catch (e) { /* almacenamiento bloqueado: se usa el tema por defecto */ }
})();

// Efecto de onda al tocar un botón (se desactiva con prefers-reduced-motion).
document.addEventListener('pointerdown', function (e) {
  var boton = e.target.closest ? e.target.closest('.btn') : null;
  if (!boton || boton.disabled || window.sisWeb.reducirMovimiento()) { return; }
  var r = boton.getBoundingClientRect();
  var d = Math.max(r.width, r.height);
  var onda = document.createElement('span');
  onda.className = 'ripple';
  onda.style.cssText = 'width:' + d + 'px;height:' + d + 'px;left:' + (e.clientX - r.left - d / 2) + 'px;top:' + (e.clientY - r.top - d / 2) + 'px';
  boton.appendChild(onda);
  window.setTimeout(function () { if (onda.parentNode) { onda.parentNode.removeChild(onda); } }, 600);
});
