// Yahtzee in the browser: the dice stage (3D dice that tumble and bounce to the numbers the server rolled), the sounds, and shaking the phone.
//
// The server decides every roll. Everything here only draws it: a die is a cube whose final turn shows the rolled number on top, and
// the tumble before it is random spin that always ends at exactly that turn. Each screen picks its own landing spots.
//
// Tuning the phone gestures (everything is in the CONFIG block): SHAKE_DELTA is how hard a jolt must be to count as a shake,
// SHAKE_HITS how many jolts in SHAKE_WINDOW_MS make a shake. Once shaken, the dice are thrown as soon as the phone has had no
// movement of STILL_DELTA or more for STILL_MS. A finger can also grab the dice (or the cup) and slide up.
window.yz = (function () {
  var CONFIG = {
    SHAKE_DELTA: 7,            // change in acceleration (m/s^2) that counts as one shake jolt
    SHAKE_HITS: 4,             // jolts needed within the window to call it shaking
    SHAKE_WINDOW_MS: 900,
    MIN_HIT_GAP_MS: 70,
    STILL_DELTA: 3.5,          // anything gentler than this counts as holding still
    STILL_MS: 450,             // shaken, then this long holding still = the throw
    COOLDOWN_MS: 1500,
    CUP_GAIN: 6,               // how far the cup swings on screen for each unit of phone acceleration
    CUP_TRAVEL: 90,            // the most the cup moves sideways or up/down (px)
    CUP_TILT: 40,              // the most it tilts (degrees)
    SWIPE_PX: 45               // touch fallback: how far up to swipe the cup to throw
  };

  var stages = {};
  var audio = null;

  // ------------------------------------------------------------------ sound (made on the fly, no files)

  function ctx() {
    if (!audio) {
      var AC = window.AudioContext || window.webkitAudioContext;
      if (!AC) return null;
      try { audio = new AC(); } catch (e) { return null; }
    }
    if (audio.state === 'suspended') { try { audio.resume(); } catch (e) { } }
    return audio;
  }
  ['pointerdown', 'touchstart', 'click', 'keydown'].forEach(function (n) {
    window.addEventListener(n, function () { ctx(); }, { passive: true });
  });

  // one dice-on-wood click: a very short burst of band-passed noise
  function click(vol, pitch, delayMs) {
    var a = ctx();
    if (!a) return;
    var t0 = a.currentTime + (delayMs || 0) / 1000;
    var len = Math.floor(a.sampleRate * 0.035);
    var buf = a.createBuffer(1, len, a.sampleRate);
    var d = buf.getChannelData(0);
    for (var i = 0; i < len; i++) d[i] = (Math.random() * 2 - 1) * Math.pow(1 - i / len, 3);
    var src = a.createBufferSource(); src.buffer = buf;
    var f = a.createBiquadFilter(); f.type = 'bandpass'; f.frequency.value = pitch || 2600; f.Q.value = 1.2;
    var g = a.createGain(); g.gain.value = vol || 0.4;
    src.connect(f); f.connect(g); g.connect(a.destination);
    src.start(t0);
  }

  var rattleTimer = null;
  function rattle(on) {
    if (on && !rattleTimer) {
      rattleTimer = setInterval(function () { click(0.25 + Math.random() * 0.3, 1800 + Math.random() * 2600); }, 55);
    } else if (!on && rattleTimer) {
      clearInterval(rattleTimer); rattleTimer = null;
    }
  }

  // ------------------------------------------------------------------ the dice

  var PIPS = { 1: [4], 2: [0, 8], 3: [0, 4, 8], 4: [0, 2, 6, 8], 5: [0, 2, 4, 6, 8], 6: [0, 2, 3, 5, 6, 8] };
  // the turn that brings each number to the front, as [rotateX, rotateY]
  var FACE_TURN = { 1: [0, 0], 2: [-90, 0], 3: [0, -90], 4: [0, 90], 5: [90, 0], 6: [0, 180] };

  function buildDie(i) {
    var wrap = document.createElement('div');
    wrap.className = 'yz-die hidden';
    wrap.setAttribute('data-die', i);
    var cube = document.createElement('div');
    cube.className = 'yz-cube';
    for (var f = 1; f <= 6; f++) {
      var face = document.createElement('div');
      face.className = 'yz-face f' + f;
      for (var c = 0; c < 9; c++) {
        var cell = document.createElement('span');
        if (PIPS[f].indexOf(c) >= 0) cell.className = 'p';
        face.appendChild(cell);
      }
      cube.appendChild(face);
    }
    wrap.appendChild(cube);
    return wrap;
  }

  function pose(value, yaw, spin, p) {
    // spin = [x, y, z] extra full turns still to go (in degrees), p = how much of them is left (0 at rest)
    var t = FACE_TURN[value] || [0, 0];
    return 'rotateZ(' + (yaw + spin[2] * p) + 'deg) rotateX(' + (t[0] + spin[0] * p) + 'deg) rotateY(' + (t[1] + spin[1] * p) + 'deg)';
  }

  function size(s) { return s.el.getBoundingClientRect().width; }

  // choose landing spots (as fractions of the stage) that don't sit on top of each other
  function place(s, indexes) {
    var W = size(s), H = s.el.getBoundingClientRect().height, d = s.d;
    var mx = (d * 0.75) / W, my = (d * 0.75) / H;
    indexes.forEach(function (i) {
      var best = null;
      for (var tries = 0; tries < 60; tries++) {
        var fx = mx + Math.random() * (1 - 2 * mx), fy = my + Math.random() * (1 - 2 * my);
        var ok = true;
        for (var j = 0; j < s.dice.length; j++) {
          if (j === i || !s.pos[j]) continue;
          var dx = (fx - s.pos[j].x) * W, dy = (fy - s.pos[j].y) * H;
          if (Math.sqrt(dx * dx + dy * dy) < d * 1.45) { ok = false; break; }
        }
        if (ok) { best = { x: fx, y: fy }; break; }
        best = { x: fx, y: fy };
      }
      s.pos[i] = best;
      s.yaw[i] = Math.random() * 360;             // any angle, like real dice
    });
  }

  function layout(s) {
    var W = size(s);
    s.d = Math.max(34, Math.min(92, W / 7.2));
    s.el.style.setProperty('--d', s.d + 'px');
  }

  function setStill(s, i) {
    var w = s.dice[i];
    w.style.left = (s.pos[i].x * 100) + '%';
    w.style.top = (s.pos[i].y * 100) + '%';
    w.style.transform = 'translate(-50%, -50%)';
    w.firstChild.style.transform = pose(s.values[i], s.yaw[i], [0, 0, 0], 0);
  }

  function animate(s, i, value, withSound) {
    var w = s.dice[i], cube = w.firstChild;
    var W = size(s), H = s.el.getBoundingClientRect().height, d = s.d;
    var fx = s.pos[i].x, fy = s.pos[i].y, yaw = s.yaw[i];
    w.classList.remove('hidden');
    w.style.left = (fx * 100) + '%';
    w.style.top = (fy * 100) + '%';
    // the throw comes from the bottom of the screen
    var dx0 = (0.5 - fx) * W * 0.8 + (Math.random() - 0.5) * W * 0.25;
    var dy0 = (1.2 - fy) * H;
    var steps = [[0, 0, 1.75], [0.30, 0.60, 1.0], [0.42, 0.72, 1.28], [0.56, 0.84, 1.0], [0.66, 0.9, 1.12], [0.76, 0.95, 1.0], [0.86, 0.985, 1.04], [1, 1, 1]];
    var spin = [360 * (2 + Math.floor(Math.random() * 3)) * (Math.random() < .5 ? -1 : 1),
                360 * (2 + Math.floor(Math.random() * 3)) * (Math.random() < .5 ? -1 : 1),
                360 * (1 + Math.floor(Math.random() * 2)) * (Math.random() < .5 ? -1 : 1)];
    var moveFrames = [], spinFrames = [];
    steps.forEach(function (st, k) {
      var t = st[1], remain = 1 - st[0];
      var jx = k === 0 || k === steps.length - 1 ? 0 : (Math.random() - 0.5) * W * 0.05 * (1 - t);
      var dx = dx0 * (1 - t) + jx, dy = dy0 * (1 - t);
      moveFrames.push({ offset: st[0], transform: 'translate(-50%, -50%) translate(' + dx + 'px, ' + dy + 'px) scale(' + st[2] + ')', easing: 'cubic-bezier(.35,.1,.6,1)' });
      spinFrames.push({ offset: st[0], transform: pose(value, yaw, spin, remain * remain), easing: 'linear' });
    });
    var ms = 1650 + Math.random() * 500;
    s.anims.push(w.animate(moveFrames, { duration: ms, fill: 'forwards' }));
    s.anims.push(cube.animate(spinFrames, { duration: ms, fill: 'forwards' }));
    if (withSound) [0.30, 0.56, 0.76, 0.9].forEach(function (o, k) { click(0.35 - k * 0.07, 2000 + Math.random() * 1800, o * ms); });
    // when it has landed, keep it where it is without the animation holding on to it
    setTimeout(function () {
      if (s.token !== s.landing[i]) return;
      setStill(s, i);
      try { s.anims.forEach(function (a) { if (a.effect && (a.effect.target === w || a.effect.target === cube)) a.cancel(); }); } catch (e) { }
    }, ms + 40);
  }

  function ensure(id, count, classes) {
    var el = document.getElementById(id);
    if (!el) return null;
    var s = stages[id];
    if (s && s.el === el) return s;
    el.innerHTML = '';
    s = stages[id] = { el: el, dice: [], pos: [], yaw: [], values: [], seq: null, turnSeq: null, anims: [], landing: [], token: 0, ref: null, canHold: false, held: [], noClickUntil: 0 };
    for (var i = 0; i < count; i++) {
      var w = buildDie(i);
      if (classes && classes[i]) w.classList.add(classes[i]);
      el.appendChild(w); s.dice.push(w); s.values.push(0); s.yaw.push(0); s.held.push(false); s.landing.push(0);
    }
    layout(s);
    grabDice(s);
    el.addEventListener('click', function (e) {
      if (performance.now() < s.noClickUntil) return;
      var w = e.target.closest && e.target.closest('.yz-die');
      if (!w || !s.canHold || !s.ref) return;
      var i = parseInt(w.getAttribute('data-die'), 10);
      s.ref.invokeMethodAsync('ToggleHold', i);
    });
    window.addEventListener('resize', function () { if (stages[id] === s) { layout(s); for (var i = 0; i < s.dice.length; i++) if (s.values[i]) setStill(s, i); } });
    return s;
  }

  // grab any die that isn't held and slide up: all the loose dice follow your finger, and letting go throws them
  function grabDice(s) {
    var down = null;
    function move(dx, dy) {
      s.dice.forEach(function (w, i) {
        if (!s.held[i]) w.style.transform = 'translate(-50%, -50%) translate(' + dx + 'px, ' + dy + 'px)';
      });
    }
    s.el.addEventListener('pointerdown', function (e) {
      var w = e.target.closest && e.target.closest('.yz-die');
      if (!w || !s.canHold || s.held[parseInt(w.getAttribute('data-die'), 10)]) return;
      down = { x: e.clientX, y: e.clientY, id: e.pointerId, dragged: false };
    });
    s.el.addEventListener('pointermove', function (e) {
      if (!down || e.pointerId !== down.id) return;
      var dx = e.clientX - down.x, dy = e.clientY - down.y;
      if (!down.dragged && Math.abs(dx) + Math.abs(dy) < 10) return;   // still a tap
      if (!down.dragged) { down.dragged = true; try { s.el.setPointerCapture(e.pointerId); } catch (x) { } rattle(true); }
      move(dx, dy);
    });
    function end(e, cancelled) {
      if (!down || e.pointerId !== down.id) return;
      var up = down.y - e.clientY, dragged = down.dragged;
      down = null;
      if (!dragged) return;
      rattle(false);
      s.noClickUntil = performance.now() + 300;
      move(0, 0);
      if (!cancelled && up >= CONFIG.SWIPE_PX && s.ref) s.ref.invokeMethodAsync('SwipeThrow');
    }
    s.el.addEventListener('pointerup', function (e) { end(e, false); });
    s.el.addEventListener('pointercancel', function (e) { end(e, true); });
  }

  // st: { dice:[n], held:[n], rolled:[n], seq, turnSeq, canHold, sound, classes:[n] }. Yahtzee has five dice; Qwixx six, coloured by class,
  // and a die whose value is 0 has been taken off the table.
  function sync(id, ref, st) {
    var n = st.dice.length;
    var s = ensure(id, n, st.classes);
    if (!s) return;
    s.ref = ref;
    s.canHold = !!st.canHold;
    s.el.classList.toggle('can-hold', !!st.canHold);
    layout(s);

    var newTurn = s.turnSeq !== st.turnSeq;
    var rolledNow = s.seq !== null && st.seq !== s.seq && st.seq > 0;
    var firstLook = s.seq === null;

    if (newTurn) {
      s.token++;
      s.anims.forEach(function (a) { try { a.cancel(); } catch (e) { } });
      s.anims = [];
      s.dice.forEach(function (w) { w.classList.add('hidden'); w.classList.remove('held'); });
      s.values = s.values.map(function () { return 0; });
      s.pos = [];
    }

    if (rolledNow || (firstLook && st.seq > 0 && !st.hasAnimated)) {
      var rolled = [];
      for (var i = 0; i < n; i++) {
        if (!st.dice[i]) { s.dice[i].classList.add('hidden'); s.values[i] = 0; s.pos[i] = null; }
        else if (st.rolled[i] || !s.values[i]) rolled.push(i);
      }
      s.token++;
      place(s, rolled);
      rolled.forEach(function (i) {
        s.values[i] = st.dice[i];
        s.landing[i] = s.token;
        if (rolledNow) animate(s, i, st.dice[i], st.sound); else { s.dice[i].classList.remove('hidden'); setStill(s, i); }
      });
    }
    s.seq = st.seq; s.turnSeq = st.turnSeq;
    for (var k = 0; k < n; k++) {
      s.dice[k].classList.toggle('held', !!st.held[k] && st.dice[k] > 0);
      s.held[k] = !!st.held[k];
    }
  }

  function drop(id) { delete stages[id]; }

  // ------------------------------------------------------------------ shaking and throwing the phone

  var M = { ref: null, on: false, armedTurn: false, lastMag: 0, hits: [], lastHit: 0, lastMove: 0, shaking: false, cooldownUntil: 0, listening: false,
    gx: 0, gy: 0, gz: 0, tx: 0, ty: 0, tr: 0, cx: 0, cy: 0, cr: 0, raf: 0 };

  function motionState() {
    if (typeof window.DeviceMotionEvent === 'undefined') return 'unsupported';
    if (typeof window.DeviceMotionEvent.requestPermission === 'function') return M.listening ? 'ready' : 'needs-permission';
    return 'ready';
  }

  function onMotion(e) {
    if (!M.on || !M.ref) return;
    var a = e.accelerationIncludingGravity;
    if (!a || a.x === null) return;
    var now = performance.now();
    // the cup follows the phone: strip gravity with a slow filter, what is left is your hand moving
    M.gx = M.gx * 0.85 + a.x * 0.15; M.gy = M.gy * 0.85 + a.y * 0.15; M.gz = M.gz * 0.85 + a.z * 0.15;
    var lx = a.x - M.gx, ly = a.y - M.gy;
    M.tx = Math.max(-CONFIG.CUP_TRAVEL, Math.min(CONFIG.CUP_TRAVEL, -lx * CONFIG.CUP_GAIN));
    M.ty = Math.max(-CONFIG.CUP_TRAVEL, Math.min(CONFIG.CUP_TRAVEL, ly * CONFIG.CUP_GAIN * 0.8));
    M.tr = Math.max(-CONFIG.CUP_TILT, Math.min(CONFIG.CUP_TILT, -lx * CONFIG.CUP_GAIN * 0.9 + (-M.gx * 2)));
    startCupLoop();
    var mag = Math.sqrt(a.x * a.x + a.y * a.y + a.z * a.z);
    var delta = Math.abs(mag - M.lastMag);
    M.lastMag = mag;
    if (now < M.cooldownUntil) return;

    // the throw: you shook it, and now you have stopped
    if (delta >= CONFIG.STILL_DELTA) M.lastMove = now;
    if (M.shaking && now - M.lastMove >= CONFIG.STILL_MS) {
      M.cooldownUntil = now + CONFIG.COOLDOWN_MS;
      M.hits = []; setShaking(false);
      flingCup();
      M.ref.invokeMethodAsync('Thrown');
      return;
    }
    if (delta >= CONFIG.SHAKE_DELTA && now - M.lastHit >= CONFIG.MIN_HIT_GAP_MS) {
      M.lastHit = now;
      M.hits.push(now);
      click(0.3 + Math.random() * 0.3, 1800 + Math.random() * 2600);
      M.hits = M.hits.filter(function (t) { return now - t <= CONFIG.SHAKE_WINDOW_MS; });
      if (M.hits.length >= CONFIG.SHAKE_HITS) setShaking(true);
    }
  }

  function setShaking(on) {
    M.shaking = on;
    var el = document.querySelector('.yz-cup');
    if (el) el.classList.toggle('primed', on);   // once shaken enough the cup glows and says to stop
  }

  // a spring pulls the cup toward where the phone's motion says it should be, so it swings and lags like a real cup
  function startCupLoop() {
    if (M.raf) return;
    var step = function () {
      var el = document.querySelector('.yz-cup');
      M.tx *= 0.9; M.ty *= 0.9; M.tr *= 0.92;          // motion dies away when you stop
      M.cx += (M.tx - M.cx) * 0.35; M.cy += (M.ty - M.cy) * 0.35; M.cr += (M.tr - M.cr) * 0.3;
      if (el && !el.classList.contains('thrown') && !el.classList.contains('shaking')) {
        el.style.transform = 'translate(' + M.cx.toFixed(1) + 'px,' + M.cy.toFixed(1) + 'px) rotate(' + M.cr.toFixed(1) + 'deg)';
      }
      var still = Math.abs(M.cx) + Math.abs(M.cy) + Math.abs(M.cr) < 0.3 && Math.abs(M.tx) + Math.abs(M.ty) + Math.abs(M.tr) < 0.3;
      if (still && !M.on) { M.raf = 0; if (el) el.style.transform = ''; return; }
      M.raf = requestAnimationFrame(step);
    };
    M.raf = requestAnimationFrame(step);
  }

  // the cup flies up the screen as the dice leave it, then settles back
  function flingCup() {
    var el = document.querySelector('.yz-cup');
    if (!el) return;
    el.style.transform = '';
    el.classList.remove('thrown'); void el.offsetWidth; el.classList.add('thrown');
    setTimeout(function () { el.classList.remove('thrown'); }, 900);
  }

  function enableMotion() {
    return new Promise(function (resolve) {
      if (typeof window.DeviceMotionEvent === 'undefined') { resolve('unsupported'); return; }
      function go() {
        if (!M.listening) { window.addEventListener('devicemotion', onMotion); M.listening = true; }
        resolve('ready');
      }
      if (typeof window.DeviceMotionEvent.requestPermission === 'function') {
        window.DeviceMotionEvent.requestPermission().then(function (r) { if (r === 'granted') go(); else resolve('denied'); }).catch(function () { resolve('denied'); });
      } else go();
    });
  }

  // arm(ref, true) when this phone may roll, arm(null, false) when it may not
  function arm(ref, on) {
    M.ref = ref; M.on = !!on;
    if (on && typeof window.DeviceMotionEvent !== 'undefined' && typeof window.DeviceMotionEvent.requestPermission !== 'function' && !M.listening) {
      window.addEventListener('devicemotion', onMotion); M.listening = true;
    }
    if (!on) { M.hits = []; setShaking(false); }
  }

  // touch fallback: hold the cup to rattle it, swipe up and let go to throw
  var touch = { el: null, down: null };
  function cup(ref) {
    var el = document.querySelector('.yz-cup');
    if (!el || el === touch.el) { return; }
    touch.el = el;
    el.addEventListener('pointerdown', function (e) {
      touch.down = { x: e.clientX, y: e.clientY };
      el.classList.add('shaking'); rattle(true);
      try { el.setPointerCapture(e.pointerId); } catch (x) { }
    });
    el.addEventListener('pointermove', function (e) {
      if (!touch.down) return;
      var dx = e.clientX - touch.down.x, dy = e.clientY - touch.down.y;
      if (dy > -10) return;
      el.classList.remove('shaking');
      el.style.transform = 'translate(' + dx + 'px,' + dy + 'px)';
    });
    function end(e, cancelled) {
      if (!touch.down) return;
      var up = touch.down.y - e.clientY;
      touch.down = null;
      el.classList.remove('shaking'); el.style.transform = ''; rattle(false);
      if (!cancelled && up >= CONFIG.SWIPE_PX) { flingCup(); ref.invokeMethodAsync('Thrown'); }
    }
    el.addEventListener('pointerup', function (e) { end(e, false); });
    el.addEventListener('pointercancel', function (e) { end(e, true); });
  }

  return { sync: sync, drop: drop, click: click, rattle: rattle, enableMotion: enableMotion, motionState: motionState, arm: arm, cup: cup, config: CONFIG };
})();
