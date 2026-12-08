using System;
using System.IO;
using Game;
using Game.Modding;
using Game.SceneFlow;
using UnityEngine;

namespace CS2Access
{
    /// <summary>
    /// Entry point. The game creates this without running constructors or field initializers,
    /// so everything is set up in OnLoad.
    /// </summary>
    public class Mod : IMod
    {
        public const string Version = "0.2";
        private GameObject host;

        public void OnLoad(UpdateSystem updateSystem)
        {
            Log.Init();
            Log.Write("CS2 Access " + Version + " loading");
            string dir = null;
            try
            {
                if (GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset))
                    dir = Path.GetDirectoryName(asset.path);
            }
            catch (Exception e)
            {
                Log.Write("ERROR finding mod folder: " + e);
            }
            Log.Write("Mod folder: " + (dir ?? "(unknown)"));
            Speech.Init(dir);
            try
            {
                host = new GameObject("CS2Access");
                UnityEngine.Object.DontDestroyOnLoad(host);
                var bridge = host.AddComponent<ViewBridge>();
                bridge.Init(dir);
                host.AddComponent<MapReader>();
                host.AddComponent<MapCursor>();
            }
            catch (Exception e)
            {
                Log.Write("ERROR starting view bridge: " + e);
            }
            Speech.Say("CS2 Access loaded");
        }

        public void OnDispose()
        {
            Log.Write("CS2 Access unloading");
            InputInfo.Release();
            if (host != null) UnityEngine.Object.Destroy(host);
        }
    }
}

