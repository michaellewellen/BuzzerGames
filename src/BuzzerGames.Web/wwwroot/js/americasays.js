// America Says, big screen: its own clock sounds, made in the browser with Web Audio (no files). The bing and the celebrations are borrowed
// from feud.js and wheel.js.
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
    // Out of turn.
    penalty: function () { tone(300, 0, 0.16, 'triangle', 0.22); tone(240, 0.18, 0.28, 'triangle', 0.22); }
  };

  return {
    play: function (name) { if (sounds[name]) sounds[name](); }
  };
})();
