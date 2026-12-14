// Pictionary: the drawing canvas and the die's swipe.
//
// Points are kept as fractions (0 to 1) of the canvas, so every phone draws the same picture at its own size. The server keeps each
// team's strokes; a drawer's phone sends its pen points every 40 ms, and every other screen draws what the server relays. A viewer that
// misses something (or opens part way through) asks for the whole drawing again with mount().
window.pict = (function () {
  var FLUSH_MS = 40;
  var MAX_POINTS_PER_SEND = 300;

  function ensure(el) {
    var st = el._pict;
    if (st) return st;
    st = el._pict = {
      el: el, ctx: null, round: -1, strokes: [], w: 0, h: 0,
      color: '#111111', width: 0.012, ref: null, drawing: null, buffer: [], timer: null, nextId: 1,
      observer: null, handlers: null
    };
    if (window.ResizeObserver) {
      st.observer = new ResizeObserver(function () { fit(st); redraw(st); });
      st.observer.observe(el);
    }
    fit(st);
    return st;
  }

  // Match the canvas's pixel size to how big it is on screen (and the screen's sharpness).
  function fit(st) {
    var el = st.el;
    var dpr = Math.min(window.devicePixelRatio || 1, 3);
    var w = Math.max(1, Math.round(el.clientWidth * dpr));
    var h = Math.max(1, Math.round(el.clientHeight * dpr));
    if (el.width !== w || el.height !== h) { el.width = w; el.height = h; }
    st.w = el.width; st.h = el.height;
    st.ctx = el.getContext('2d');
  }

  function paper(st) {
    st.ctx.fillStyle = '#ffffff';
    st.ctx.fillRect(0, 0, st.w, st.h);
  }

  function pen(st, s) {
    var c = st.ctx;
    c.strokeStyle = s.color; c.fillStyle = s.color;
    c.lineWidth = Math.max(1, s.width * st.w);
    c.lineCap = 'round'; c.lineJoin = 'round';
  }

  // Draws the part of a stroke from point index `from` (0-based, in points) to its end.
  function drawStroke(st, s, from) {
    var xy = s.xy, n = xy.length / 2;
    if (n === 0) return;
    pen(st, s);
    var c = st.ctx;
    if (n === 1) {
      c.beginPath(); c.arc(xy[0] * st.w, xy[1] * st.h, c.lineWidth / 2, 0, Math.PI * 2); c.fill();
      return;
    }
    var start = Math.max(0, from - 1);
    c.beginPath();
    c.moveTo(xy[start * 2] * st.w, xy[start * 2 + 1] * st.h);
    for (var i = start + 1; i < n; i++) c.lineTo(xy[i * 2] * st.w, xy[i * 2 + 1] * st.h);
    c.stroke();
  }

  function redraw(st) {
    if (!st.ctx) return;
    paper(st);
    for (var i = 0; i < st.strokes.length; i++) drawStroke(st, st.strokes[i], 0);
  }

  function find(st, id) {
    for (var i = st.strokes.length - 1; i >= 0; i--) if (st.strokes[i].id === id) return st.strokes[i];
    return null;
  }

  // ---- showing a drawing ----

  // Replaces what is on the canvas with the server's drawing: [{id, color, width, xy:[...]}].
  function mount(el, round, strokes) {
    var st = ensure(el);
    fit(st);
    st.round = round;
    st.strokes = (strokes || []).map(function (s) { return { id: s.id, color: s.color, width: s.width, xy: s.xy.slice() }; });
    redraw(st);
  }

  // Applies one change the server relayed. Returns false when this canvas is out of step and should be mounted again.
  function apply(el, d) {
    var st = ensure(el);
    if (d.round !== st.round) return false;
    if (d.kind === 'clear') { st.strokes = []; redraw(st); return true; }
    if (d.kind === 'undo') {
      for (var i = st.strokes.length - 1; i >= 0; i--) if (st.strokes[i].id === d.strokeId) { st.strokes.splice(i, 1); break; }
      redraw(st);
      return true;
    }
    var s = find(st, d.strokeId);
    if (!s) {
      if (d.from !== 0) return false;
      s = { id: d.strokeId, color: d.color, width: d.width, xy: [] };
      st.strokes.push(s);
    }
    var have = s.xy.length;
    if (d.from > have) return false;
    var skip = have - d.from;
    if (skip >= d.xy.length) return true;
    var before = have / 2;
    for (var k = skip; k < d.xy.length; k++) s.xy.push(d.xy[k]);
    drawStroke(st, s, before);
    return true;
  }

  // ---- drawing ----

  function enable(el, ref, color, width) {
    var st = ensure(el);
    disable(el);
    st.ref = ref; st.color = color; st.width = width;
    fit(st);

    function point(e) {
      var r = el.getBoundingClientRect();
      return [Math.min(1, Math.max(0, (e.clientX - r.left) / r.width)), Math.min(1, Math.max(0, (e.clientY - r.top) / r.height))];
    }

    function begin(p) {
      flush();
      var s = { id: st.nextId++, color: st.color, width: st.width, xy: [p[0], p[1]], sentStart: false };
      st.strokes.push(s);
      st.drawing = s;
      st.buffer = [p[0], p[1]];
      drawStroke(st, s, 0);
      schedule();
    }

    function extend(p) {
      var s = st.drawing;
      if (!s) return;
      var n = s.xy.length / 2;
      s.xy.push(p[0], p[1]);
      st.buffer.push(p[0], p[1]);
      drawStroke(st, s, n);
    }

    function down(e) {
      if (e.pointerType === 'mouse' && e.button !== 0) return;
      if (e.pointerType === 'pen' && e.pressure === 0 && e.buttons === 0) return;
      e.preventDefault();
      try { el.setPointerCapture(e.pointerId); } catch (x) { }
      begin(point(e));
    }

    function move(e) {
      if (!st.drawing) return;
      e.preventDefault();
      var list = e.getCoalescedEvents ? e.getCoalescedEvents() : null;
      if (list && list.length) for (var i = 0; i < list.length; i++) extend(point(list[i]));
      else extend(point(e));
    }

    function up(e) {
      if (!st.drawing) return;
      e.preventDefault();
      st.drawing = null;
      flush();
    }

    function schedule() {
      if (st.timer) return;
      st.timer = setTimeout(function () { st.timer = null; flush(); if (st.drawing) schedule(); }, FLUSH_MS);
    }

    function flush() {
      if (!st.ref || st.buffer.length === 0) return;
      // A stroke is sent in pieces; the first piece says it is new. A long drag is cut into pieces the server will accept.
      var s = st.drawing || st.strokes[st.strokes.length - 1];
      if (!s) { st.buffer = []; return; }
      var all = st.buffer; st.buffer = [];
      for (var at = 0; at < all.length; at += MAX_POINTS_PER_SEND * 2) {
        var piece = all.slice(at, at + MAX_POINTS_PER_SEND * 2);
        var isStart = !s.sentStart;
        s.sentStart = true;
        st.ref.invokeMethodAsync('SendPoints', s.id, s.color, s.width, piece, isStart);
      }
    }

    st.handlers = { down: down, move: move, up: up, flush: flush, block: function (e) { e.preventDefault(); } };
    el.addEventListener('pointerdown', down);
    el.addEventListener('pointermove', move);
    el.addEventListener('pointerup', up);
    el.addEventListener('pointercancel', up);
    el.addEventListener('contextmenu', st.handlers.block);
    el.addEventListener('touchstart', st.handlers.block, { passive: false });
    el.addEventListener('touchmove', st.handlers.block, { passive: false });
  }

  function disable(el) {
    var st = el._pict;
    if (!st || !st.handlers) return;
    var h = st.handlers;
    el.removeEventListener('pointerdown', h.down);
    el.removeEventListener('pointermove', h.move);
    el.removeEventListener('pointerup', h.up);
    el.removeEventListener('pointercancel', h.up);
    el.removeEventListener('contextmenu', h.block);
    el.removeEventListener('touchstart', h.block);
    el.removeEventListener('touchmove', h.block);
    if (st.timer) { clearTimeout(st.timer); st.timer = null; }
    if (h.flush) h.flush();
    st.handlers = null; st.ref = null; st.drawing = null;
  }

  function setPen(el, color, width) {
    var st = ensure(el);
    st.color = color; st.width = width;
  }

  // The drawer's own canvas updates at once; these keep it in step with what they asked the server to do.
  function undoLocal(el) {
    var st = ensure(el);
    st.strokes.pop();
    redraw(st);
  }

  function clearLocal(el) {
    var st = ensure(el);
    st.strokes = [];
    redraw(st);
  }

  function dispose(el) {
    var st = el && el._pict;
    if (!st) return;
    disable(el);
    if (st.observer) st.observer.disconnect();
    el._pict = null;
  }

  // ---- the die: a swipe or a tap asks for a roll (the server picks the number) ----

  function watchSwipe(el, ref) {
    unwatchSwipe(el);
    var start = null;
    function down(e) { start = { x: e.clientX, y: e.clientY, t: Date.now(), fired: false }; try { el.setPointerCapture(e.pointerId); } catch (x) { } }
    function fire() { start.fired = true; ref.invokeMethodAsync('OnSwipe'); }
    function move(e) {
      if (!start || start.fired) return;
      var dx = e.clientX - start.x, dy = e.clientY - start.y;
      if (dx * dx + dy * dy > 30 * 30) fire();
    }
    function up() {
      if (start && !start.fired && Date.now() - start.t < 400) fire();
      start = null;
    }
    el._swipe = { down: down, move: move, up: up };
    el.addEventListener('pointerdown', down);
    el.addEventListener('pointermove', move);
    el.addEventListener('pointerup', up);
    el.addEventListener('pointercancel', function () { start = null; });
  }

  function unwatchSwipe(el) {
    var s = el && el._swipe;
    if (!s) return;
    el.removeEventListener('pointerdown', s.down);
    el.removeEventListener('pointermove', s.move);
    el.removeEventListener('pointerup', s.up);
    el._swipe = null;
  }

  return { mount: mount, apply: apply, enable: enable, disable: disable, setPen: setPen, undoLocal: undoLocal, clearLocal: clearLocal, dispose: dispose, watchSwipe: watchSwipe, unwatchSwipe: unwatchSwipe };
})();
