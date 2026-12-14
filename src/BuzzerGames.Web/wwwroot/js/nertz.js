// Nertz on a phone: drag a card (or a run of cards) from where it is onto a work pile.
// Taps and double-taps are still handled by the page itself; this only starts once a finger has moved a few pixels,
// and then it swallows the click that would follow so the drop doesn't also count as a tap.
window.nertzDrag = (function () {
  var ref = null, drag = null, installed = false;
  var THRESHOLD = 8;

  function sourceOf(target) {
    var el = target.closest && target.closest('[data-src]');
    return el && el.closest('.nz-phone') ? el : null;
  }

  // The work pile a drop at this point means: the column under the finger, or the nearest one when the finger is anywhere
  // in the work area (so a drop that is a little to the side still lands).
  function pileAt(x, y) {
    var dock = document.querySelector('.nz-dock');
    var cols = document.querySelectorAll('.nz-col[data-pile]');
    if (!cols.length) return -1;
    var limit = dock ? dock.getBoundingClientRect().top : window.innerHeight;
    if (y > limit) return -1;
    var best = -1, bestD = 1e9;
    cols.forEach(function (c) {
      var r = c.getBoundingClientRect(), cx = r.left + r.width / 2, d = Math.abs(x - cx);
      if (d < bestD) { bestD = d; best = parseInt(c.getAttribute('data-pile'), 10); }
    });
    var first = cols[0].getBoundingClientRect(), last = cols[cols.length - 1].getBoundingClientRect();
    if (x < first.left - first.width * .6 || x > last.right + last.width * .6) return -1;
    return best;
  }

  function cardsFor(el) {
    var src = el.getAttribute('data-src').split(':');
    if (src[0] !== 'W') return [el];
    // a run: this card and everything below it in the pile
    var out = [], n = el;
    while (n) { if (n.hasAttribute && n.hasAttribute('data-src')) out.push(n); n = n.nextElementSibling; }
    return out;
  }

  function begin(e, el) {
    var els = cardsFor(el);
    var first = el.getBoundingClientRect();
    var ghost = document.createElement('div');
    ghost.className = 'nz-ghost nz-phone';
    ghost.style.cssText = 'position:fixed;left:0;top:0;width:' + first.width + 'px;pointer-events:none;z-index:1000;';
    var probe = document.querySelector('.nz-phone');
    if (probe) ghost.style.setProperty('--cw', first.width + 'px');
    var off = els.length > 1 ? (els[1].getBoundingClientRect().top - first.top) : 0;
    els.forEach(function (n, i) {
      var c = n.querySelector('.nz-card');
      if (!c) return;
      var copy = c.cloneNode(true);
      copy.classList.remove('sel');
      copy.style.cssText = 'position:absolute;left:0;width:100%;top:' + (i * off) + 'px;';
      ghost.appendChild(copy);
      n.classList.add('nz-dragging');
    });
    var phone = document.querySelector('.nz-phone');
    (phone ? phone : document.body).appendChild(ghost);
    drag.ghost = ghost; drag.els = els; drag.dx = e.clientX - first.left; drag.dy = e.clientY - first.top;
    place(e);
  }

  function place(e) {
    if (!drag.ghost) return;
    drag.ghost.style.transform = 'translate(' + (e.clientX - drag.dx) + 'px,' + (e.clientY - drag.dy) + 'px) scale(1.06)';
    var p = pileAt(e.clientX, e.clientY);
    document.querySelectorAll('.nz-col.drop').forEach(function (c) { c.classList.remove('drop'); });
    if (p >= 0) { var c = document.querySelector('.nz-col[data-pile="' + p + '"]'); if (c) c.classList.add('drop'); }
  }

  function finish(e, cancelled) {
    if (!drag) return;
    var d = drag; drag = null;
    document.removeEventListener('pointermove', onMove, true);
    document.removeEventListener('pointerup', onUp, true);
    document.removeEventListener('pointercancel', onCancel, true);
    if (!d.ghost) return;          // never became a drag: let the tap through
    d.ghost.remove();
    d.els.forEach(function (n) { n.classList.remove('nz-dragging'); });
    document.querySelectorAll('.nz-col.drop').forEach(function (c) { c.classList.remove('drop'); });
    // the click that follows a drag must not count as a tap
    var stop = function (ev) { ev.stopPropagation(); ev.preventDefault(); };
    document.addEventListener('click', stop, { capture: true, once: true });
    setTimeout(function () { document.removeEventListener('click', stop, true); }, 400);
    if (cancelled || !ref) return;
    var p = pileAt(e.clientX, e.clientY);
    if (p >= 0) ref.invokeMethodAsync('DragDrop', d.src, p);
  }

  function onMove(e) {
    if (!drag || e.pointerId !== drag.id) return;
    if (!drag.ghost) {
      if (Math.abs(e.clientX - drag.x) + Math.abs(e.clientY - drag.y) < THRESHOLD) return;
      begin(e, drag.el);
    }
    e.preventDefault();
    place(e);
  }
  function onUp(e) { if (drag && e.pointerId === drag.id) finish(e, false); }
  function onCancel(e) { if (drag && e.pointerId === drag.id) finish(e, true); }

  function onDown(e) {
    if (drag || (e.pointerType === 'mouse' && e.button !== 0)) return;
    var el = sourceOf(e.target);
    if (!el || document.querySelector('.nz-table.locked')) return;
    drag = { id: e.pointerId, el: el, src: el.getAttribute('data-src'), x: e.clientX, y: e.clientY, ghost: null };
    document.addEventListener('pointermove', onMove, { capture: true, passive: false });
    document.addEventListener('pointerup', onUp, true);
    document.addEventListener('pointercancel', onCancel, true);
  }

  return {
    init: function (dotNetRef) {
      ref = dotNetRef;
      if (!installed) { document.addEventListener('pointerdown', onDown, true); installed = true; }
    },
    dispose: function () { ref = null; }
  };
})();
