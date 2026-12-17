// Taboo's sounds, played on the TV. A browser may refuse sound until the page has been clicked; that is fine, the game plays on silently.
window.bg.tabooSound = function (name) {
  try { new Audio('/sounds/taboo-' + name + '.mp3').play().catch(function () { }); } catch (e) { }
};
