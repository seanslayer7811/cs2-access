using System;
using System.Collections.Generic;
using System.IO;
using cohtml.Net;
using Colossal.UI;
using UnityEngine;

namespace CS2Access
{
    /// <summary>
    /// Connects the mod to every Coherent UI view the game has: the game's own UI (gameui) and the
    /// Paradox Mods window (modsui), which is a separate view created when it opens.
    /// For each view it registers the events the menu script calls (speak, log), and runs
    /// cs2access.js inside it. The script is run again when a view reloads its page, and in every
    /// view when the file changes on disk, so it can be edited while the game runs.
    /// </summary>
    internal class ViewBridge : MonoBehaviour
    {
        private class ViewState
        {
            public UIView uiView;
            public View view;
            public readonly List<BoundEventHandle> handles = new List<BoundEventHandle>();
            public bool hooked;
            public string name;
        }

        private string scriptPath;
        private string script;
        private DateTime scriptTime;
        private readonly Dictionary<UIView, ViewState> views = new Dictionary<UIView, ViewState>();
        private float nextScan;
        private float nextFileCheck;

        private DevPad devPad;

        public void Init(string modDir)
        {
            if (DevPad.Enabled)
            {
                devPad = gameObject.AddComponent<DevPad>();
                Log.Write("Development test gamepad available (cs2access.devpad)");
            }
            scriptPath = modDir == null ? null : Path.Combine(modDir, "cs2access.js");
            LoadScript();
        }

        private bool LoadScript()
        {
            if (scriptPath == null || !File.Exists(scriptPath))
            {
                Log.Write("ERROR menu script not found: " + scriptPath);
                return false;
            }
            try
            {
                script = File.ReadAllText(scriptPath);
                scriptTime = File.GetLastWriteTimeUtc(scriptPath);
                Log.Write("Menu script loaded, " + script.Length + " characters");
                return true;
            }
            catch (Exception e)
            {
                Log.Write("ERROR reading menu script: " + e.Message);
                return false;
            }
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (now >= nextScan)
            {
                nextScan = now + 0.5f;
                InputInfo.Setup();
                try { Scan(); }
                catch (Exception e) { Log.Write("ERROR view scan: " + e); }
            }
            if (now >= nextFileCheck && scriptPath != null)
            {
                nextFileCheck = now + 1f;
                try
                {
                    if (File.Exists(scriptPath) && File.GetLastWriteTimeUtc(scriptPath) != scriptTime && LoadScript())
                    {
                        Log.Write("Menu script changed, running it again in every view");
                        foreach (var s in views.Values) Inject(s);
                    }
                }
                catch (Exception e) { Log.Write("ERROR script check: " + e.Message); }
            }
        }

        private void Scan()
        {
            var seen = new HashSet<UIView>();
            var systems = UIManager.UISystems;
            if (systems == null) return;
            foreach (var system in systems)
            {
                if (system?.UIViews == null) continue;
                foreach (var uiView in system.UIViews)
                {
                    if (uiView?.View == null) continue;
                    seen.Add(uiView);
                    if (!views.TryGetValue(uiView, out var state))
                    {
                        state = new ViewState { uiView = uiView, name = NameOf(uiView) };
                        views[uiView] = state;
                        Log.Write("Found view " + state.name + " (" + uiView.url + ")");
                        Hook(state);
                        Register(state);
                        Inject(state);
                    }
                    else if (state.view != uiView.View)
                    {
                        Log.Write("View " + state.name + " has a new native view");
                        Register(state);
                        Inject(state);
                    }
                }
            }
            var gone = new List<UIView>();
            foreach (var key in views.Keys) if (!seen.Contains(key)) gone.Add(key);
            foreach (var key in gone)
            {
                Log.Write("View " + views[key].name + " closed");
                views.Remove(key);
            }
        }

        private static string NameOf(UIView v)
        {
            string url = v.url ?? "";
            if (url.Contains("modsui")) return "modsui";
            if (url.Contains("gameui")) return "gameui";
            return "view" + v.id;
        }

        private void Hook(ViewState s)
        {
            var listener = s.uiView.Listener;
            if (listener == null || s.hooked) return;
            s.hooked = true;
            listener.ReadyForBindings += () =>
            {
                Log.Write("View " + s.name + " ready for bindings");
                Register(s);
            };
            listener.FinishLoad += url =>
            {
                s.name = NameOf(s.uiView);
                Log.Write("View " + s.name + " finished loading " + url);
                Inject(s);
            };
        }

        private void Register(ViewState s)
        {
            var view = s.uiView.View;
            if (view == null) return;
            try
            {
                if (s.view == view)
                    foreach (var h in s.handles) view.UnregisterFromEvent(h);
            }
            catch { }
            s.handles.Clear();
            s.view = view;
            try
            {
                s.handles.Add(view.RegisterForEvent("cs2access.say", new Action<string, bool>(OnSay)));
                s.handles.Add(view.RegisterForEvent("cs2access.log", new Action<string>(OnLog)));
                if (s.name == "gameui") s.handles.Add(view.RegisterForEvent("cs2access.mapfocus", new Action<bool>(OnMapFocus)));
                if (devPad != null) s.handles.Add(view.RegisterForEvent("cs2access.devpad", new Action<string>(devPad.Command)));
            }
            catch (Exception e)
            {
                Log.Write("ERROR registering events in " + s.name + ": " + e.Message);
            }
        }

        private void Inject(ViewState s)
        {
            if (script == null || s.uiView.View == null) return;
            try
            {
                s.uiView.View.ExecuteScript("window.__cs2accessView=" + Quote(s.name) + ";\n" + script);
                Log.Write("Menu script run in " + s.name);
            }
            catch (Exception e)
            {
                Log.Write("ERROR running menu script in " + s.name + ": " + e.Message);
            }
        }

        private static string Quote(string s)
        {
            return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static void OnSay(string text, bool interrupt)
        {
            Speech.Say(text, interrupt);
        }

        private static void OnLog(string text)
        {
            Log.Write("UI " + text);
        }

        // The menu script says whether the city map is in front (no panel, menu or dialog open).
        private static void OnMapFocus(bool onMap)
        {
            Log.Write("MAPFOCUS " + onMap);
            if (MapCursor.Instance != null) MapCursor.Instance.JsMapFocus = onMap;
        }
    }
}


