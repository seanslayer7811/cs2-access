using System;
using System.Collections.Generic;
using System.Globalization;
using Game.SceneFlow;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace CS2Access
{
    /// <summary>
    /// Development only (the game must be started with -uiDeveloperMode): a virtual gamepad inside the
    /// game, driven by text commands from the UI debugger through the "cs2access.devpad" event.
    /// It goes through the same input path as a real controller, so controller behaviour can be
    /// tested without one. Commands (several separated by ';'):
    ///   add | remove
    ///   stick X Y            left stick (-1..1)
    ///   rstick X Y           right stick
    ///   down BUTTON | up BUTTON | press BUTTON   (South, East, West, North, DpadUp, DpadDown,
    ///                        DpadLeft, DpadRight, LeftShoulder, RightShoulder, LeftTrigger,
    ///                        RightTrigger, Start, Select, LeftStick, RightStick)
    ///   wait SECONDS
    ///   campos               log the camera position
    ///   track SECONDS        log the camera position every 0.1 s for that long
    /// </summary>
    internal class DevPad : MonoBehaviour
    {
        public static bool Enabled
        {
            get
            {
                try { return GameManager.instance != null && GameManager.instance.configuration.uiDeveloperMode; }
                catch { return false; }
            }
        }

        private Gamepad pad;
        private GamepadState state;
        private readonly Queue<string> queue = new Queue<string>();
        private readonly List<KeyValuePair<float, string>> releases = new List<KeyValuePair<float, string>>();
        private float waitUntil;
        private float trackUntil, nextTrack;
        private InputSettings.BackgroundBehavior? savedBackground;

        public void Command(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            foreach (var part in text.Split(';'))
            {
                var p = part.Trim();
                if (p.Length > 0) queue.Enqueue(p);
            }
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (watchUntil > 0 && now >= nextWatch)
            {
                nextWatch = now + 0.2f;
                LogPads();
                LogCamera("cam");
                if (now >= watchUntil) watchUntil = 0;
            }
            if (trackUntil > 0 && now >= nextTrack)
            {
                nextTrack = now + 0.1f;
                LogCamera("track");
                if (now >= trackUntil) trackUntil = 0;
            }
            for (int u = keyUps.Count - 1; u >= 0; u--)
            {
                if (now < keyUps[u]) continue;
                if (Keyboard.current != null) InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
                keyUps.RemoveAt(u);
            }
            for (int r = releases.Count - 1; r >= 0; r--)
            {
                if (now < releases[r].Key) continue;
                SetButton(releases[r].Value, false);
                Send();
                Log.Write("DEVPAD released " + releases[r].Value);
                releases.RemoveAt(r);
            }
            while (queue.Count > 0 && now >= waitUntil)
            {
                string cmd = queue.Dequeue();
                try { Run(cmd, now); }
                catch (Exception e) { Log.Write("DEVPAD ERROR " + cmd + ": " + e.Message); }
            }
        }

        private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        private void Run(string cmd, float now)
        {
            var a = cmd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string op = a[0].ToLowerInvariant();
            Log.Write("DEVPAD " + cmd);
            switch (op)
            {
                case "add":
                    if (pad == null)
                    {
                        // The game window is usually not in front while testing; let the pad work anyway.
                        savedBackground = InputSystem.settings.backgroundBehavior;
                        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                        pad = InputSystem.AddDevice<Gamepad>("CS2AccessTestPad");
                        state = new GamepadState();
                    }
                    break;
                case "remove":
                    if (pad != null) InputSystem.RemoveDevice(pad);
                    pad = null;
                    if (savedBackground.HasValue) InputSystem.settings.backgroundBehavior = savedBackground.Value;
                    savedBackground = null;
                    break;
                case "stick":
                    state.leftStick = new Vector2(F(a[1]), F(a[2]));
                    Send();
                    break;
                case "rstick":
                    state.rightStick = new Vector2(F(a[1]), F(a[2]));
                    Send();
                    break;
                case "down":
                    SetButton(a[1], true);
                    Send();
                    break;
                case "up":
                    SetButton(a[1], false);
                    Send();
                    break;
                case "press":
                    SetButton(a[1], true);
                    Send();
                    releases.Add(new KeyValuePair<float, string>(now + 0.1f, a[1]));
                    break;
                case "wait":
                    waitUntil = now + F(a[1]);
                    break;
                case "mute":
                    Speech.Muted = a.Length < 2 || a[1] != "0";
                    break;
                case "key":
                    // A key press on the real keyboard device (development only).
                    // Several keys at once with +: "key LeftCtrl+UpArrow".
                    var kb = Keyboard.current;
                    if (kb != null)
                    {
                        var names = a[1].Split('+');
                        var keys = new Key[names.Length];
                        for (int i = 0; i < names.Length; i++) keys[i] = (Key)Enum.Parse(typeof(Key), names[i], true);
                        InputSystem.QueueStateEvent(kb, new KeyboardState(keys));
                        keyUps.Add(now + 0.1f);
                    }
                    break;
                case "center":
                    MapReader.Instance?.CenterPointer();
                    break;
                case "goto":
                    MapReader.Instance?.GoTo(F(a[1]), F(a[2]), a.Length > 3 ? F(a[3]) : float.NaN);
                    break;
                case "findroads":
                    MapReader.Instance?.FindRoads();
                    break;
                case "here":
                    MapReader.Instance?.DebugHere();
                    break;
                case "texts":
                    // Every localization entry whose id starts with the given text, to the log.
                    var lm = GameManager.instance?.localizationManager;
                    if (lm != null)
                        foreach (var kv in lm.activeDictionary.entries)
                            if (kv.Key.StartsWith(a.Length > 1 ? a[1] : "Notifications.", StringComparison.Ordinal)) Log.Write("TEXT " + kv.Key + " = " + kv.Value);
                    break;
                case "pads":
                    LogPads();
                    break;
                case "watchpads":
                    watchUntil = now + F(a[1]);
                    break;
                case "campos":
                    LogCamera("pos");
                    break;
                case "track":
                    trackUntil = now + F(a[1]);
                    nextTrack = now;
                    break;
                default:
                    Log.Write("DEVPAD unknown command " + op);
                    break;
            }
        }

        private float watchUntil, nextWatch;
        private readonly List<float> keyUps = new List<float>();

        // Every gamepad the game sees, with its left stick before and after the game's processing.
        private static void LogPads()
        {
            foreach (var g in Gamepad.all)
            {
                Vector2 raw = g.leftStick.ReadUnprocessedValue();
                Vector2 val = g.leftStick.ReadValue();
                Log.Write(string.Format(CultureInfo.InvariantCulture, "DEVPAD pad {0} ({1}) raw {2:F3} {3:F3} processed {4:F3} {5:F3} enabled {6}", g.displayName, g.deviceId, raw.x, raw.y, val.x, val.y, g.enabled));
            }
        }

        private void SetButton(string name, bool down)
        {
            var b = (GamepadButton)Enum.Parse(typeof(GamepadButton), name, true);
            if (b == GamepadButton.LeftTrigger) { state.leftTrigger = down ? 1f : 0f; return; }
            if (b == GamepadButton.RightTrigger) { state.rightTrigger = down ? 1f : 0f; return; }
            uint bit = 1u << (int)b;
            if (down) state.buttons |= bit; else state.buttons &= ~bit;
        }

        private void Send()
        {
            if (pad == null) { Log.Write("DEVPAD no pad; send 'add' first"); return; }
            InputSystem.QueueStateEvent(pad, state);
        }

        private static void LogCamera(string what)
        {
            var cam = Camera.main;
            if (cam == null) { Log.Write("DEVPAD " + what + " no camera"); return; }
            var p = cam.transform.position;
            Log.Write(string.Format(CultureInfo.InvariantCulture, "DEVPAD {0} {1:F2} {2:F2} {3:F2}", what, p.x, p.y, p.z));
        }

        private void OnDestroy()
        {
            try
            {
                if (pad != null) InputSystem.RemoveDevice(pad);
                if (savedBackground.HasValue) InputSystem.settings.backgroundBehavior = savedBackground.Value;
            }
            catch { }
        }
    }
}
