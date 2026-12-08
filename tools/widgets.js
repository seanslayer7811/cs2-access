// For each element under __sel, finds the nearest React component above it whose props have
// a `props.__Type` (the game's option widgets) and prints the widget data.
(function () {
  var sel = window.__sel || "[class^=detail_] [class^=field_]";
  function fiberOf(el) { for (var k in el) if (k.indexOf("__reactFiber$") === 0) return el[k]; return null; }
  function strip(o, d) {
    if (d > 4 || o === null || typeof o !== "object") return typeof o === "function" ? "fn" : o;
    if (o.$$typeof) return "<el>";
    var r = Array.isArray(o) ? [] : {};
    for (var k in o) r[k] = strip(o[k], d + 1);
    return r;
  }
  var out = [];
  var els = document.querySelectorAll(sel);
  for (var i = 0; i < els.length && i < (window.__limit || 200); i++) {
    var f = fiberOf(els[i]);
    for (var d = 0; f && d < 20; d++, f = f.return) {
      var p = f.memoizedProps;
      if (p && p.props && p.props.__Type && p.path !== undefined) {
        var s = JSON.stringify(strip({ parent: p.parent, path: p.path, props: p.props }, 0));
        out.push(i + " " + (s.length > (window.__w || 700) ? s.substring(0, window.__w || 700) + "..." : s));
        break;
      }
    }
    if (!f || d >= 20) out.push(i + " (no widget) " + els[i].textContent.trim().substring(0, 60));
  }
  return out.join("\n");
})();
