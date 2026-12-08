// For each element matching window.__sel, lists the React components above it (up to __depth)
// with their prop names and simple prop values. Helps find where labels, values and handlers live.
(function () {
  var sel = window.__sel || "button";
  var depth = window.__depth || 8;
  var limit = window.__limit || 5;
  function fiberOf(el) {
    for (var k in el) if (k.indexOf("__reactFiber$") === 0) return el[k];
    return null;
  }
  function nameOf(f) {
    var t = f.type;
    if (!t) return "#root";
    if (typeof t === "string") return t;
    return t.displayName || t.name || (t.render && (t.render.displayName || t.render.name)) || "anon";
  }
  function show(v) {
    if (v === null || v === undefined) return String(v);
    var ty = typeof v;
    if (ty === "function") return "fn";
    if (ty === "string") return JSON.stringify(v.length > 60 ? v.substring(0, 60) + "..." : v);
    if (ty === "number" || ty === "boolean") return String(v);
    if (Array.isArray(v)) return "[" + v.length + "]";
    if (v.$$typeof) return "<el>";
    try { var s = JSON.stringify(v); return s.length > 120 ? s.substring(0, 120) + "..." : s; } catch (e) { return "{obj}"; }
  }
  var out = [];
  var els = document.querySelectorAll(sel);
  for (var i = 0; i < els.length && i < limit; i++) {
    out.push("### " + sel + " #" + i + ' "' + els[i].textContent.trim().substring(0, 50) + '"');
    var f = fiberOf(els[i]);
    for (var d = 0; f && d < depth; d++, f = f.return) {
      var p = f.memoizedProps || {};
      var parts = [];
      for (var k in p) if (k !== "children") parts.push(k + "=" + show(p[k]));
      out.push("  " + d + " " + nameOf(f) + " " + parts.join(" "));
    }
  }
  return out.join("\n");
})();
