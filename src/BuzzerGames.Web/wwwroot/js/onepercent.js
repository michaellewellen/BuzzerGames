// The 1% Club, big screen: its sounds.
//
// REAL SOUNDS: drop files into src/BuzzerGames.Web/wwwroot/sounds/ (.mp3, .wav or .ogg) and each replaces the built-in one:
//   onepercent-start    the clock starts        onepercent-tick     each second of the last ten
//   onepercent-timeup   answers close           onepercent-reveal   the answer appears
//   onepercent-think    plays under the 30 seconds (no built-in one)
window.onepercent = (function () {
  var ctx = null, thinking = null;

  function audio() {
    if (!ctx) {
      var AC = window.AudioContext || window.webkitAudioContext;
      if (!AC) return null;
      ctx = new AC();
    }
    if (ctx.state === 'suspended') ctx.resume();
    return ctx;
  }

  function tone(freq, start, length, volume) {
    var a = audio();
    if (!a) return;
    var t0 = a.currentTime + start;
    var osc = a.createOscillator();
    var gain = a.createGain();
    osc.type = 'triangle';
    osc.frequency.setValueAtTime(freq, t0);
    gain.gain.setValueAtTime(0.0001, t0);
    gain.gain.exponentialRampToValueAtTime(volume, t0 + 0.02);
    gain.gain.exponentialRampToValueAtTime(0.0001, t0 + length);
    osc.connect(gain);
    gain.connect(a.destination);
    osc.start(t0);
    osc.stop(t0 + length + 0.05);
  }

  var built = {
    start: function () { tone(440, 0, 0.15, 0.2); tone(660, 0.14, 0.3, 0.2); },
    tick: function () { tone(880, 0, 0.08, 0.16); },
    timeup: function () { tone(392, 0, 0.5, 0.25); tone(262, 0.25, 0.9, 0.25); },
    reveal: function () { tone(523, 0, 0.25, 0.18); tone(659, 0.12, 0.25, 0.18); tone(784, 0.24, 0.6, 0.18); }
  };

  var files = {}, loading = null;

  async function loadOne(name) {
    for (var ext of ['mp3', 'wav', 'ogg']) {
      try {
        var r = await fetch('/sounds/onepercent-' + name + '.' + ext);
        if (!r.ok || !(r.headers.get('content-type') || '').startsWith('audio')) continue;
        files[name] = await audio().decodeAudioData(await r.arrayBuffer());
        return;
      } catch (e) { /* not there; keep the built-in one */ }
    }
  }

  function load() {
    if (!loading && audio()) loading = Promise.all(['start', 'tick', 'timeup', 'reveal', 'think'].map(loadOne));
    return loading || Promise.resolve();
  }

  function stopThinking() {
    if (thinking) { try { thinking.stop(); } catch (e) { } thinking = null; }
  }

  async function play(name) {
    await Promise.race([load(), new Promise(function (done) { setTimeout(done, 400); })]);
    if (name === 'timeup' || name === 'reveal') stopThinking();
    var buffer = files[name];
    if (buffer) {
      var a = audio();
      var source = a.createBufferSource();
      source.buffer = buffer;
      source.connect(a.destination);
      source.start();
      if (name === 'think') { stopThinking(); thinking = source; }
      return;
    }
    if (built[name]) built[name]();
  }

  // A click on the big screen unlocks audio, so fetch the files then, ahead of the first sound.
  document.addEventListener('pointerdown', function (e) {
    if (e.target.closest && e.target.closest('.op-tv')) load();
  });

  return { play: play };
})();
