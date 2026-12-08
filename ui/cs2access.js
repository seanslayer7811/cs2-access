// CS2 Access menu reader. Runs inside the game's Coherent UI views (the game UI, and the Paradox
// Mods window). It reads the menus from the page itself and from React's data behind it, moves a
// reading position through them with the keyboard, and speaks through the mod (cs2access.say).
// Running it again replaces the old copy, so it can be reloaded while the game runs.
(function () {
  "use strict";
  var VIEW = window.__cs2accessView || "gameui";
  if (window.__cs2access && window.__cs2access.dispose) {
    try { window.__cs2access.dispose(); } catch (e) { }
  }
  var A = (window.__cs2access = { view: VIEW, version: "0.1" });
  var cleanups = [];

  // ------------------------------------------------------------------ speech and log

  function say(text, interrupt) {
    text = clean(text);
    if (!text) return;
    try { engine.trigger("cs2access.say", text, interrupt !== false); } catch (e) { }
  }
  function log(text) {
    try { engine.trigger("cs2access.log", "[" + VIEW + "] " + String(text)); } catch (e) { }
  }
  A.say = say;
  A.log = log;

  function clean(s) {
    if (s === null || s === undefined) return "";
    return String(s).replace(/[​­﻿]/g, "").replace(/\s+/g, " ").trim();
  }

  // ------------------------------------------------------------------ React access

  var fiberKey = null, propsKey = null;
  function reactKey(el, prefix) {
    var keys = Object.keys(el);
    for (var i = 0; i < keys.length; i++) if (keys[i].indexOf(prefix) === 0) return keys[i];
    return null;
  }
  // React keeps two copies of each component (current and alternate) and a page element can point
  // at the old one. The element's props object is always the current one, so pick the copy that has it.
  function fiberOf(el) {
    if (!el) return null;
    var f = null;
    if (fiberKey && el[fiberKey]) f = el[fiberKey];
    else {
      var k = reactKey(el, "__reactFiber$");
      if (k) { fiberKey = k; f = el[k]; }
    }
    if (f && f.alternate) {
      var p = propsOf(el);
      if (p && f.memoizedProps !== p && f.alternate.memoizedProps === p) f = f.alternate;
    }
    return f;
  }
  function propsOf(el) {
    if (!el) return null;
    if (propsKey && el[propsKey]) return el[propsKey];
    var k = reactKey(el, "__reactProps$");
    if (k) { propsKey = k; return el[k]; }
    return null;
  }

  // ------------------------------------------------------------------ localization

  var modding = window["cs2/modding"];
  function getModule(path, name) {
    try { return modding ? modding.getModule(path, name) : null; } catch (e) { return null; }
  }
  var LocContext = getModule("game-ui/common/localization/localization.tsx", "LocalizationContext");
  var renderLocalized = getModule("game-ui/common/localization/localized.tsx", "renderLocalized");
  var locCtxCache = null;
  function locCtx() {
    if (locCtxCache) return locCtxCache;
    if (!LocContext) return null;
    var start = document.querySelector("[class^='app-container_']") || document.body.firstElementChild;
    var el = start;
    while (el && !fiberOf(el)) el = el.firstElementChild;
    var f = fiberOf(el);
    while (f) {
      if (f.type && f.type._context === LocContext && f.memoizedProps) {
        locCtxCache = f.memoizedProps.value;
        return locCtxCache;
      }
      f = f.return;
    }
    return null;
  }
  // Text of a localized value from the game's bindings (LocalizedString and friends),
  // a React element, or a plain string.
  function tr(v) {
    if (v === null || v === undefined || typeof v === "boolean") return "";
    if (typeof v === "string" || typeof v === "number") return String(v);
    if (Array.isArray(v)) return v.map(tr).join(" ");
    try {
      if (v.$$typeof) return elemText(v);
      if (v.__Type && renderLocalized) {
        var ctx = locCtx();
        if (ctx) {
          var s = renderLocalized(ctx, v);
          if (typeof s === "string" && s !== v.id && s.indexOf("<INVALID") !== 0) return s;
          if (typeof s === "string" && s === v.id) return "";
        }
      }
    } catch (e) { }
    if (v.value !== undefined && v.value !== null && typeof v.value !== "object") return String(v.value);
    return "";
  }
  function elemText(n) {
    if (n === null || n === undefined || typeof n === "boolean") return "";
    if (typeof n === "string" || typeof n === "number") return String(n);
    if (Array.isArray(n)) return n.map(elemText).join(" ");
    if (n.$$typeof && n.props) {
      var t = n.type;
      var ctx = locCtx();
      if (t && typeof t.renderString === "function" && ctx) {
        try { return t.renderString(ctx, n.props); } catch (e) { }
      }
      if (n.props.value && n.props.value.__Type) return tr(n.props.value);
      return elemText(n.props.children);
    }
    if (n.__Type) return tr(n);
    return "";
  }

  // ------------------------------------------------------------------ DOM helpers

  function tokens(el) {
    var c = el && el.className;
    return typeof c === "string" && c ? c.split(/\s+/) : [];
  }
  // CSS module classes look like "name_hash" (hash about 3 characters). True when el has one for name.
  function hasCls(el, name) {
    var t = tokens(el);
    for (var i = 0; i < t.length; i++) {
      var x = t[i];
      if (x === name) return true;
      if (x.indexOf(name + "_") === 0 && x.length - name.length - 1 <= 4) return true;
    }
    return false;
  }
  function clsStarts(el, prefix) {
    var t = tokens(el);
    for (var i = 0; i < t.length; i++) if (t[i].indexOf(prefix) === 0) return true;
    return false;
  }
  function hasToken(el, tok) {
    var t = tokens(el);
    for (var i = 0; i < t.length; i++) if (t[i] === tok) return true;
    return false;
  }
  function isShown(el) {
    try {
      var r = el.getBoundingClientRect();
      if (r.width <= 0 && r.height <= 0) return false;
      var s = getComputedStyle(el);
      if (s.display === "none" || s.visibility === "hidden") return false;
    } catch (e) { }
    return true;
  }
  function ownText(el) {
    var t = "";
    for (var n = el.firstChild; n; n = n.nextSibling) if (n.nodeType === 3) t += n.nodeValue;
    return clean(t);
  }
  function humanize(s) {
    return clean(String(s).replace(/([a-z])([A-Z])/g, "$1 $2").replace(/([A-Za-z])(\d)/g, "$1 $2").replace(/[_\-]+/g, " "));
  }
  // Icons whose file name does not say what they mean on screen. "" means: say nothing for it.
  var iconWords = {
    Citizen: "Population", Money: "Money", Sun: "day", Moon: "night",
    Few: "few clouds", Scattered: "scattered clouds", Broken: "broken clouds", Overcast: "overcast",
    Clear: "clear sky", Rain: "rain", Snow: "snow", Hail: "hail", Storm: "storm",
    Depressed: "happiness: depressed", Sad: "happiness: sad", Neutral: "happiness: neutral",
    Content: "happiness: content", Happy: "happiness: happy", HappinessMinus: "", HappinessPlus: "",
    TrendUp: "rising", TrendDown: "falling", Logo_white: "Base game", ThickStrokeArrowDown: "Hide details", ThickStrokeArrowRight: "Show details", StrokeArrowDown: "Show list", StrokeArrowUp: "Hide list"
  };
  // A readable name from an icon path: "Media/Game/Icons/Roads.svg" -> "Roads".
  function iconName(src) {
    if (!src || typeof src !== "string") return "";
    if (src.indexOf("Media/") < 0 && src.indexOf("coui://") < 0) return "";
    var m = /([^\/?]+)\.(svg|png)/i.exec(src);
    if (!m) return "";
    var n = m[1];
    try { n = decodeURIComponent(n); } catch (e) { }
    if (Object.prototype.hasOwnProperty.call(iconWords, n)) return iconWords[n];
    return humanize(n);
  }
  // In a group of icons where some are marked active (weather, happiness), only the active ones count.
  function inactiveInGroup(c) {
    var par = c.parentElement;
    if (!par || clsStarts(c, "active_") || !iconSrc(c)) return false;
    var anyActive = false, icons = 0;
    for (var s = par.firstElementChild; s; s = s.nextElementSibling) {
      if (iconSrc(s)) icons++;
      if (clsStarts(s, "active_")) anyActive = true;
    }
    return anyActive && icons > 1;
  }
  function iconSrc(el) {
    if (el.tagName === "IMG") return el.getAttribute("src");
    if (hasCls(el, "tinted-icon") || hasCls(el, "icon")) {
      var f = fiberOf(el);
      for (var d = 0; f && d < 4; d++, f = f.return) {
        var p = f.memoizedProps;
        if (p && typeof p.src === "string") return p.src;
      }
    }
    return null;
  }
  // All the text of a subtree, with icon names where an icon has a meaning of its own.
  function textOf(el, skipInteractive, noIcons) {
    var parts = [];
    (function walk(n) {
      for (var c = n.firstChild; c; c = c.nextSibling) {
        if (c.nodeType === 3) { if (c.nodeValue.trim()) parts.push(c.nodeValue); continue; }
        if (c.nodeType !== 1) continue;
        if (c.tagName === "SCRIPT" || c.tagName === "STYLE") continue;
        if (skipInteractive && isControl(c)) continue;
        if (hasCls(c, "balloon") || hasCls(c, "hint")) continue;
        // Invisible placeholder digits that keep numbers the same width ("0000-" under "2026-").
        if (clsStarts(c, "blind_")) continue;
        if (noIcons) { walk(c); continue; }
        if (inactiveInGroup(c)) continue;
        if (hasCls(c, "prerequisites")) parts.push("\u0001requires");
        if (VIEW === "modsui") {
          // Paradox Mods marks its icons by class: "ModItem-module__subscribersIcon--x" -> "subscribers".
          var reI = /module__(\w+?)Icon--/g, mi;
          while ((mi = reI.exec(c.className || ""))) {
            if (!/^(info|infoChip|item|menu|select|chip|strip)$/i.test(mi[1])) parts.push(" " + humanize(mi[1]).toLowerCase());
          }
        }
        var src = iconSrc(c);
        if (src) {
          var name = iconName(src);
          if (name && /Media\/(Game|DLC|Tools)\//.test(src)) parts.push("\u0001" + name);
        }
        walk(c);
      }
    })(el);
    // Icon names only when they add something the text does not already say.
    var text = "";
    var plain = clean(parts.filter(function (p) { return p.charAt(0) !== "\u0001"; }).join(" ")).toLowerCase();
    for (var i = 0; i < parts.length; i++) {
      var p = parts[i];
      if (p.charAt(0) === "\u0001") {
        p = p.substring(1);
        if (plain.indexOf(p.toLowerCase()) >= 0) continue;
      }
      text += " " + p;
    }
    // Clock digits come as separate pieces: "08 : 16" -> "08:16".
    return clean(text).replace(/(\d) : (\d)/g, "$1:$2");
  }

  // ------------------------------------------------------------------ what is a control

  function isFieldWidgetType(t) {
    return /(ToggleField|SliderField|EnumField|DropdownField|StringInputField|InputBindingField|ValueField|DirectoryPickerField)$/.test(t || "");
  }
  // The game's option widget (Options screen, and other screens built from widgets) whose
  // top page element is el: { parent:{group,path}, path, props:{__Type, value, ...} }.
  function widgetOf(el) {
    var f = fiberOf(el);
    if (!f) return null;
    f = f.return;
    while (f) {
      var p = f.memoizedProps;
      if (p && p.props && p.props.__Type && typeof p.path === "string" && p.parent) return p;
      if (typeof f.type === "string") return null;
      f = f.return;
    }
    return null;
  }
  function hasHandler(el) {
    var p = propsOf(el);
    return !!(p && (p.onClick || p.onSelect || p.onMouseDown || p.onMouseUp || p.onDoubleClick));
  }
  function isControl(el) {
    var tag = el.tagName;
    if (tag === "BUTTON" || tag === "A" || tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT") return true;
    if (hasCls(el, "toggle") || hasCls(el, "radio-toggle") || hasCls(el, "checkbox") || hasCls(el, "dropdown-toggle")) return true;
    if (VIEW === "modsui" && /CloseButton-module__root|Checkbox-module__root|Toggle-module__root/.test(el.className || "")) return true;
    return false;
  }
  function isDisabled(el) {
    if (el.hasAttribute && el.hasAttribute("disabled")) return true;
    var p = propsOf(el);
    if (p && p.disabled === true) return true;
    if (hasToken(el, "disabled")) return true;
    return false;
  }

  // ------------------------------------------------------------------ collecting items

  // An item is one stop of the reading position:
  // { el, kind: "text"|"control"|"widget", role, label, value, state, interactive, ... }
  function collect(root) {
    var out = [];
    walk(root, out, null);
    // Paradox Mods: pictures that open the same thing as the title next to them have no name; leave them out.
    if (VIEW === "modsui") {
      out = out.filter(function (it, i) {
        if (!it.interactive || it.label) return true;
        if (/Thumbnail/.test(it.el.className || "")) return false;
        var box = it.el.parentElement && it.el.parentElement.parentElement;
        return !out.some(function (o) { return o !== it && o.interactive && o.label && box && box.contains(o.el); });
      });
    }
    // Text that only repeats the value of the control just before it (a field's display of its own value).
    out = out.filter(function (it, i) { var p = out[i - 1]; return !(it.kind === "text" && p && p.interactive && p.value && clean(p.value) === it.label); });
    // The text a slider shows its value in is part of the slider.
    var valueEls = out.filter(function (o) { return o.valueEl; }).map(function (o) { return o.valueEl; });
    if (valueEls.length) out = out.filter(function (it) { return !(it.kind === "text" && valueEls.some(function (v) { return v === it.el || v.contains(it.el); })); });
    // An open dropdown list: its entries are choices with a position, "Simple, 2 of 4, selected".
    if (hasCls(root, "dropdown-popup") || root.querySelector("[class^='dropdown-menu_']")) {
      var choices = out.filter(function (o) { return o.interactive; });
      choices.forEach(function (o, i) { o.role = ""; o.pos = (i + 1) + " of " + choices.length; });
      return out;
    }
    // A row of buttons where exactly one is selected is a row of tabs.
    var parents = [];
    out.forEach(function (it) {
      var par = it.el.parentElement;
      if (!it.interactive || it.role !== "button" || !par || parents.indexOf(par) >= 0) return;
      // The city's toolbar buttons open menus; they are not tabs even when one is selected.
      if (par.closest && par.closest("[class^='toolbar_'], [class^='toolbar-button-strip_']")) return;
      var row = out.filter(function (o) { return o.interactive && o.el.parentElement === par; });
      var sel = row.filter(function (o) { return o.selected; });
      if (row.length > 1 && sel.length === 1) {
        parents.push(par);
        if (inList(par)) {
          // A list or grid to pick from (maps, saves): entries with a position, not tabs.
          row.forEach(function (o, i) { if (o.role === "button") { o.role = "list item"; o.pos = (i + 1) + " of " + row.length; } });
        } else {
          row.forEach(function (o) { if (o.role === "button") o.role = "tab"; });
        }
      }
    });
    // Labels used by more than one control get the name of the card or section they are in.
    var rootTitle = screenTitle(root, out);
    var counts = {};
    out.forEach(function (it) { if (it.interactive) counts[it.role + "|" + it.label] = (counts[it.role + "|" + it.label] || 0) + 1; });
    out.forEach(function (it) {
      if (it.interactive && it.label && counts[it.role + "|" + it.label] > 1) {
        var ctx = contextTitle(it.el, root);
        if (ctx && ctx !== it.label && ctx !== rootTitle) it.context = ctx;
      }
    });
    return out;
  }

  function inList(el) {
    for (var d = 0; el && d < 6; d++, el = el.parentElement) {
      var t = tokens(el);
      for (var i = 0; i < t.length; i++) if (/(^|-)(grid|list)(_|-|$)/.test(t[i])) return true;
    }
    return false;
  }

  function skipEl(el) {
    var tag = el.tagName;
    if (tag === "SCRIPT" || tag === "STYLE" || tag === "svg" || tag === "SVG") return true;
    if (hasCls(el, "track") || hasCls(el, "thumb") || hasCls(el, "bottom-padding")) return true;
    // The game version shows on every menu screen; it is only read on the main menu.
    if (hasCls(el, "version") && VIEW === "gameui" && !document.querySelector("[class^='master-screen_']")) return true;
    // Button hints (the key or controller button to press, like "Select") are not things to use.
    if (hasCls(el, "hint") || clsStarts(el, "input-hint") || clsStarts(el, "action-hint")) return true;
    // The panel that shows the description of whatever the mouse is on: F1 reads it instead.
    if (hasCls(el, "info-column")) return true;
    // Screens and dialogs on their way out (fading) are still in the page for a moment.
    if (clsStarts(el, "exit-active_") || clsStarts(el, "exit_") || clsStarts(el, "exit-done_")) return true;
    // Tooltips: the mod's own moving shows them; what they say is read with F1 instead.
    if (hasCls(el, "balloon") || clsStarts(el, "tooltip_")) return true;
    return false;
  }

  // A short row of small text pieces and icons with nothing to use in it, read as one item:
  // the clock ("08:16 June 2026"), the weather ("day, few clouds 22°C Summer").
  function treeDepth(e) {
    var d = 0;
    for (var c = e.firstElementChild; c; c = c.nextElementSibling) d = Math.max(d, 1 + treeDepth(c));
    return d;
  }
  function isCompactRow(el) {
    if (!el.firstElementChild || !el.firstElementChild.nextElementSibling) return false;
    if (el.querySelector("button, input, textarea, a")) return false;
    if (treeDepth(el) > 3) return false;
    var t = textOf(el, false);
    return t.length > 0 && t.length < 80;
  }

  // Credits scroll past on their own and only the visible lines are on the page; the credits
  // component has all of them, so they are read from there, one item per line.
  function creditItems(el, out) {
    var f = fiberOf(el);
    for (var d = 0; f && d < 6; d++, f = f.return) {
      var p = f.memoizedProps;
      if (p && Array.isArray(p.lines)) {
        var n = 0;
        p.lines.forEach(function (line) {
          var t = clean(elemText(line && line.data && line.data.node));
          if (t) out.push({ el: el, vkey: "credit" + (n++), kind: "text", role: "", label: t, interactive: false });
        });
        return true;
      }
    }
    return false;
  }

  // A foldout (expandable section, or an entry in a foldout list): its header is one item,
  // "Road Basics, expanded"; what is inside follows only while it is open.
  function foldoutItems(el, out) {
    var header = null, content = null;
    for (var c = el.firstElementChild; c; c = c.nextElementSibling) {
      if (!header && hasCls(c, "header")) header = c;
      else if (!content && hasCls(c, "content")) content = c;
    }
    if (!header) return false;
    if (isShown(header)) {
      var label = textOf(header, true, true) || textOf(header, true);
      var expandable = !!content || !!header.querySelector("[class*='toggle_']");
      var it = { el: header, kind: "control", role: expandable ? "expander" : "button", interactive: true, label: label, value: "" };
      if (expandable) it.expanded = !!(content && (hasToken(content, "foldout-expanded") || content.firstElementChild));
      if (hasToken(el, "selected") && !expandable) it.selected = true;
      var clickTarget = hasHandler(header) ? header : (header.querySelector("*") && [].slice.call(header.querySelectorAll("*")).filter(hasHandler)[0]) || header;
      it.clickEl = clickTarget;
      out.push(it);
    }
    if (content) for (var k = content.firstElementChild; k; k = k.nextElementSibling) walk(k, out, null);
    return true;
  }

  // The game's "Select" action handler that belongs to this element alone (no other page element
  // between them). With a controller, some things have no button and are chosen this way, like the
  // game mode cards in New Game.
  function selectActionOf(el) {
    var f = fiberOf(el);
    for (var d = 0; f && d < 25; d++, f = f.return) {
      if (d > 0 && typeof f.type === "string") return null;
      var p = f.memoizedProps;
      if (p && p.actions && typeof p.actions.Select === "function") return p.actions.Select;
    }
    return null;
  }
  function selectableItems(el, out, field) {
    if (hasHandler(el) || isControl(el) || el.querySelector("button, input, textarea, a")) return false;
    var sel = selectActionOf(el);
    if (!sel) return false;
    var titleEl = el.querySelector("[class^='title_'], [class*=' title_']");
    var label = titleEl ? textOf(titleEl, true) : "";
    if (!label) return false;
    if (isShown(el)) out.push({ el: el, kind: "control", role: "button", interactive: true, label: label, value: "", selectAction: sel });
    var inner = [];
    for (var c = el.firstElementChild; c; c = c.nextElementSibling) walk(c, inner, field);
    inner.forEach(function (i) { if (!(i.kind === "text" && i.label === label)) out.push(i); });
    return true;
  }

  // The game's own slider component in panels (tax rates and others): a "slider_" element whose
  // React props have a value, a range (start to end) and onChange. Read as a slider with the
  // label of its group; Left and Right change it (adjust).
  function reactSliderOf(el) {
    if (!clsStarts(el, "slider_")) return null;
    var f = fiberOf(el);
    for (var d = 0; f && d < 16; d++, f = f.return) {
      var p = f.memoizedProps;
      if (p && typeof p === "object" && typeof p.value === "number" && typeof p.start === "number" && typeof p.end === "number" && typeof p.onChange === "function") return p;
    }
    return null;
  }
  function reactSliderItem(el, p) {
    var it = { el: el, kind: "rslider", role: "slider", interactive: true, label: "", value: "", sliderProps: p };
    // Its name: the nearest text before it ("Budget", "Service Fee", or a tax group's "Residential").
    for (var up = el, lv = 0; up && lv < 5 && !it.label; up = up.parentElement, lv++) {
      for (var sib = up.previousElementSibling; sib && !it.label; sib = sib.previousElementSibling) {
        var st = textOf(sib, true);
        if (st && !/^[\s+\-−¢\d.,%]+$/.test(st)) it.label = st;
      }
    }
    // Its group: the nearest container with a title, and the text showing its value ("10 %").
    for (var a = el.parentElement, d = 0; a && d < 7; a = a.parentElement, d++) {
      var t = a.querySelector("[class^='title_'], [class*=' title_']");
      if (!it.label && t && !t.contains(el)) it.label = textOf(t, true);
      var r = a.querySelector("[class^='rate_'], [class^='value_']");
      if (!it.valueEl && r && !r.contains(el)) it.valueEl = r;
      if (it.label && it.valueEl) break;
    }
    it.value = it.valueEl ? textOf(it.valueEl, false) : String(p.value);
    it.disabled = !!p.disabled;
    return it;
  }

  function walk(el, out, field) {
    if (el.nodeType !== 1 || skipEl(el)) return;
    var rsp = reactSliderOf(el);
    if (rsp) { if (isShown(el)) out.push(reactSliderItem(el, rsp)); return; }
    if (hasCls(el, "credits-renderer") && creditItems(el, out)) return;
    if (hasCls(el, "foldout-item") && foldoutItems(el, out)) return;
    if (VIEW === "gameui" && selectableItems(el, out, field)) return;
    var w = widgetOf(el);
    if (w && isFieldWidgetType(w.props.__Type)) {
      if (isShown(el)) out.push(widgetItem(el, w));
      return;
    }
    if (isControl(el)) {
      if (isShown(el)) out.push(controlItem(el, field));
      return;
    }
    if (isFieldContainer(el)) { fieldItems(el, out); return; }
    if (VIEW === "gameui" && el.closest && el.closest("[class^='game-main-screen_']") && !hasHandler(el) && isCompactRow(el)) {
      if (isShown(el)) out.push(textItem(el, textOf(el, false)));
      return;
    }
    var own = ownText(el);
    if (own) {
      var sub = [];
      for (var c = el.firstElementChild; c; c = c.nextElementSibling) walk(c, sub, field);
      if (isShown(el)) {
        var txt = textOf(el, true);
        if (hasHandler(el) && !sub.some(function (i) { return i.interactive; })) {
          out.push(controlItem(el, field, txt));
          return;
        }
        if (txt) out.push(textItem(el, txt));
      }
      sub.forEach(function (i) { if (i.interactive) out.push(i); });
      return;
    }
    if (hasHandler(el) && !hasCls(el, "panel-backdrop") && !hasCls(el, "field")) {
      var inner = [];
      for (var c2 = el.firstElementChild; c2; c2 = c2.nextElementSibling) walk(c2, inner, field);
      if (!inner.some(function (i) { return i.interactive; })) {
        if (isShown(el)) {
          var t = clean(inner.map(function (i) { return i.label; }).join(" ")) || textOf(el, false);
          out.push(controlItem(el, field, t));
        }
        return;
      }
      inner.forEach(function (i) { out.push(i); });
      return;
    }
    for (var ch = el.firstElementChild; ch; ch = ch.nextElementSibling) walk(ch, out, field);
  }

  // A field is a row with a label element and a value or control: "Theme  European".
  function fieldLabelEl(el) {
    for (var c = el.firstElementChild; c; c = c.nextElementSibling) {
      if (clsStarts(c, "label")) return c;
    }
    return null;
  }
  function isFieldContainer(el) {
    if (!clsStarts(el, "field") && !clsStarts(el, "toggle-item") && !hasCls(el, "dismiss")) return false;
    var lab = fieldLabelEl(el);
    return !!(lab && clean(textOf(lab, false)));
  }
  function fieldItems(el, out) {
    var lab = fieldLabelEl(el);
    var label = textOf(lab, false);
    var sub = [];
    for (var c = el.firstElementChild; c; c = c.nextElementSibling) if (c !== lab) walk(c, sub, el);
    var first = null;
    for (var i = 0; i < sub.length; i++) if (sub[i].interactive) { first = sub[i]; break; }
    if (!first) {
      if (!isShown(el)) return;
      var vals = [];
      for (var c2 = el.firstElementChild; c2; c2 = c2.nextElementSibling) if (c2 !== lab) vals.push(textOf(c2, false));
      var v = clean(vals.join(" "));
      out.push(textItem(el, v ? label + ": " + v : label));
      return;
    }
    var shownLabel = false;
    sub.forEach(function (it) {
      if (it === first) {
        // The control's own text becomes its value: "City Name, Escomb, edit".
        if (it.label && it.label !== label && it.role !== "button") it.value = it.value || it.label;
        else if (it.label && it.label !== label && it.role === "button") it.value = it.label;
        it.label = label;
        it.fieldEl = el;
        if (isDisabled(el)) it.disabled = true;
        shownLabel = true;
      }
      out.push(it);
    });
    if (!shownLabel) out.unshift(textItem(el, label));
  }

  function textItem(el, text) {
    return { el: el, kind: "text", role: "", label: clean(text), interactive: false };
  }

  function roleOf(el) {
    var tag = el.tagName;
    if (tag === "INPUT" || tag === "TEXTAREA") return "edit";
    if (tag === "BUTTON" && hasCls(el, "toggle")) return "toggle button";
    if (hasCls(el, "radio-toggle")) return "radio button";
    if (hasCls(el, "toggle") || hasCls(el, "checkbox") || /Checkbox-module|Toggle-module/.test(el.className || "")) return "checkbox";
    if (hasCls(el, "dropdown-toggle")) return "dropdown";
    if (hasCls(el, "tab")) return "tab";
    if (tag === "A") return "link";
    return "button";
  }

  var classHints = [
    ["back-button", "Back"], ["close-button", "Close"], ["closeButton", "Close"], ["CloseButton", "Close"], ["dice-button", "Random"],
    ["prev", "Previous"], ["next", "Next"], ["advanced-toggle", "Show advanced"], ["search-input", "Search"],
    ["page-button", "Page"], ["favorite", "Favorite"], ["delete", "Delete"], ["info", "Information"]
  ];

  // The tooltip around a control: a "tooltip" prop, or a tooltip component (title plus description
  // or shortcut) that wraps it. Returns the title; the description is kept in lastTooltipDescription.
  var lastTooltipDescription = "";
  function tooltipOf(el) {
    lastTooltipDescription = "";
    var f = fiberOf(el);
    var hosts = 0;
    for (var d = 0; f && d < 50; d++, f = f.return) {
      if (typeof f.type === "string" && d > 0 && ++hosts > 4) break;
      var p = f.memoizedProps;
      if (!p || typeof p !== "object") continue;
      var t = p.tooltip !== undefined && p.tooltip !== null ? p.tooltip : null;
      if (t === null && typeof f.type !== "string" && p.title !== undefined && p.title !== null &&
          (typeof p.title === "string" || p.description !== undefined || p.shortcut !== undefined)) {
        t = p.title;
        lastTooltipDescription = clean(tr(p.description));
      }
      if (t !== null) {
        var s = clean(tr(t));
        if (s) return s;
      }
    }
    return "";
  }

  // The tooltip the game shows for a control, looked for inside it: the toolbar and the city
  // panels put a tooltip component with a title and description inside their buttons.
  function innerTooltip(el) {
    var f = fiberOf(el);
    if (!f) return null;
    var stack = [f.child], seen = 0;
    while (stack.length && seen < 300) {
      var c = stack.pop();
      if (!c) continue;
      seen++;
      var p = c.memoizedProps;
      if (p && typeof c.type !== "string" && typeof p === "object" && p.title !== undefined && p.title !== null && (p.description !== undefined || p.shortcut !== undefined || p.tooltip !== undefined || p.locked !== undefined)) {
        var t = clean(tr(p.title));
        if (t) return { title: t, description: clean(tr(p.description)) };
      }
      if (c.sibling) stack.push(c.sibling);
      if (c.child) stack.push(c.child);
    }
    return null;
  }

  // Buildings, roads and other things to place (the toolbar's menus): the game's entry for it,
  // { __Type: "toolbar.Asset", name, locked, ... }, found a little above its button.
  function assetEntryOf(el) {
    var f = fiberOf(el), hosts = 0;
    for (var d = 0; f && d < 60; d++, f = f.return) {
      if (typeof f.type === "string" && d > 0 && ++hosts > 6) return null;
      var p = f.memoizedProps;
      var item = p && (p.item || p.subCategory);
      if (item && typeof item === "object" && /Asset(Category)?$/.test(item.__Type || "") && item.name) return item;
    }
    return null;
  }
  function translateId(id) {
    var ctx = locCtx();
    if (!ctx) return "";
    try { var t = ctx.translate(id); return t ? clean(t) : ""; } catch (e) { return ""; }
  }

  function controlItem(el, field, presetText) {
    var role = roleOf(el);
    var it = { el: el, kind: "control", role: role, interactive: true, label: "", value: "" };
    var text = presetText !== undefined ? clean(presetText) : textOf(el, false);
    // A saved game in Load Game: "Bodmin 4, population 144, saved 2026-11-27 04:12 AM, European".
    if (presetText === undefined) {
      var sTitle = el.querySelector("[class^='title_']"), sPop = el.querySelector("[class^='population-value_']"), sDate = el.querySelector("[class^='full-width-digits_']");
      if (sTitle && sPop && sDate) {
        var themeIcon = el.querySelector("[class^='theme-icon_']");
        var theme = themeIcon ? textOf(themeIcon, false) : "";
        var when = textOf(sDate, false);
        var dm = /(\d{4})-\s*(\d{1,2})-\s*(\d{1,2})\s*(\d{1,2}:\d{2})\s*(AM|PM)?/i.exec(when);
        var months = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
        if (dm) when = parseInt(dm[3], 10) + " " + (months[parseInt(dm[2], 10) - 1] || dm[2]) + " " + dm[1] + ", " + dm[4] + (dm[5] ? " " + dm[5] : "");
        presetText = textOf(sTitle, false) + ", population " + textOf(sPop, false) + ", saved " + when + (theme ? ", " + theme : "");
        text = clean(presetText);
      }
    }
    if (presetText === undefined && VIEW === "gameui" && !textOf(el, false, true)) {
      var asset = assetEntryOf(el);
      if (asset) {
        var isCategory = /Category$/.test(asset.__Type);
        text = translateId((isCategory ? "SubServices.NAME[" : "Assets.NAME[") + asset.name + "]") || humanize(asset.name);
        var ad = translateId("Assets.DESCRIPTION[" + asset.name + "]");
        if (ad) it.description = ad;
        if (asset.locked) it.locked = true;
        it.asset = asset;
        presetText = text;
      }
    }
    // Controls that are only an icon (and maybe a number) are named by their tooltip when they have one:
    // "Roads" not the icon file, "Population, 0".
    if (presetText === undefined && role !== "edit") {
      var tip = innerTooltip(el);
      if (tip) {
        var plain = textOf(el, false, true);
        text = plain && plain !== tip.title ? tip.title + ", " + plain : tip.title;
        if (!plain) {
          var iconText = textOf(el, false);
          if (/^happiness: /i.test(iconText)) text = tip.title + ", " + iconText.replace(/^happiness: /i, "");
        }
        if (tip.description) it.description = tip.description;
      } else if (!textOf(el, false, true)) {
        // Only an icon: the tooltip from the component around it, if there is one.
        var up = tooltipOf(el);
        if (up) {
          text = up;
          // The speed button shows its speed only as an icon: "Game Speed, 2".
          var spd = /SimulationSpeed(\d)/.exec(String(iconSrc(el) || [].slice.call(el.querySelectorAll("*")).map(iconSrc).join(" ")));
          if (spd) text = up + ", " + spd[1];
          if (lastTooltipDescription) it.description = lastTooltipDescription;
          // Keep what its icons say: "Happiness, happiness: neutral" -> the level.
          var withIcons = textOf(el, false);
          if (/^happiness: /i.test(withIcons)) text = up + ", " + withIcons.replace(/^happiness: /i, "");
        }
        else {
          // No tooltip: the name of the game action the button stands for ("Radio Panel").
          var sc = null, ff = fiberOf(el);
          for (var sd = 0; ff && sd < 16 && !sc; sd++, ff = ff.return) if (ff.memoizedProps && typeof ff.memoizedProps.shortcut === "string") sc = ff.memoizedProps.shortcut;
          if (sc) text = sc;
        }
      }
    }
    if (role === "edit") {
      var p = propsOf(el) || {};
      it.value = el.value !== undefined ? String(el.value) : "";
      var ph = p.placeholder ? clean(tr(p.placeholder)) : "";
      // While empty, the game shows the placeholder as the field's text.
      if (hasToken(el, "placeholder")) { if (!ph) ph = clean(it.value); it.value = ""; }
      if (!ph && p.vkTitle) ph = clean(tr(p.vkTitle));
      if (!ph && p["vk-title"]) ph = clean(tr(p["vk-title"]));
      it.label = ph || tooltipOf(el);
      if (!it.label) it.label = hintFromClass(el);
      if (el.getAttribute("type") === "password") it.password = true;
    } else {
      it.label = text;
    }
    if (hasCls(el, "version") && it.label) it.label = "Version " + it.label;
    if (VIEW === "modsui" && it.label && /Author-module/.test((el.className || "") + " " + (el.parentElement && el.parentElement.className || ""))) it.label = "by " + it.label;
    // Links whose text is a web address: say the site, not the whole address.
    var url = /^https?:\/\/([^\/?#]+)/i.exec(it.label);
    if (url) { it.label = url[1].replace(/^www\./, ""); it.role = "link"; }
    else if (hasCls(el, "link") || hasCls(el, "legal-link")) it.role = "link";
    if (!it.label && role !== "edit") it.label = tooltipOf(el);
    if (!it.label) it.label = hintFromClass(el);
    if (!it.label) {
      var icons = [];
      var all = [el].concat([].slice.call(el.querySelectorAll("*")));
      all.forEach(function (c) { var n = iconName(iconSrc(c)); if (n) icons.push(n); });
      it.label = icons.join(" ");
    }
    if (!it.label && (role === "checkbox" || role === "radio button")) {
      var sibs = [].slice.call(el.parentElement ? el.parentElement.children : []).filter(function (s) { return s.className === el.className || roleOf(s) === role; });
      if (sibs.length > 1) it.label = (sibs.indexOf(el) + 1) + " of " + sibs.length;
    }
    if (role === "toggle button") it.checked = hasToken(el, "checked") || hasToken(el, "selected");
    if (role === "checkbox" || role === "radio button") {
      it.checked = hasToken(el, "checked") || !!el.querySelector(".checked");
      if (VIEW === "modsui") it.checked = /--checked|checked/i.test(el.className || "");
    }
    if (hasToken(el, "selected") || hasToken(el, "active") || /module__active|--active|--selected/.test(el.className || "")) it.selected = true;
    it.disabled = isDisabled(el);
    if (clsStarts(el, "locked_")) it.locked = true;
    if (role === "dropdown" && field) it.value = text;
    // Rows of page dots (What's new and similar): "Page 2 of 7", selected when it is the page shown.
    var par = el.parentElement;
    if (par && hasCls(par, "page-selector") && (role === "checkbox" || role === "radio button")) {
      var dots = [].slice.call(par.children).filter(function (s) { return roleOf(s) === role; });
      it.role = "page";
      it.label = "Page " + (dots.indexOf(el) + 1) + " of " + dots.length;
      it.selected = !!it.checked;
      delete it.checked;
    }
    return it;
  }

  function hintFromClass(el) {
    for (var i = 0; i < classHints.length; i++) {
      if (hasCls(el, classHints[i][0]) || clsStarts(el, classHints[i][0] + "_") || (el.className && String(el.className).indexOf(classHints[i][0]) >= 0 && VIEW === "modsui")) return classHints[i][1];
    }
    return "";
  }

  function shortType(t) { return String(t || "").replace(/^.*\./, ""); }

  function widgetItem(el, w) {
    var p = w.props;
    var type = shortType(p.__Type);
    var it = { el: el, kind: "widget", widget: w, wtype: type, interactive: true, label: "", value: "" };
    var lab = el.querySelector("[class*='label_']");
    it.label = lab ? textOf(lab, false) : "";
    if (!it.label) it.label = clean(tr(p.displayName));
    it.disabled = !!p.disabled || hasToken(el, "disabled");
    if (/ToggleField$/.test(type)) {
      it.role = "checkbox";
      it.checked = !!p.value;
    } else if (/SliderField$/.test(type)) {
      it.role = "slider";
      var vEl = el.querySelector("[class^='value_']");
      it.value = vEl ? textOf(vEl, false) : String(p.value);
    } else if (/EnumField$/.test(type)) {
      it.role = "dropdown";
      it.value = enumText(p) || dropdownText(el);
    } else if (/DropdownField$/.test(type)) {
      it.role = "dropdown";
      it.value = dropdownText(el) || itemsText(p);
    } else if (/StringInputField$/.test(type)) {
      it.role = "edit";
      it.value = p.value === null || p.value === undefined ? "" : String(p.value);
      it.input = el.querySelector("input, textarea");
    } else if (/InputBindingField$/.test(type)) {
      it.role = "key binding";
      var parts = [];
      el.querySelectorAll("button").forEach ? null : null;
      var btns = el.querySelectorAll("button");
      for (var i = 0; i < btns.length; i++) { var bt = textOf(btns[i], false); if (bt) parts.push(bt); }
      it.value = parts.length ? parts.join(", ") : textOf(el, false).replace(it.label, "");
      it.bindButtons = btns;
    } else if (/DirectoryPickerField$/.test(type)) {
      it.role = "folder";
      it.value = clean(textOf(el, false).replace(it.label, ""));
    } else {
      it.role = "";
      it.interactive = false;
      it.kind = "text";
      var rest = clean(textOf(el, false).replace(it.label, ""));
      it.label = rest ? it.label + ": " + rest : it.label;
    }
    var desc = clean(tr(p.description));
    if (desc) it.description = desc;
    return it;
  }

  function sameValue(a, b) {
    try { return JSON.stringify(a) === JSON.stringify(b); } catch (e) { return a === b; }
  }
  function enumText(p) {
    var m = p.enumMembers || [];
    for (var i = 0; i < m.length; i++) if (sameValue(m[i].value, p.value)) return clean(tr(m[i].displayName));
    return "";
  }
  function itemsText(p) {
    var m = p.items || [];
    for (var i = 0; i < m.length; i++) if (sameValue(m[i].value, p.value)) return clean(tr(m[i].displayName));
    return "";
  }
  function dropdownText(el) {
    var t = el.querySelector("[class*='dropdown-toggle_']");
    return t ? textOf(t, false) : "";
  }

  function precedes(a, b) {
    try { return !!(a.compareDocumentPosition(b) & 4); } catch (e) { return true; }
  }
  // The title of the card or section an element is in, to tell same-named buttons apart.
  function contextTitle(el, root) {
    var a = el.parentElement;
    for (var d = 0; a && a !== root && d < 8; d++, a = a.parentElement) {
      var all = a.querySelectorAll("*");
      for (var i = 0; i < all.length; i++) {
        var c = all[i];
        if (c === el || el.contains(c) || c.contains(el)) continue;
        if (clsStarts(c, "title") && precedes(c, el)) {
          var t = textOf(c, true);
          if (t) return t;
        }
      }
    }
    return "";
  }

  // ------------------------------------------------------------------ layers and screens

  // The open layers, bottom to top: the menu, then dialogs and popups. What is later in the
  // page is drawn on top, so the last layer with something to use is the one being looked at.
  function layerEls() {
    var out = [];
    var app = document.querySelector("[class^='app-container_']");
    if (app) {
      for (var c = app.firstElementChild; c; c = c.nextElementSibling) {
        if (hasCls(c, "backdrop") || hasCls(c, "backdropImage") || hasCls(c, "debugging")) continue;
        out.push(c);
      }
    } else {
      var root = document.getElementById("root");
      if (root) out.push(root);
    }
    for (var b = document.body.firstElementChild; b; b = b.nextElementSibling) {
      if (b === app || b.tagName === "SCRIPT" || (app === null && b.id === "root")) continue;
      if (hasCls(b, "pointer-barrier") || /tooltip/i.test(b.className || "")) continue;
      out.push(b);
    }
    return out;
  }

  function findTop() {
    // data-cs2a-ignore is only set by hand from the inspector, for testing what is underneath.
    var ls = layerEls().filter(function (l) { return !(l.getAttribute && l.getAttribute("data-cs2a-ignore")); });
    for (var i = ls.length - 1; i >= 0; i--) {
      if (!isShown(ls[i]) && ls[i].children.length === 0) continue;
      var items = collect(ls[i]);
      if (items.some(function (it) { return it.interactive; })) return { el: ls[i], items: items };
    }
    var any = ls.length ? ls[ls.length - 1] : document.body;
    return { el: any, items: collect(any) };
  }

  var lastTitleEl = null;
  function screenTitle(layer, items) {
    var el = layer;
    if (VIEW === "modsui") {
      var active = el.querySelector("[class*='MenuItem-module__active']");
      return "Paradox Mods" + (active ? ", " + textOf(active, false) : "");
    }
    if (hasCls(el, "game-main-screen")) {
      // The city: the title is the open panel's, if any.
      var ph = el.querySelector("[class^='panel_'] [class^='header_'] [class*='title_']");
      // The newest panel is the last whole panel in the page (panels can hold smaller panels).
      var all = [];
      [].slice.call(el.querySelectorAll("[class^='panel_']")).forEach(function (pn) {
        if (pn.parentElement && pn.parentElement.closest("[class^='panel_']")) return;
        for (var hc = pn.firstElementChild; hc; hc = hc.nextElementSibling) {
          if (!clsStarts(hc, "header_")) continue;
          var tt = hc.querySelector("[class*='title_']");
          if (tt && textOf(tt, true)) all.push(tt);
          break;
        }
      });
      // A selected building also shows a small tool panel (Upgrades); its own panel comes first.
      var notTool = all.filter(function (t) { return !t.closest("[class^='tool-layout_']"); });
      if (notTool.length) all = notTool;
      ph = all.length ? all[all.length - 1] : null;
      lastTitleEl = ph;
      // The Info Views menu (I) is a grid of picture buttons with no title of its own.
      if (!ph && infoviewMenu(el)) { lastTitleEl = infoviewMenu(el); return "Info Views"; }
      return ph ? textOf(ph, true) : "";
    }
    if (el.querySelector("[class^='master-screen_']")) return hasCls(el, "pause-menu") ? "Pause menu" : "Main menu";
    if (hasCls(el, "dropdown-popup")) return "";
    if (el.querySelector("[class^='whats-new-panel_']")) return "What's new";
    if (el.querySelector("[class*='input-rebinding']")) return "Press the new key";
    var head = el.querySelector("[class^='header-title_'] [class^='title_'], [class^='title_']");
    if (head) { var t = textOf(head, true); if (t) return t; }
    var h = el.querySelector("[class^='header_']");
    if (h) { var t2 = textOf(h, true); if (t2) return t2; }
    return "";
  }

  function isMenuLayer(layer) {
    return hasCls(layer, "menu-ui") || hasCls(layer, "pause-menu") || hasCls(layer, "game-main-screen") || (VIEW === "modsui" && layer.id === "root");
  }

  // ------------------------------------------------------------------ the reading position

  var state = {
    layer: null, items: [], index: -1, title: "", screenKey: "",
    remembered: [], // [layerEl, title, el] of earlier screens, to come back to the same place
    lastSpoken: ""
  };

  function remember() {
    var cur = state.items[state.index];
    if (!state.layer || !cur || isHeaderButton(cur)) return;
    state.remembered = state.remembered.filter(function (r) { return !(r[0] === state.layer && r[1] === state.title); });
    state.remembered.push([state.layer, state.title, cur.el, cur.label]);
    if (state.remembered.length > 30) state.remembered.shift();
  }
  function recalled(layer, title) {
    for (var i = state.remembered.length - 1; i >= 0; i--) {
      var r = state.remembered[i];
      if (r[0] === layer && r[1] === title) return r;
    }
    return null;
  }

  function indexOfEl(items, el) {
    if (!el) return -1;
    for (var i = 0; i < items.length; i++) if (items[i].el === el) return i;
    for (var j = 0; j < items.length; j++) if (items[j].el.contains(el) || el.contains(items[j].el)) return j;
    return -1;
  }

  function initialIndex(items, layer) {
    var firstInteractive = -1, textBefore = 0;
    for (var i = 0; i < items.length; i++) {
      if (items[i].interactive) {
        if (firstInteractive < 0 && !isHeaderButton(items[i]) && !items[i].disabled) firstInteractive = i;
      } else if (firstInteractive < 0) textBefore++;
    }
    for (var vc = 0; vc < items.length; vc++) if (items[vc].vkey !== undefined) return vc;
    // Start on the selected tab, list entry or dropdown choice (not on a selected page dot).
    for (var s = 0; s < items.length; s++) if (items[s].selected && items[s].role !== "page") return s;
    if (!isMenuLayer(layer) && textBefore > 6) {
      // A document (agreements, policies): start reading at its first line.
      for (var t = 0; t < items.length; t++) if (!items[t].interactive) return t;
    }
    if (firstInteractive >= 0) return firstInteractive;
    return items.length ? 0 : -1;
  }
  function isHeaderButton(it) {
    return it.label === "Back" || it.label === "Close" || hasCls(it.el, "back-button") || hasCls(it.el, "header-button");
  }

  function describe(it) {
    if (!it) return "";
    if (it.kind === "text") return it.label;
    var parts = [];
    if (it.context) parts.push(it.context);
    if (it.label) parts.push(it.label);
    if (it.role === "edit") parts.push(it.password ? (it.value ? "password, " + it.value.length + " characters" : "") : it.value);
    else if (it.value && it.value !== it.label) parts.push(it.value);
    if (it.pos) parts.push(it.pos);
    if (it.role) parts.push(it.role);
    if (it.role === "checkbox" || it.role === "radio button") parts.push(it.checked ? "checked" : "not checked");
    if (it.role === "toggle button") parts.push(it.checked ? "pressed" : "not pressed");
    if (it.role === "expander") parts.push(it.expanded ? "expanded" : "collapsed");
    if (it.selected) parts.push("selected");
    if (it.locked) parts.push("locked");
    if (it.disabled) parts.push("unavailable");
    return parts.filter(function (p) { return p && String(p).trim(); }).join(", ");
  }

  // Text of a dialog's message: the text before its first control, kept short.
  function dialogSummary(items) {
    var out = [], len = 0;
    for (var i = 0; i < items.length && out.length < 4 && len < 400; i++) {
      if (items[i].interactive) break;
      if (items[i].label === state.title) continue;
      out.push(items[i].label);
      len += items[i].label.length;
    }
    return out.join(". ");
  }

  // The game's current input: 1 when a controller was used last, 0 for keyboard and mouse.
  var controlScheme = 0, schemeSub = null;
  function watchControlScheme() {
    if (schemeSub || VIEW !== "gameui") return;
    try {
      schemeSub = window["cs2/api"].bindValue("input", "controlScheme").subscribe();
      controlScheme = schemeSub.value;
      schemeSub.setChangeListener(function (v) { controlScheme = v; });
      cleanups.push(function () { try { schemeSub.dispose(); } catch (e) { } schemeSub = null; });
    } catch (e) { log("ERROR control scheme: " + e); }
  }
  function controllerActive() { return controlScheme === 1; }

  // ---- controller: the game moves its own focus with a gamepad and marks that element "focused".
  // The innermost marked element in the layer is where the controller is.
  function gameFocus(layer) {
    var all;
    try { all = layer.querySelectorAll(".focused"); } catch (e) { return null; }
    var best = null;
    for (var i = 0; i < all.length; i++) {
      var el = all[i];
      if (skippedByExit(el)) continue;
      if (!best || best.contains(el)) best = el;
    }
    return best;
  }
  function skippedByExit(el) {
    for (var a = el; a && a !== document.body; a = a.parentElement) {
      if (clsStarts(a, "exit-active_") || clsStarts(a, "exit_") || clsStarts(a, "exit-done_")) return true;
    }
    return false;
  }
  // The item for a focused element: the item itself, the item around it, or the only item inside it.
  function itemForFocus(items, f) {
    if (!f) return -1;
    var i;
    for (i = 0; i < items.length; i++) if (items[i].el === f || items[i].fieldEl === f) return i;
    for (i = 0; i < items.length; i++) if (items[i].el.contains(f)) return i;
    var inside = [];
    for (i = 0; i < items.length; i++) if (f.contains(items[i].el) && items[i].interactive) inside.push(i);
    return inside.length === 1 ? inside[0] : -1;
  }

  function refresh(announce) {
    if (VIEW === "gameui") { hookGameActions(); watchControlScheme(); }
    var top = findTop();
    var layerChanged = top.el !== state.layer;
    var title = screenTitle(top.el, top.items);
    // Only the layer's first class: fade-in and fade-out add classes to it for a moment.
    var key = title + "|" + String(top.el.className || "").split(" ")[0];
    var screenChanged = layerChanged || key !== state.screenKey;
    var cur = state.items[state.index];
    var curText = cur ? describe(cur) : "";
    if (screenChanged) remember();
    var oldLayer = state.layer;
    state.layer = top.el;
    state.items = top.items;
    state.title = title;
    state.screenKey = key;
    var focus = controllerActive() ? gameFocus(top.el) : null;
    var focusIdx = itemForFocus(top.items, focus);
    var onMap = computeMapFocus(top.el, title);
    setMapFocus(onMap);
    // On the map the cursor speaks (MapCursor.cs); the buttons around the map stay quiet.
    if (onMap) announce = false;
    if (screenChanged) {
      var idx = -1, back = null;
      if (focusIdx >= 0) idx = focusIdx;
      else if (!(hasCls(top.el, "game-main-screen") && title)) {
        // Menus: come back to where you were. (In the city a panel always starts inside itself.)
        back = recalled(top.el, title);
        idx = back && document.body.contains(back[2]) ? indexOfEl(top.items, back[2]) : -1;
        if (back && idx < 0) for (var bi = 0; bi < top.items.length; bi++) if (top.items[bi].interactive && top.items[bi].label === back[3]) { idx = bi; break; }
      }
      if (idx < 0 && hasCls(top.el, "game-main-screen") && title) {
        // A panel opened in the city: start inside it, not on the button that opened it.
        var pe = lastTitleEl && lastTitleEl.closest ? lastTitleEl.closest("[class^='panel_']") : null;
        if (pe) {
          for (var pi = 0; pi < top.items.length && idx < 0; pi++) { var po = top.items[pi]; if (pe.contains(po.el) && po.interactive && !po.disabled && !isHeaderButton(po)) idx = pi; }
          for (var pj = 0; pj < top.items.length && idx < 0; pj++) if (pe.contains(top.items[pj].el) && top.items[pj].label !== title) idx = pj;
          // A building's panel starts with its rename box: start on its first line of information.
          if (idx >= 0 && top.items[idx].role === "edit") {
            for (var pk = idx + 1; pk < top.items.length; pk++) {
              var pt = top.items[pk];
              if (!pe.contains(pt.el)) break;
              if (!pt.interactive && pt.label && pt.label !== title) { idx = pk; break; }
            }
          }
          // The panel's contents may arrive a moment after its title: move in when they do.
          if (idx < 0) state.pendingPanel = { el: pe, until: Date.now() + 2000 };
        }
      }
      if (idx < 0) idx = initialIndex(top.items, top.el);
      state.index = idx;
      state.focusEl = focus;
      if (announce !== false) announceScreen(!back, oldLayer && hasCls(oldLayer, "dropdown-popup"));
      return true;
    }
    if (state.pendingPanel) {
      var pp = state.pendingPanel;
      if (Date.now() > pp.until || !document.body.contains(pp.el)) state.pendingPanel = null;
      else for (var q = 0; q < top.items.length; q++) {
        var qo = top.items[q];
        if (pp.el.contains(qo.el) && qo.interactive && !qo.disabled && !isHeaderButton(qo)) {
          state.pendingPanel = null;
          state.index = q;
          if (announce !== false) { say(describe(qo)); hover(qo); }
          return false;
        }
      }
    }
    var keep = -1;
    if (cur && cur.vkey !== undefined) {
      for (var vk = 0; vk < top.items.length; vk++) if (top.items[vk].vkey === cur.vkey) { keep = vk; break; }
    } else if (cur) keep = indexOfEl(top.items, cur.el);
    if (keep >= 0) state.index = keep;
    else if (state.index >= top.items.length) state.index = top.items.length - 1;
    else if (state.index < 0 && top.items.length) state.index = initialIndex(top.items, top.el);
    // The controller moved the game's focus: follow it and say where it is (not right after a new
    // screen was announced, when the game is still placing its focus).
    if (focus && focus !== state.focusEl && focusIdx >= 0) {
      state.focusEl = focus;
      if (focusIdx !== state.index || !cur) {
        state.index = focusIdx;
        if (announce !== false && Date.now() - lastScreenAnnounce > 500) { say(describe(state.items[focusIdx])); scrollIntoView(state.items[focusIdx].el); }
        return false;
      }
    }
    state.focusEl = focus || state.focusEl;
    // The controller changed the value of the focused item (slider, switch): say the new value.
    if (announce !== false && focus && focusIdx === state.index && cur && !quietUntilAfter()) {
      var now = state.items[state.index];
      var nowText = describe(now);
      if (nowText !== curText && now.el === cur.el) say(changedPart(cur, now));
    }
    return false;
  }
  // After the mod itself changes something it says the result; the watcher stays quiet meanwhile.
  var ownChangeUntil = 0;
  function quietUntilAfter() { return Date.now() < ownChangeUntil; }
  function changedPart(before, after) {
    if ((after.role === "checkbox" || after.role === "radio button") && before.checked !== after.checked) return after.checked ? "checked" : "not checked";
    if (after.value !== before.value && after.value) return after.value;
    if (after.selected && !before.selected) return describe(after);
    return describe(after);
  }

  var lastScreenAnnounce = 0;
  function announceScreen(withSummary, quiet) {
    lastScreenAnnounce = Date.now();
    var parts = [];
    if (state.title && !quiet) parts.push(state.title);
    var layer = state.layer;
    if (withSummary && !isMenuLayer(layer) && !hasCls(layer, "dropdown-popup")) {
      var cur0 = state.items[state.index];
      if (!cur0 || cur0.interactive) {
        var sum = dialogSummary(state.items);
        if (sum) parts.push(sum);
      }
    }
    var cur = state.items[state.index];
    var curText = cur ? describe(cur) : "nothing here";
    if (state.title && curText.indexOf(state.title) === 0 && parts[0] === state.title) parts.shift();
    if (curText !== state.title) parts.push(curText);
    say(parts.join(". "));
    hover(cur);
  }

  // Let the game react as if the mouse were on the item: descriptions, hover sounds.
  var hovered = null;
  function hover(it) {
    var target = it ? (it.fieldEl || it.el) : null;
    if (hovered === target) return;
    try {
      if (hovered && document.body.contains(hovered)) {
        hovered.dispatchEvent(new MouseEvent("mouseleave", { bubbles: false }));
        hovered.dispatchEvent(new MouseEvent("mouseout", { bubbles: true }));
      }
      if (target) {
        target.dispatchEvent(new MouseEvent("mouseenter", { bubbles: false }));
        target.dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
      }
    } catch (e) { }
    hovered = target;
    if (it) scrollIntoView(it.el);
  }

  function scrollIntoView(el) {
    try {
      var a = el.parentElement;
      while (a && a !== document.body) {
        if (a.scrollHeight > a.clientHeight + 2) {
          var er = el.getBoundingClientRect(), ar = a.getBoundingClientRect();
          if (er.top < ar.top) a.scrollTop -= (ar.top - er.top) + 10;
          else if (er.bottom > ar.bottom) a.scrollTop += (er.bottom - ar.bottom) + 10;
        }
        a = a.parentElement;
      }
    } catch (e) { }
  }

  function move(delta, onlyInteractive, wrap) {
    refresh(true);
    var n = state.items.length;
    if (!n) { say("nothing here"); return; }
    var i = state.index;
    for (var step = 0; step < n; step++) {
      i += delta;
      if (i < 0 || i >= n) {
        if (wrap === false) { i = Math.max(0, Math.min(n - 1, i)); break; }
        i = (i + n) % n;
      }
      // Tab goes only to things that can be used now: not to "Continue Game, unavailable". The
      // arrows still reach them, so they can be heard.
      if (!onlyInteractive || (state.items[i].interactive && !state.items[i].disabled)) break;
    }
    state.index = i;
    speakCurrent();
  }
  function moveTo(i) {
    refresh(true);
    if (!state.items.length) { say("nothing here"); return; }
    state.index = Math.max(0, Math.min(state.items.length - 1, i));
    speakCurrent();
  }
  function speakCurrent() {
    var it = state.items[state.index];
    say(describe(it));
    hover(it);
  }

  // Jump to the next group: a heading (section label) or the next column or panel.
  function regionOf(el) {
    var a = el;
    while (a && a !== state.layer) {
      if (hasCls(a, "scrollable") || hasCls(a, "detail-section") || hasCls(a, "footer") || hasCls(a, "column") || hasCls(a, "menu") || hasCls(a, "detail")) return a;
      a = a.parentElement;
    }
    return state.layer;
  }
  function isHeading(it) {
    return it.kind === "text" && (it.el.closest && (it.el.closest("[class^='breadcrumbs_']") || clsStarts(it.el, "title") || clsStarts(it.el, "info-title") || /^H\d$/.test(it.el.tagName) || clsStarts(it.el, "h1") || clsStarts(it.el, "h2") || clsStarts(it.el, "h3")));
  }
  function jumpGroup(delta) {
    refresh(true);
    var n = state.items.length;
    if (!n) return;
    var cur = state.items[state.index];
    var curRegion = cur ? regionOf(cur.el) : null;
    for (var i = state.index + delta; i >= 0 && i < n; i += delta) {
      var it = state.items[i];
      if (isHeading(it) || regionOf(it.el) !== curRegion) {
        if (delta < 0) {
          // go to the start of that group
          var r = regionOf(it.el);
          while (i > 0 && !isHeading(state.items[i]) && regionOf(state.items[i - 1].el) === r) i--;
        }
        state.index = i;
        speakCurrent();
        return;
      }
    }
    say(delta > 0 ? "last group" : "first group");
  }

  // ------------------------------------------------------------------ doing things

  function fire(el, type) {
    try { el.dispatchEvent(new MouseEvent(type, { bubbles: true, cancelable: true })); } catch (e) { }
  }
  function click(el) {
    ownChangeUntil = Date.now() + 700;
    if (VIEW === "modsui") { fire(el, "mousedown"); fire(el, "mouseup"); }
    fire(el, "click");
  }

  function setWidgetValue(it, value) {
    var w = it.widget;
    var path = (w.parent.path || []).concat([w.path]);
    ownChangeUntil = Date.now() + 700;
    try {
      engine.trigger(w.parent.group + ".setValue", path, value);
    } catch (e) { log("setValue failed: " + e); }
  }

  // Say the item again once the game has redrawn it.
  function sayAfterChange(delay, onlyValue) {
    var el = state.items[state.index] && state.items[state.index].el;
    setTimeout(function () {
      refresh(false);
      var i = indexOfEl(state.items, el);
      if (i >= 0) state.index = i;
      var it = state.items[state.index];
      if (!it) return;
      if (onlyValue) {
        if (it.role === "checkbox" || it.role === "radio button") say(it.checked ? "checked" : "not checked");
        else say(it.value || describe(it));
      } else say(describe(it));
    }, delay || 150);
  }

  function activate() {
    refresh(true);
    var it = state.items[state.index];
    if (!it) return;
    if (it.disabled) { say(describe(it)); return; }
    if (it.kind === "text") { say(it.label); return; }
    if (it.kind === "widget") {
      var p = it.widget.props;
      if (it.role === "checkbox") { setWidgetValue(it, !p.value); sayAfterChange(150, true); return; }
      if (it.role === "slider") { say(it.value); return; }
      if (it.role === "edit") { startTyping(it.input || it.el.querySelector("input")); return; }
      if (it.role === "key binding") {
        var b = it.bindButtons && it.bindButtons[0];
        if (b) { click(b); }
        return;
      }
      var target = it.el.querySelector("[class*='dropdown-toggle_'], button") || it.el;
      click(target);
      return;
    }
    if (it.role === "edit") { startTyping(it.el); return; }
    if ((it.role === "tab" || it.role === "page" || it.role === "list item") && tabRowOf(it)) {
      var row = tabRowOf(it);
      openTab(row, row.indexOf(it));
      return;
    }
    if (it.selectAction) { ownChangeUntil = Date.now() + 700; try { it.selectAction(); } catch (e) { log("ERROR select: " + e); } return; }
    if (it.role === "expander") { click(it.clickEl || it.el); sayAfterChange(250, false); return; }
    // If pressing it shows new content on the same screen (an article, a panel's page), go there.
    var beforeEls = state.items.map(function (o) { return o.el; });
    var beforeKey = state.screenKey;
    var pressedEl = it.el, pressedLabel = it.label, pressedText = describe(it);
    // Look soon (snappy), and once more a little later for panels that take longer to draw.
    var landed = false;
    function lookForNew(last) {
      if (landed || state.screenKey !== beforeKey) return;
      refresh(true);
      if (state.screenKey !== beforeKey) return;
      var fresh = [];
      for (var n = 0; n < state.items.length; n++) if (beforeEls.indexOf(state.items[n].el) < 0) fresh.push(n);
      if (fresh.length < 3 && !last) return;
      if (fresh.length >= 3) {
        landed = true;
        // Land on the selected tab of what opened, else its first control, else its first line.
        var pick = -1;
        fresh.forEach(function (n2) { var o = state.items[n2]; if (pick < 0 && o.selected && o.role === "tab" && !o.disabled) pick = n2; });
        fresh.forEach(function (n2) { var o = state.items[n2]; if (pick < 0 && o.interactive && !o.disabled && !isHeaderButton(o)) pick = n2; });
        if (pick < 0) pick = fresh[0];
        state.index = pick;
        var first = state.items[pick];
        var where = contextTitle(first.el, state.layer) || pressedLabel;
        if (where && where !== first.label && first.label.indexOf(where) !== 0) say(where + ". " + describe(first));
        else say(describe(first));
        hover(first);
        return;
      }
      // Nothing new opened: say the button again if pressing it changed it (on, off, selected).
      var still = indexOfEl(state.items, pressedEl);
      if (still >= 0 && state.index === still) {
        var now = describe(state.items[still]);
        if (now !== pressedText) say(now);
      }
    }
    setTimeout(function () { lookForNew(false); }, 150);
    setTimeout(function () { lookForNew(true); }, 400);
    var target2 = it.clickEl || it.el;
    if (it.fieldEl && hasHandler(it.fieldEl) && !hasHandler(it.el)) target2 = it.fieldEl;
    click(target2);
    if (it.role === "checkbox" || it.role === "radio button") sayAfterChange(150, true);
  }

  function adjust(dir, big) {
    refresh(true);
    var it = state.items[state.index];
    if (!it || it.disabled) { if (it) say(describe(it)); return; }
    if (it.kind === "rslider") {
      var rp = reactSliderOf(it.el) || it.sliderProps;
      var rstep = (rp.gamepadStep || rp.step || 1) * (big ? 5 : 1);
      // The new value comes back from the game a little later: quick presses count on from the
      // value last set, not from the slider's not yet updated one.
      var pend = it.el.__cs2aPending;
      var base = pend && Date.now() - pend.t < 1500 ? pend.v : rp.value;
      var rv = Math.max(rp.start, Math.min(rp.end, base + dir * rstep));
      if (rv === base) { say(it.value + (dir < 0 ? ", lowest" : ", highest")); return; }
      it.el.__cs2aPending = { v: rv, t: Date.now() };
      ownChangeUntil = Date.now() + 700;
      try { rp.onChange(rv); } catch (e) { log("slider change failed: " + e); }
      sayAfterChange(150, true);
      return;
    }
    if (it.kind === "widget") {
      var p = it.widget.props;
      if (it.role === "slider") {
        var step = p.step || 1;
        if (big) step *= (p.stepMultiplier || 10);
        var v = Number(p.value) + dir * step;
        v = Math.round(v / (p.step || 1)) * (p.step || 1);
        v = Math.max(p.min, Math.min(p.max, v));
        v = Number(v.toFixed(6));
        if (v === p.value) { say(it.value); return; }
        setWidgetValue(it, v);
        sayAfterChange(150, true);
        return;
      }
      var list = p.enumMembers || p.items;
      if (list && list.length) {
        var cur = -1;
        for (var i = 0; i < list.length; i++) if (sameValue(list[i].value, p.value)) cur = i;
        var j = cur;
        for (var k = 0; k < list.length; k++) {
          j += dir;
          if (j < 0 || j >= list.length) { say(dir < 0 ? "first, " + it.value : "last, " + it.value); return; }
          if (!list[j].disabled) break;
        }
        setWidgetValue(it, list[j].value);
        sayAfterChange(200, true);
        return;
      }
      if (it.role === "checkbox") { setWidgetValue(it, dir > 0); sayAfterChange(150, true); return; }
    }
    // Expandable sections: Right opens, Left closes.
    if (it.role === "expander") {
      if ((dir > 0) !== !!it.expanded) { click(it.clickEl || it.el); sayAfterChange(250, false); }
      else say(describe(it));
      return;
    }
    // Tabs: Left and Right open the previous or next tab in the row.
    if (it.role === "tab" || it.role === "page") {
      var row = tabRowOf(it);
      if (row) {
        var at = row.indexOf(it);
        var to = at + dir;
        if (to < 0 || to >= row.length) { say(describe(it)); return; }
        openTab(row, to);
        return;
      }
    }
    say(describe(it));
  }

  // Page Up / Page Down: the next tab in the first row of tabs on the screen; with Control, the second row.
  function tabGroups() {
    var groups = [];
    var seen = [];
    state.items.forEach(function (it) {
      if (!it.interactive || !it.selected) return;
      var parent = it.el.parentElement;
      if (!parent || seen.indexOf(parent) >= 0) return;
      var sibs = state.items.filter(function (o) { return o.interactive && o.el.parentElement === parent; });
      if (sibs.length > 1) { seen.push(parent); groups.push(sibs); }
    });
    return groups;
  }
  function switchTab(dir, second) {
    refresh(true);
    var groups = tabGroups();
    var g = groups[second ? 1 : 0];
    if (!g) { say("no tabs here"); return; }
    var cur = -1;
    for (var i = 0; i < g.length; i++) if (g[i].selected) cur = i;
    openTab(g, (cur + dir + g.length) % g.length);
  }
  // The tab row the current item is in, if any.
  function tabRowOf(it) {
    var par = it.el.parentElement;
    var row = state.items.filter(function (o) { return o.interactive && o.el.parentElement === par && (o.role === "tab" || o.role === "page" || o.role === "list item"); });
    return row.length > 1 ? row : null;
  }
  function openTab(g, j) {
    var before = state.items.map(function (it) { return it.el; });
    var beforeText = state.items.map(function (it) { return it.label; });
    click(g[j].el);
    var label = g[j].label + (g[j].role === "page" ? "" : g[j].role === "list item" ? ", selected" : " tab");
    setTimeout(function () {
      refresh(false);
      var row = g[j].el.parentElement;
      var idx = indexOfEl(state.items, g[j].el);
      // Land on the first thing that is new on the page; else the first thing after the row of tabs.
      var land = -1;
      for (var n = 0; n < state.items.length; n++) {
        var o = state.items[n];
        if (o.el.parentElement === row || hasCls(o.el, "advanced-toggle")) continue;
        var bi = before.indexOf(o.el);
        if (bi < 0 || beforeText[bi] !== o.label) { land = n; break; }
      }
      if (land < 0) {
        for (var k = idx + 1; k < state.items.length; k++) {
          if (state.items[k].el.parentElement === row) continue;
          if (state.items[k].interactive || isHeading(state.items[k])) { land = k; break; }
        }
      }
      state.index = land >= 0 ? land : (idx >= 0 ? idx : state.index);
      var it = state.items[state.index];
      say(label + ". " + describe(it));
      hover(it);
    }, 180);
  }

  // ------------------------------------------------------------------ typing in text fields

  var typing = null;
  function startTyping(input) {
    if (!input) return;
    try { input.focus(); } catch (e) { }
    typing = input;
    var v = input.value || "";
    say("editing, " + (input.getAttribute("type") === "password" ? (v.length + " characters") : (v || "blank")));
  }
  function stopTyping(silent) {
    if (typing) { try { typing.blur(); } catch (e) { } }
    typing = null;
    if (!silent) sayAfterChange(100, false);
  }
  function typingKey(e) {
    var input = typing;
    var k = e.key;
    if (k === "ArrowUp" || k === "ArrowDown" || k === "Tab") {
      e.preventDefault();
      stopTyping(true);
      if (k === "Tab") move(e.shiftKey ? -1 : 1, true);
      else move(k === "ArrowUp" ? -1 : 1, false);
      return;
    }
    if (k === "Escape") { stopTyping(false); return; }
    if (k === "Enter") { setTimeout(function () { if (typing) stopTyping(false); }, 50); return; }
    var pw = input.getAttribute("type") === "password";
    if (k === "ArrowLeft" || k === "ArrowRight" || k === "Home" || k === "End") {
      setTimeout(function () {
        var p = input.selectionStart, v = input.value || "";
        if (k === "Home" || k === "End") say(pw ? "star" : (v || "blank"));
        else say(p < v.length ? (pw ? "star" : charName(v.charAt(p))) : "end");
      }, 30);
      return;
    }
    // Anything else may change the text: say what was typed or deleted once the field has it.
    var before = input.value || "";
    setTimeout(function () {
      var after = input.value || "";
      if (after === before) return;
      if (after.length > before.length) {
        var added = diffText(before, after);
        say(pw ? "star" : (added.length === 1 ? charName(added) : added));
      } else {
        var removed = diffText(after, before);
        say(pw ? "star" : (removed.length === 1 ? charName(removed) : removed));
      }
    }, 30);
  }
  // The characters that are in longer but not in shorter (one inserted or deleted run).
  function diffText(shorter, longer) {
    var s = 0;
    while (s < shorter.length && shorter.charAt(s) === longer.charAt(s)) s++;
    var e2 = 0;
    while (e2 < shorter.length - s && shorter.charAt(shorter.length - 1 - e2) === longer.charAt(longer.length - 1 - e2)) e2++;
    return longer.substring(s, longer.length - e2);
  }
  function charName(c) {
    if (c === " ") return "space";
    if (c === ".") return "dot";
    if (c === ",") return "comma";
    if (c === "-") return "dash";
    return c;
  }

  // ------------------------------------------------------------------ keys

  function readAll() {
    refresh(true);
    var parts = [];
    if (state.title) parts.push(state.title);
    state.items.forEach(function (it) { parts.push(describe(it)); });
    say(parts.join(". "));
  }
  function readDescription() {
    refresh(true);
    var it = state.items[state.index];
    if (!it) return;
    var d = it.description || "";
    if (!d && it.interactive) d = tooltipOf(it.el);
    if (!d && it.fieldEl) {
      var info = state.layer.querySelector("[class^='info-column_']");
      if (info) d = textOf(info, false);
    }
    say(d || "no description");
  }
  function debugDump() {
    refresh(false);
    log("SCREEN " + state.title + " layer=" + (state.layer && state.layer.className) + " index=" + state.index);
    state.items.forEach(function (it, i) {
      log((i === state.index ? "> " : "  ") + i + " [" + it.kind + "/" + (it.role || "") + (it.wtype ? "/" + it.wtype : "") + "] " + describe(it) + "  <" + it.el.tagName + "." + it.el.className + ">");
    });
    say("written to the log");
  }

  function rebinding() {
    return !!(state.layer && state.layer.querySelector && state.layer.querySelector("[class*='input-rebinding']"));
  }

  // The UI engine does not always fill in e.key, so names come from key codes when it is missing.
  var keyCodes = {
    8: "Backspace", 9: "Tab", 13: "Enter", 27: "Escape", 32: " ", 33: "PageUp", 34: "PageDown",
    35: "End", 36: "Home", 37: "ArrowLeft", 38: "ArrowUp", 39: "ArrowRight", 40: "ArrowDown", 46: "Delete",
    112: "F1", 113: "F2", 114: "F3", 115: "F4", 116: "F5", 117: "F6", 118: "F7", 119: "F8",
    120: "F9", 121: "F10", 122: "F11", 123: "F12"
  };
  // Keys without a character (arrows, Home, F1...) are named by their key code first: the game's UI
  // engine now fills in e.key with the character of the key code ("(" for Down, "&" for Up).
  function keyName(e) {
    var c = e.keyCode || e.which || 0;
    if (keyCodes[c]) return keyCodes[c];
    if (e.key && e.key !== "Unidentified") return e.key === "Spacebar" ? " " : (e.key === "Esc" ? "Escape" : e.key.replace(/^(Up|Down|Left|Right)$/, "Arrow$1"));
    return "";
  }

  function onKeyDown(ev) {
    var e = {
      key: keyName(ev), shiftKey: !!ev.shiftKey, ctrlKey: !!ev.ctrlKey, altKey: !!ev.altKey,
      preventDefault: function () { try { ev.preventDefault(); } catch (x) { } },
      stopPropagation: function () { try { ev.stopPropagation(); } catch (x) { } }
    };
    keyTimes[e.key] = Date.now();
    if (window.__cs2aKeyLog === true) log("KEY " + e.key + (e.shiftKey ? " shift" : "") + (e.ctrlKey ? " ctrl" : "") + (mapFocusSent ? " map" : "") + (typing ? " typing" : "") + " layer=" + (state.layer && String(state.layer.className).split(" ")[0]));
    try {
      if (typing) {
        if (document.activeElement !== typing) typing = null;
        else { typingKey(e); return; }
      }
      var ae = document.activeElement;
      if (ae && (ae.tagName === "INPUT" || ae.tagName === "TEXTAREA")) {
        // The game or a click put the caret in a field: type into it.
        typing = ae;
        typingKey(e);
        return;
      }
      if (rebinding()) return;
      var k = e.key, handled = true;
      // F10 in the city: the map cursor, or the game's buttons around the map (the old way).
      if (k === "F10" && VIEW === "gameui" && cityMain(state.layer)) {
        e.preventDefault();
        interfaceMode = !interfaceMode;
        refresh(false);
        if (interfaceMode) say("Interface. " + describe(state.items[state.index]));
        else if (!mapFocusSent) say("Map, when this panel closes");
        return;
      }
      // The map cursor has these keys; keep the page from acting on them too.
      if (mapFocusSent) {
        if (mapKeys.indexOf(k) >= 0) e.preventDefault();
        return;
      }
      if (e.altKey) return;
      if (k === "ArrowDown") { if (e.ctrlKey) jumpGroup(1); else move(1, false); }
      else if (k === "ArrowUp") { if (e.ctrlKey) jumpGroup(-1); else move(-1, false); }
      else if (k === "Tab") move(e.shiftKey ? -1 : 1, true);
      else if (k === "Home") moveTo(0);
      else if (k === "End") moveTo(state.items.length - 1);
      else if (k === "Enter" || k === " ") activate();
      else if (k === "ArrowLeft") adjust(-1, e.shiftKey);
      else if (k === "ArrowRight") adjust(1, e.shiftKey);
      else if (k === "PageUp") switchTab(-1, e.ctrlKey);
      else if (k === "PageDown") switchTab(1, e.ctrlKey);
      else if (k === "F1") readDescription();
      else if (k === "F2") readAll();
      else if (k === "F3") { refresh(false); say((state.title ? state.title + ". " : "") + describe(state.items[state.index])); }
      else if (k === "F12" && e.ctrlKey) debugDump();
      else handled = false;
      if (handled) { e.preventDefault(); e.stopPropagation(); }
    } catch (err) {
      log("ERROR key " + e.key + ": " + (err && err.stack || err));
    }
  }

  // ------------------------------------------------------------------ the map cursor
  // In the city, with no panel, menu or dialog open, the keys belong to the map cursor in the mod
  // (MapCursor.cs). F10 switches to the buttons around the map and back.
  var interfaceMode = false, mapFocusSent = null;
  var mapKeys = ["Tab", "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", " ", "Enter", "Home", "End", "PageUp", "PageDown", "Backspace", "Delete", "F1", "F2", "F3"];
  function cityMain(layer) { return VIEW === "gameui" && !!layer && hasCls(layer, "game-main-screen"); }
  function computeMapFocus(layer, title) { return cityMain(layer) && !interfaceMode && !typing && (!title || !cityPanelOpen(layer)); }
  // A panel with a title is open in the city. While a tool is on, the game opens the matching info
  // view panel beside it (zone demand, electricity...): that one does not take the keys (F10 reads it).
  function infoviewMenu(layer) {
    return layer.querySelector("[class^='infoview-menu_'] [class^='panel_']");
  }
  function cityPanelOpen(layer) {
    if (infoviewMenu(layer)) return true;
    var toolOn = !!layer.querySelector("[class^='tool-panel_'], [class*=' tool-panel_']");
    var ps = layer.querySelectorAll("[class^='panel_'], [class*=' panel_']");
    for (var i = 0; i < ps.length; i++) {
      var pn = ps[i];
      if (pn.parentElement && pn.parentElement.closest("[class^='panel_']")) continue;
      if (pn.closest("[class^='tool-layout_']")) continue;
      // The info view panel sits right in the info area; a selected building's panel is further in.
      if (toolOn && pn.parentElement && clsStarts(pn.parentElement, "info-layout_")) continue;
      for (var hc = pn.firstElementChild; hc; hc = hc.nextElementSibling) {
        if (!clsStarts(hc, "header_")) continue;
        var tt = hc.querySelector("[class*='title_']");
        if (tt && textOf(tt, true)) return true;
        break;
      }
    }
    return false;
  }
  function setMapFocus(v) {
    v = !!v;
    if (v === mapFocusSent) return;
    mapFocusSent = v;
    try { engine.trigger("cs2access.mapfocus", v); } catch (e) { }
  }

  // ------------------------------------------------------------------ the game's own keyboard navigation
  // The game binds the arrows to its menu navigation ("Move Vertical", "Move Horizontal", and
  // "Credit Speed" in the credits) and Enter to "Primary Action". The mod does those keys itself, so
  // when an action arrives right with one of those key presses, it is dropped here, in the page.
  // The same actions from a controller come without a key press and go through unchanged.
  // Nothing in the game's input system itself is changed.
  var keyTimes = {};
  var actionKeys = {
    "Move Vertical": ["ArrowUp", "ArrowDown"],
    "Move Horizontal": ["ArrowLeft", "ArrowRight"],
    "Credit Speed": ["ArrowUp", "ArrowDown"],
    "Primary Action": ["Enter"]
  };
  function fromOurKey(action) {
    var keys = actionKeys[action];
    if (!keys) return false;
    var now = Date.now();
    for (var i = 0; i < keys.length; i++) if (keyTimes[keys[i]] && now - keyTimes[keys[i]] < 150) return true;
    return false;
  }
  var hookedBindings = [];
  function hookGameActions() {
    var input = window["cs2/input"];
    if (!input) return;
    ["onInputActionPerformed$", "onInputActionReleased$"].forEach(function (name) {
      var b = null;
      try { b = input[name]; } catch (e) { }
      if (!b || typeof b.onUpdate !== "function" || !b.updateTrigger) return;
      if (b.updateConnection && b.updateConnection.__cs2a) return;
      try {
        if (b.updateConnection) b.updateConnection.clear();
        var handler = function (e) {
          var action = e && e.action;
          if (!actionKeys[action]) { b.onUpdate(e); return; }
          // The key press can come just after the action in the same frame; decide a moment later.
          setTimeout(function () { if (!fromOurKey(action)) b.onUpdate(e); }, 0);
        };
        var conn = engine.on(b.updateTrigger, handler);
        if (conn) conn.__cs2a = true;
        b.updateConnection = conn;
        hookedBindings.push([b, handler, conn]);
      } catch (err) { log("ERROR hooking game actions: " + err); }
    });
  }
  function unhookGameActions() {
    hookedBindings.forEach(function (h) {
      var b = h[0];
      try {
        if (b.updateConnection === h[2]) {
          h[2].clear();
          b.updateConnection = engine.on(b.updateTrigger, b.onUpdate);
        }
      } catch (e) { }
    });
    hookedBindings = [];
  }

  // ------------------------------------------------------------------ watching the page

  var pending = null, lastRefresh = 0;
  function onMutate() {
    if (pending) return;
    var wait = Math.max(60, 150 - (Date.now() - lastRefresh));
    pending = setTimeout(function () {
      pending = null;
      lastRefresh = Date.now();
      try { refresh(true); } catch (err) { log("ERROR refresh: " + (err && err.stack || err)); }
    }, wait);
  }

  function start() {
    if (!document.body) { setTimeout(start, 200); return; }
    document.addEventListener("keydown", onKeyDown, true);
    cleanups.push(function () { document.removeEventListener("keydown", onKeyDown, true); });
    var mo = new MutationObserver(onMutate);
    mo.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ["class", "disabled"] });
    cleanups.push(function () { mo.disconnect(); });
    log("started; localization " + (LocContext && renderLocalized ? "found" : "missing"));
    setTimeout(function () { try { refresh(true); } catch (err) { log("ERROR first refresh: " + (err && err.stack || err)); } }, 300);
  }

  A.dispose = function () {
    unhookGameActions();
    cleanups.forEach(function (f) { try { f(); } catch (e) { } });
    cleanups = [];
    if (pending) clearTimeout(pending);
  };
  A.state = state;
  A.refresh = refresh;
  A.collect = collect;
  A.describe = describe;
  A.debugDump = debugDump;
  A.tr = tr;
  A.locCtx = locCtx;
  // For testing from the inspector: A.key("ArrowDown", {shiftKey:true}).
  A.key = function (name, mods) {
    mods = mods || {};
    onKeyDown({ key: name, shiftKey: !!mods.shiftKey, ctrlKey: !!mods.ctrlKey, altKey: false, preventDefault: function () { }, stopPropagation: function () { } });
  };

  start();
})();
