// America Says, big screen: its sounds.
//
// REAL SOUNDS: drop files into src/BuzzerGames.Web/wwwroot/sounds/ (.mp3, .wav or .ogg) and each replaces the built-in one:
//   americasays-ding      a right answer            americasays-tick      each second of the last ten
//   americasays-lasttick  each of the last three    americasays-timeup    the clock runs out
//   americasays-penalty   answering out of turn     americasays-clear     board cleared, or bonus won
//   americasays-buzzin    tiebreaker buzz           americasays-intro     game start (no built-in one)
//   americasays-reveal    showing a missed answer
// With no file, the clock sounds are made here with Web Audio, and the bing and celebrations are borrowed from feud.js and wheel.js.
window.americasays = (function () {
  var ctx = null;

  function audio() {
    if (!ctx) {
      var AC = window.AudioContext || window.webkitAudioContext;
      if (!AC) return null;
      ctx = new AC();
    }
    if (ctx.state === 'suspended') ctx.resume();
    return ctx;
  }

  document.addEventListener('pointerdown', audio);
  document.addEventListener('keydown', audio);

  function tone(freq, start, length, type, volume) {
    var a = audio();
    if (!a) return;
    var t0 = a.currentTime + start;
    var osc = a.createOscillator();
    var gain = a.createGain();
    osc.type = type;
    osc.frequency.setValueAtTime(freq, t0);
    gain.gain.setValueAtTime(0.0001, t0);
    gain.gain.exponentialRampToValueAtTime(volume, t0 + 0.02);
    gain.gain.exponentialRampToValueAtTime(0.0001, t0 + length);
    osc.connect(gain);
    gain.connect(a.destination);
    osc.start(t0);
    osc.stop(t0 + length + 0.05);
  }

  var sounds = {
    // The countdown: a soft tick each second, then higher and double for the last three.
    tick: function () { tone(880, 0, 0.08, 'triangle', 0.14); },
    lasttick: function () { tone(1175, 0, 0.1, 'triangle', 0.2); tone(1175, 0.16, 0.1, 'triangle', 0.14); },
    // Time is up: a gentle falling chime, not a buzzer.
    timeup: function () { tone(659, 0, 0.7, 'sine', 0.2); tone(523, 0.35, 0.8, 'sine', 0.2); tone(392, 0.7, 1.4, 'sine', 0.2); },
    // The emcee showing off one that nobody got.
    reveal: function () { tone(523, 0, 0.25, 'sine', 0.18); tone(784, 0.1, 0.45, 'sine', 0.16); },
    // Out of turn.
    penalty: function () { tone(300, 0, 0.16, 'triangle', 0.22); tone(240, 0.18, 0.28, 'triangle', 0.22); }
  };

  // ---------- optional sound files ----------

  var names = ['ding', 'reveal', 'tick', 'lasttick', 'timeup', 'penalty', 'clear', 'buzzin', 'intro'];
  var files = {};
  var loading = null;

  async function loadOne(name) {
    for (var ext of ['mp3', 'wav', 'ogg']) {
      try {
        var r = await fetch('/sounds/americasays-' + name + '.' + ext);
        if (!r.ok || !(r.headers.get('content-type') || '').startsWith('audio')) continue;
        files[name] = await audio().decodeAudioData(await r.arrayBuffer());
        return;
      } catch (e) { /* not there; keep the built-in one */ }
    }
  }

  function load() {
    if (!loading && audio()) loading = Promise.all(names.map(loadOne));
    return loading || Promise.resolve();
  }

  function borrow(name) {
    if (window.feud) window.feud.play(name);
  }

  var borrowed = {
    ding: function () { borrow('ding'); },
    buzzin: function () { borrow('buzzin'); },
    clear: function () { borrow('solve'); borrow('applause'); }
  };

  async function play(name) {
    // A moment for the files to arrive the first time; never hold a sound back longer than that.
    await Promise.race([load(), new Promise(function (done) { setTimeout(done, 400); })]);
    var buffer = files[name] || (name === 'lasttick' ? files.tick : null);
    if (buffer) {
      var a = audio();
      var source = a.createBufferSource();
      source.buffer = buffer;
      source.connect(a.destination);
      source.start();
      return;
    }
    var made = sounds[name] || borrowed[name];
    if (made) made();
  }

  // A click on the big screen unlocks audio, so fetch the files then, ahead of the first sound.
  document.addEventListener('pointerdown', function (e) {
    if (e.target.closest && e.target.closest('.as-tv')) load();
  });

  return { play: play, load: load };
})();
