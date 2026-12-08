using System;
using System.Linq;
using Game.Input;

namespace CS2Access
{
    /// <summary>
    /// Writes the game's keyboard and gamepad bindings to the log once.
    /// The mod does not change the game's input system: the arrow keys and Enter, which the game
    /// also uses for its own menu navigation, are sorted out in the menu script (cs2access.js),
    /// which drops the game's navigation actions that come from the same key press it handled.
    /// </summary>
    internal static class InputInfo
    {
        private static bool done;

        public static void Setup()
        {
            if (done) return;
            var im = InputManager.instance;
            if (im == null) return;
            done = true;
            try
            {
                var bindings = im.GetBindings(InputManager.PathType.Effective, InputManager.BindingOptions.None);
                Log.Write("BINDINGS " + bindings.Count);
                foreach (var b in bindings.OrderBy(b => b.mapName).ThenBy(b => b.actionName))
                {
                    if (string.IsNullOrEmpty(b.path)) continue;
                    Log.Write("BIND " + b.mapName + " / " + b.actionName + " [" + b.device + "] " + b.path);
                }
            }
            catch (Exception e)
            {
                Log.Write("ERROR listing bindings: " + e);
            }
        }

        public static void Release()
        {
        }
    }
}
