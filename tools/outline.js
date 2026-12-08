// Prints the live UI DOM as an indented outline: tag.classes [attrs] "own text".
// Set window.__root to a selector to start somewhere else; window.__max for a line limit.
(function () {
  var root = document.querySelector(window.__root || "body");
  var max = window.__max || 1500;
  var out = [];
  function own(el) {
    var t = "";
    for (var n = el.firstChild; n; n = n.nextSibling) if (n.nodeType === 3) t += n.nodeValue;
    return t.trim();
  }
  function walk(el, d) {
    if (out.length >= max) return;
    var cls = (el.className && typeof el.className === "string") ? "." + el.className.trim().split(/\s+/).join(".") : "";
    var attrs = [];
    ["id", "type", "value", "src", "role", "aria-label", "tabindex", "disabled", "data-focused"].forEach(function (a) {
      var v = el.getAttribute && el.getAttribute(a);
      if (v !== null && v !== undefined && v !== "" && !(a === "src" && v.length > 80)) attrs.push(a + "=" + v);
    });
    var t = own(el);
    out.push(new Array(d + 1).join(" ") + el.tagName.toLowerCase() + cls + (attrs.length ? " [" + attrs.join(" ") + "]" : "") + (t ? ' "' + t.substring(0, 120) + '"' : ""));
    for (var c = el.firstElementChild; c; c = c.nextElementSibling) walk(c, d + 1);
  }
  walk(root, 0);
  return out.join("\n");
})();
