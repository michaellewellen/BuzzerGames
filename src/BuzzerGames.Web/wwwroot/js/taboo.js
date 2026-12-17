// Taboo's sounds. The TV plays them as the game goes, and a phone buzzes out loud the moment its buzzer is pressed.
// A browser may refuse sound until the page has been clicked; that is fine, the game plays on silently.
(function () {
  var files = { buzzer: '/sounds/taboo-buzzer.wav', correct: '/sounds/taboo-correct.mp3', swoosh: '/sounds/taboo-swoosh.mp3' };

  window.bg.tabooSound = function (name) {
    try { new Audio(files[name]).play().catch(function () { }); } catch (e) { }
  };

  // Played right in the tap itself (not after a trip to the server): phones only allow sound that way, and it feels like a real buzzer.
  document.addEventListener('click', function (e) {
    if (e.target.closest && e.target.closest('.tb-buzzer')) window.bg.tabooSound('buzzer');
  }, true);
})();
