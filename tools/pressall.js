// Presses one in-game button through the mod (by its label), reports what the mod said and what
// opened, then presses it again to close it and reports that too.
// window.__label = button label; returns a text report.
(async function () {
  var A = window.__cs2access;
  function wait(ms) { return new Promise(function (r) { setTimeout(r, ms); }); }
  function layerName() {
    var s = A.state;
    return (s.layer && String(s.layer.className).split(" ")[0]) + (s.title ? " [" + s.title + "]" : "");
  }
  function openPanels() {
    var p = document.querySelectorAll("[class^='game-main-screen_'] [class^='panel_'], [class*='asset-menu'], [class*='tool-options'], [class*='photo-mode']");
    return p.length;
  }
  function find(label) {
    A.refresh(false);
    var s = A.state;
    for (var i0 = 0; i0 < s.items.length; i0++) if (s.items[i0].interactive && s.items[i0].label === label && s.items[i0].role !== "tab") return i0;
    for (var i = 0; i < s.items.length; i++) if (s.items[i].interactive && s.items[i].label === label) return i;
    for (var j = 0; j < s.items.length; j++) if (s.items[j].interactive && s.items[j].label.indexOf(label) === 0) return j;
    return -1;
  }
  var label = window.__label;
  var out = [];
  var i = find(label);
  if (i < 0) return label + ": NOT FOUND on " + layerName();
  A.state.index = i;
  var beforeLayer = layerName(), beforePanels = openPanels();
  window.__said = [];
  A.key("Enter");
  await wait(1300);
  A.refresh(false);
  out.push(label + " -> said: " + window.__said.filter(function (x) { return x.indexOf("say") === 0; }).map(function (x) { return x.substring(5); }).join(" / "));
  out.push("   now: " + layerName() + ", panels " + beforePanels + "->" + openPanels() + ", at: " + A.describe(A.state.items[A.state.index]));
  return out.join("\n");
})();
