using System;
using System.Collections.Generic;
using System.Globalization;
using Game;
using Game.Input;
using Game.Prefabs;
using Game.Rendering;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace CS2Access
{
    /// <summary>
    /// Keyboard play on the map, in the manner of RimWorld Access: a cursor that moves cell by cell
    /// (8 meters, one zoning cell) with the arrow keys and says what is there. The camera follows it,
    /// north stays up. The game's own tools (roads, zones, buildings, the bulldozer) work at the cursor:
    /// the mod keeps the game's mouse pointer on it and clicks there for you.
    ///
    /// The cursor has the keys only while the map itself is in front: not while a panel, menu or
    /// dialog is open (the menu script tells it, see cs2access.js), not with a controller.
    /// </summary>
    internal partial class MapCursor : MonoBehaviour
    {
        public static MapCursor Instance;
        public const float Cell = 8f;

        /// <summary>The page says the city map is in front (no panel, menu or dialog open).</summary>
        public bool JsMapFocus;
        public bool Active { get; private set; }
        public bool ToolActive { get; private set; }
        public Vector2 Position => new Vector2(x, z);
        public bool MenuOpen => menu != null && menu.IsOpen || fix != null && fix.IsOpen || helper != null && helper.IsOpen || JobRunning;

        private float x, z;
        private bool placed;
        private bool wasActive;

        private World world;
        private EntityManager em;
        private ToolSystem toolSystem;
        private DefaultToolSystem defaultTool;
        private CameraUpdateSystem cameras;
        private TerrainSystem terrain;
        private SimulationSystem sim;
        private TimeSystem timeSystem;
        private PrefabSystem prefabs;
        private BuildMenu menu;
        private EntityQuery iconQuery, tempErrorQuery, tempWarningQuery, tempObjectQuery;

        private InputBarrier cameraBarrier, pauseBarrier, menuBarrier, rotateBarrier;
        private bool barriersMade;
        private int menuReleaseFrame = -1;

        private enum JumpMode { Distance, Change }
        private JumpMode jumpMode = JumpMode.Distance;
        private int jumpCells = 10;

        // The mouse the game's tools follow.
        private Vector2 mousePos;
        private bool buttonDown;
        private bool held;            // a drag in progress (zoning a rectangle, painting)
        private int releaseFrame = -1;

        // What was said, to say changes.
        private ToolBaseSystem lastTool;
        private PrefabBase lastPrefab;
        private float lastSpeed = -1f;
        private Vector2? netStart;
        private Vector2? dragStart;
        private Vector2 builtEnd, builtStart;

        // The street the new piece belongs to: the road at its middle.
        private string NewStreetName(Vector2 a, Vector2 b)
        {
            try
            {
                var mid = (a + b) / 2f;
                var q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Net.Edge>(), ComponentType.ReadOnly<Game.Net.Road>(), ComponentType.ReadOnly<Game.Net.Curve>());
                Entity best = Entity.Null; float bestD = 12f;
                using (var edges = q.ToEntityArray(Allocator.Temp))
                    foreach (var e in edges)
                    {
                        if (em.HasComponent<Temp>(e)) continue;
                        var bz = em.GetComponentData<Game.Net.Curve>(e).m_Bezier;
                        var m = 0.125f * (bz.a + 3f * bz.b + 3f * bz.c + bz.d);
                        float d = Vector2.Distance(mid, new Vector2(m.x, m.z));
                        if (d < bestD) { bestD = d; best = e; }
                    }
                return best != Entity.Null ? MapReader.Instance?.StreetOf(best) : null;
            }
            catch { return null; }
        }

        // What a road end at this spot is joined to: the road junction nearest it, and the streets that
        // meet there. "joined to Valley Street", "open, not joined to another road".
        private string EndReport(Vector2 at, string own = null)
        {
            try
            {
                var q = em.CreateEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Game.Net.Node>(), ComponentType.ReadOnly<Game.Net.ConnectedEdge>() },
                    None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Game.Common.Deleted>() },
                });
                Entity best = Entity.Null; float bestD = 12f;
                using (var nodes = q.ToEntityArray(Allocator.Temp))
                    foreach (var n in nodes)
                    {
                        var p = em.GetComponentData<Game.Net.Node>(n).m_Position;
                        float d = Vector2.Distance(at, new Vector2(p.x, p.z));
                        if (d < bestD) { bestD = d; best = n; }
                    }
                if (best == Entity.Null) return null;
                var streets = new List<string>();
                int pieces = 0;
                var edges = em.GetBuffer<Game.Net.ConnectedEdge>(best, true);
                for (int i = 0; i < edges.Length; i++)
                {
                    var e = edges[i].m_Edge;
                    if (!em.HasComponent<Game.Net.Road>(e)) continue;
                    pieces++;
                    string s = MapReader.Instance?.StreetOf(e);
                    if (s != null && s != own && !streets.Contains(s)) streets.Add(s);
                }
                if (pieces <= 1) return "open, not joined to another road";
                if (streets.Count == 0) return "joined, carrying on " + (own ?? "the street");
                return "joined to " + string.Join(" and ", streets);
            }
            catch (Exception e) { Log.Write("ERROR end report: " + e.Message); return null; }
        }
        private int builtEndFrame = -1;
        private int bulldozeCheckFrame = -1;
        private int moneyBefore = -1, moneyCheckFrame = -1;
        private int tileCheckFrame = -1;

        // The city's money, or -1 when it is unlimited or not known.
        private int Money()
        {
            try
            {
                var city = world.GetExistingSystemManaged<CitySystem>()?.City ?? Entity.Null;
                if (city == Entity.Null || !em.HasComponent<Game.City.PlayerMoney>(city)) return -1;
                var m = em.GetComponentData<Game.City.PlayerMoney>(city);
                return m.m_Unlimited ? -1 : m.money;
            }
            catch { return -1; }
        }
        private int errorCheckFrame = -1;
        private string lastError;
        private int rotationCheckFrame = -1;
        private int escapeCheckFrame = -1;
        private bool escapeHadStart;
        private int inspectCheckFrame = -1;
        private readonly HashSet<string> hinted = new HashSet<string>();

        private void Awake()
        {
            Instance = this;
            menu = new BuildMenu(this);
            scanner = new Scanner();
            fix = new FixMenu(this);
            helper = new HelperMenu(this);
        }
        private FixMenu fix;
        private HelperMenu helper;
        private Scanner scanner;

        private bool Ready()
        {
            if (GameManager.instance == null || GameManager.instance.gameMode != GameMode.Game) return false;
            if (world == null || !world.IsCreated)
            {
                world = World.DefaultGameObjectInjectionWorld;
                if (world == null) return false;
                em = world.EntityManager;
                toolSystem = world.GetExistingSystemManaged<ToolSystem>();
                defaultTool = world.GetExistingSystemManaged<DefaultToolSystem>();
                cameras = world.GetExistingSystemManaged<CameraUpdateSystem>();
                terrain = world.GetExistingSystemManaged<TerrainSystem>();
                sim = world.GetExistingSystemManaged<SimulationSystem>();
                timeSystem = world.GetExistingSystemManaged<TimeSystem>();
                prefabs = world.GetExistingSystemManaged<PrefabSystem>();
                toolRaycast = world.GetExistingSystemManaged<ToolRaycastSystem>();
                iconQuery = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Notifications.Icon>(), ComponentType.ReadOnly<PrefabRef>());
                tempErrorQuery = em.CreateEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Game.Tools.Error>());
                tempWarningQuery = em.CreateEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Game.Tools.Warning>());
                tempObjectQuery = em.CreateEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.ReadOnly<PrefabRef>());
                menu.Bind(world);
                scanner.Bind(world);
            }
            return toolSystem != null && cameras != null && terrain != null;
        }

        private void Update()
        {
            try { Tick(); }
            catch (Exception e)
            {
                Log.Write("ERROR cursor: " + e);
                SetBarriers(false, false, false);
            }
        }

        private void Tick()
        {
            if (!Ready())
            {
                Active = false;
                placed = false;
                wasActive = false;
                tipped = false;
                if (menu.IsOpen) menu.Close(true);
                SetBarriers(false, false, false);
                return;
            }
            var im = InputManager.instance;
            var kb = Keyboard.current;
            if (im == null || kb == null) return;
            MakeBarriers(im);

            bool toolActive = toolSystem.activeTool != null && toolSystem.activeTool != defaultTool;
            ToolActive = toolActive;
            bool active = JsMapFocus && CityCamera() != null && !im.isGamepadControlSchemeActive && !im.hasInputFieldFocus;
            if (active != Active) Log.Write("CURSOR active " + active);
            if (menu.IsOpen && !active) menu.Close(true);
            if (fix.IsOpen && !active) fix.Close(true);
            if (helper.IsOpen && !active) helper.Close(true);
            Active = active;

            if (active && !placed) PlaceAtCamera();
            if (active && !wasActive) MapReader.Instance?.SpeakCursor("Map. ", Position);
            // After "Map. ..." has been said, so that does not cut the tip off.
            if (active && !tipped) { tipped = true; tipAt = Time.realtimeSinceStartup + 2f; }
            if (tipAt > 0f && active && Time.realtimeSinceStartup >= tipAt) { tipAt = -1f; NewCityTip(); }
            wasActive = active;

            // (Not while building for the helper: the barrier would stop the game taking the click.)
            SetBarriers(active, active && toolActive, menu.IsOpen || fix.IsOpen || helper.IsOpen || Time.frameCount <= menuReleaseFrame);
            try { NoteCity(); } catch { }
            WatchTool(active);
            WatchSpeed(active);
            WatchAlerts(active);
            WatchProblems(active);
            WatchNews(active);
            if (releaseFrame >= 0 && Time.frameCount >= releaseFrame) { releaseFrame = -1; QueueMouse(false); }

            if (!active)
            {
                if (held) { held = false; QueueMouse(false); }
                return;
            }
            AutoTick(kb);
            if (JobRunning || keyUsedFrame == Time.frameCount) { }
            else if (seeking) SeekStep(kb, toolActive);
            else if (helper.IsOpen) helper.Update(kb);
            else if (fix.IsOpen) fix.Update(kb);
            else if (menu.IsOpen) menu.Update(kb);
            else HandleKeys(kb, toolActive);
            FollowCamera();
            SyncMouse();
            PendingApply();
            DeferredChecks(toolActive);
        }

        // ------------------------------------------------------------------ input barriers

        private void MakeBarriers(InputManager im)
        {
            if (barriersMade) return;
            barriersMade = true;
            try
            {
                // The camera keys (W A S D, Q E, T G) would move the view away from the cursor.
                var acts = new List<ProxyAction>();
                foreach (var n in new[] { "Move", "Move Fast", "Rotate" })
                {
                    var a = im.FindAction("Camera", n);
                    if (a != null) acts.Add(a);
                }
                // Page Up / Page Down are the scanner; road height is Shift+Page Up / Page Down.
                var elev = im.FindAction("Shortcuts", "Change Elevation");
                if (elev != null) acts.Add(elev);
                // 1 to 5 tell about the cell; the speeds are Shift+1 to 3 (SetSpeed).
                foreach (var n in new[] { "Speed 1", "Speed 2", "Speed 3" })
                {
                    var a = im.FindAction("Shortcuts", n);
                    if (a != null) acts.Add(a);
                }
                cameraBarrier = new InputBarrier("CS2Access cursor", acts);
                // Space places things while a tool is on, so it must not also pause the game.
                var pause = im.FindAction("Shortcuts", "Pause Simulation");
                if (pause != null) pauseBarrier = new InputBarrier("CS2Access placing", pause);
                // Q and E turn buildings in steps (RotateObject); the game's smooth turn would add to it.
                var precise = im.FindAction("Tool", "Precise Rotation");
                if (precise != null) rotateBarrier = new InputBarrier("CS2Access rotate", precise);
                // While the build menu is open, letters search it and are not the game's shortcuts.
                menuBarrier = im.CreateGlobalBarrier("CS2Access menu");
                Log.Write("Cursor input barriers ready (" + acts.Count + " camera actions)");
            }
            catch (Exception e) { Log.Write("ERROR barriers: " + e); }
        }

        private void SetBarriers(bool camera, bool pause, bool all)
        {
            if (rotateBarrier != null) rotateBarrier.blocked = camera;
            if (cameraBarrier != null) cameraBarrier.blocked = camera;
            if (pauseBarrier != null) pauseBarrier.blocked = pause;
            if (menuBarrier != null) menuBarrier.blocked = all;
        }

        private void OnDestroy()
        {
            try
            {
                cameraBarrier?.Dispose();
                rotateBarrier?.Dispose();
                pauseBarrier?.Dispose();
                menuBarrier?.Dispose();
            }
            catch { }
        }

        // ------------------------------------------------------------------ keys

        private void HandleKeys(Keyboard kb, bool toolActive)
        {
            bool ctrl = kb.ctrlKey.isPressed, shift = kb.shiftKey.isPressed, alt = kb.altKey.isPressed;
            if (alt)
            {
                if (kb.cKey.wasPressedThisFrame) SayCoordinates();
                else if (kb.aKey.wasPressedThisFrame) SayAlerts(true);
                else if (kb.nKey.wasPressedThisFrame) SayNews();
                return;
            }
            // The number row, as in RimWorld Access: 1 to 5 tell about the cell; with Shift, 1 to 3 set
            // the game speed (the game's own 1 2 3 are kept off while the cursor has the keys).
            for (int d = 0; d < 5; d++)
            {
                if (!kb[Key.Digit1 + d].wasPressedThisFrame || ctrl) continue;
                if (shift) { if (d < 3) SetSpeed(d); }
                else Speech.Say(MapReader.Instance?.Info(d + 1) ?? "Nothing here");
                return;
            }
            int dx = 0, dz = 0;
            if (KeyRepeat.Pressed(kb.upArrowKey)) dz = 1;
            else if (KeyRepeat.Pressed(kb.downArrowKey)) dz = -1;
            else if (KeyRepeat.Pressed(kb.rightArrowKey)) dx = 1;
            else if (KeyRepeat.Pressed(kb.leftArrowKey)) dx = -1;
            if (dx != 0 || dz != 0)
            {
                if (shift && !ctrl && dz != 0) CycleJumpMode();
                else if (shift && dx != 0) ChangeJumpDistance(dx * (ctrl ? 10 : 1));
                else if (ctrl) Jump(dx, dz);
                else Step(dx, dz, 1, null);
                return;
            }
            if (kb.tabKey.wasPressedThisFrame)
            {
                if (shift) CycleToolMode();
                else menu.Open();
            }
            else if (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
            {
                if (toolActive && shift && kb.spaceKey.wasPressedThisFrame && toolSystem.activeTool is ObjectToolSystem) StartSeek();
                else if (toolActive) Apply();
                else if (!kb.spaceKey.wasPressedThisFrame)
                {
                    // Enter on a building with a problem: what is wrong and what can be done.
                    var reader = MapReader.Instance;
                    var b = reader != null ? reader.CursorBuilding() : Entity.Null;
                    var problems = b != Entity.Null ? reader.BuildingProblems(b) : null;
                    string road = b == Entity.Null && reader != null ? reader.CursorRoad() : null;
                    if (problems != null && problems.Count > 0) fix.Open(b, reader.BuildingName(b), problems);
                    else if (road != null) helper.OpenForRoad(road);
                    else Inspect();
                }
                // Space without a tool is the game's pause; WatchSpeed says it.
            }
            else if (kb.deleteKey.wasPressedThisFrame) ToggleBulldozer();
            else if (kb.escapeKey.wasPressedThisFrame)
            {
                if (held) { held = false; QueueMouse(false); }
                if (toolActive) { escapeCheckFrame = Time.frameCount + 3; escapeHadStart = netStart != null; }
                netStart = null;
            }
            else if ((kb.qKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame) && toolSystem.activeTool is ObjectToolSystem ot)
                RotateObject(ot, kb.eKey.wasPressedThisFrame ? 1 : -1);
            else if (kb.pageDownKey.wasPressedThisFrame || kb.pageUpKey.wasPressedThisFrame)
            {
                int dir = kb.pageDownKey.wasPressedThisFrame ? 1 : -1;
                if (shift) ChangeElevation(dir < 0);
                else if (ctrl) scanner.ChangeCategory(this, dir);
                else scanner.Next(this, dir);
            }
            else if (kb.tKey.wasPressedThisFrame && !ctrl) SayTime();
            else if (kb.oKey.wasPressedThisFrame && !ctrl) SayOverview();
            else if (kb.hKey.wasPressedThisFrame && !ctrl && !toolActive) helper.Open();
            else if (kb.f1Key.wasPressedThisFrame) SayHelp();
        }

        // F1: the keys for what you are doing now.
        private void SayHelp()
        {
            var tool = toolSystem.activeTool;
            string name = menu.TitleOfPrefab(toolSystem.activePrefab);
            string other = " Tab picks something else, Escape stops.";
            if (tool is NetToolSystem)
                Speech.Say(name + ". Space sets the start, move with the arrows, Space again builds to the cursor, and the next piece starts there. Moving says the length. Shift Tab changes the shape: straight, curves, grid. Shift Page Up and Page Down raise or lower it, for bridges. Escape clears the start." + other);
            else if (tool is ZoneToolSystem)
                Speech.Say(name + ". Zones go on the cells along roads. In Fill, Space zones every connected cell like the one at the cursor, up to the roads around it, which can be several streets' worth. Shift Tab for Marquee, for an exact rectangle: Space at one corner, move, Space at the other corner. Paint: Space starts and stops painting as you move. Each time you hear how many cells changed." + other);
            else if (tool is ObjectToolSystem)
                Speech.Say(name + ". Space places it at the cursor. Shift Space finds the nearest spot where it fits and moves there. Q and E turn it 45 degrees; next to a road it lines up with the road by itself. Buildings need a road beside them." + other);
            else if (tool is BulldozeToolSystem)
                Speech.Say("Bulldozer. Space removes the road or building at the cursor. Delete or Escape stops.");
            else if (tool != null && tool != defaultTool)
                Speech.Say((name ?? "Tool") + ". Space uses it at the cursor. Shift Tab changes its mode." + other);
            else
                Speech.Say("Map. Arrows move one cell, 8 meters. Control arrows jump; Shift up and down change how. Tab opens the build menu. Page Down and Page Up go to the nearest roads, zones, buildings or problems; Control Page Down changes which. Enter opens what is at the cursor; on a building with a problem it says what is wrong and offers fixes. H opens the City helper; its first entry lets you type what you want built, like: a small grid of streets with 3 blocks of homes near the water. The helper also does what the city needs for you: builds power, water, sewage and services in good places, zones what the city asks for, joins cut-off roads with power lines and pipes, builds new streets, clears ruins, sets taxes, loans and policies and buys land; Enter on a road opens it too. Alt N says the latest notification, again for older ones. Number keys tell about the cursor's cell: 1 what is here, 2 power, 3 water and sewage, 4 land and zone, 5 nearest services. K everything, O city overview, N city power and water, Alt A alerts, T time, Alt C position. Space pauses, Shift 1 2 3 set the speed. Delete bulldozer. F10 the game's buttons. Escape the pause menu.");
        }

        // O: population, money and what the city needs more of.
        private void SayOverview()
        {
            var parts = new List<string>();
            try
            {
                var city = world.GetExistingSystemManaged<CitySystem>()?.City ?? Entity.Null;
                if (city != Entity.Null && em.HasComponent<Game.City.Population>(city))
                {
                    var pop = em.GetComponentData<Game.City.Population>(city);
                    parts.Add("Population " + pop.m_Population.ToString("N0", CultureInfo.InvariantCulture) + (pop.m_Population > 0 ? ", happiness " + pop.m_AverageHappiness + " percent" : ""));
                }
                if (city != Entity.Null && em.HasComponent<Game.City.PlayerMoney>(city))
                {
                    var m = em.GetComponentData<Game.City.PlayerMoney>(city);
                    parts.Add(m.m_Unlimited ? "Unlimited money" : "Money " + m.money.ToString("N0", CultureInfo.InvariantCulture));
                }
                // Milestones: what is reached and how much XP the next one needs.
                var citySys = world.GetExistingSystemManaged<CitySystem>();
                if (citySys != null)
                {
                    int xp = citySys.XP, reached = 0, nextXp = -1, nextIndex = -1;
                    var mq = em.CreateEntityQuery(ComponentType.ReadOnly<MilestoneData>());
                    using (var ms = mq.ToComponentDataArray<MilestoneData>(Allocator.Temp))
                        foreach (var m in ms)
                        {
                            if (m.m_XpRequried <= xp) reached = Math.Max(reached, m.m_Index);
                            else if (nextXp < 0 || m.m_XpRequried < nextXp) { nextXp = m.m_XpRequried; nextIndex = m.m_Index; }
                        }
                    parts.Add("Milestone " + reached + (nextXp > 0 ? ", next is milestone " + nextIndex + " at " + nextXp.ToString("N0", CultureInfo.InvariantCulture) + " XP, you have " + xp.ToString("N0", CultureInfo.InvariantCulture) : ", all reached"));
                }
                // Traffic: the average flow over the city's roads, as the traffic view shows it.
                var rq = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Net.Road>(), ComponentType.ReadOnly<Game.Net.Edge>());
                using (var roads = rq.ToComponentDataArray<Game.Net.Road>(Allocator.Temp))
                    if (roads.Length > 0)
                    {
                        long sum = 0;
                        foreach (var r in roads) sum += MapReader.TrafficFlow(r);
                        int avg = (int)(sum / roads.Length);
                        parts.Add("Traffic " + MapReader.FlowWords(avg) + ", " + avg + " percent");
                    }
                var res = world.GetExistingSystemManaged<ResidentialDemandSystem>();
                var com = world.GetExistingSystemManaged<CommercialDemandSystem>();
                var ind = world.GetExistingSystemManaged<IndustrialDemandSystem>();
                if (res != null && com != null && ind != null)
                {
                    var r = res.buildingDemand;
                    parts.Add("Demand: low density homes " + Demand(r.x) + ", medium density homes " + Demand(r.y) + ", high density homes " + Demand(r.z)
                        + ", shops " + Demand(com.buildingDemand)
                        + ", industry " + Demand(Math.Max(ind.industrialBuildingDemand, ind.storageBuildingDemand))
                        + ", offices " + Demand(ind.officeBuildingDemand));
                }
            }
            catch (Exception e) { Log.Write("ERROR overview: " + e); }
            Speech.Say(parts.Count > 0 ? string.Join(". ", parts) : "No city data yet");
        }

        public static string Demand(int v)
        {
            if (v <= 0) return "none";
            if (v < 34) return "low";
            if (v < 67) return "medium";
            return "high";
        }

        // ------------------------------------------------------------------ moving

        // The camera the city is seen through: the normal one, or the one following a citizen.
        // Not photo mode or the cinematic camera.
        private IGameCameraController CityCamera()
        {
            var active = cameras.activeCameraController;
            if (active == null) return null;
            if (ReferenceEquals(active, cameras.gamePlayController)) return active;
            var orbit = cameras.orbitCameraController;
            if (ReferenceEquals(active, orbit) && orbit.mode == OrbitCameraController.Mode.Follow) return active;
            return null;
        }

        private void PlaceAtCamera()
        {
            var cam = CityCamera();
            if (cam == null) return;
            var p = cam.pivot;
            x = Mathf.Round(p.x / Cell) * Cell;
            z = Mathf.Round(p.z / Cell) * Cell;
            placed = true;
            KeepTopDown(cam);
            if (cam.zoom > 2000f) cam.zoom = 800f;
            Log.Write("CURSOR placed at " + x + " " + z + " camera " + cam.GetType().Name + " rotation " + cam.rotation + " zoom " + cam.zoom);
        }

        private void GetBounds(out Vector2 min, out Vector2 max)
        {
            float2 area = terrain.playableArea, off = terrain.playableOffset;
            if (area.x <= 0 || area.y <= 0) { area = new float2(14336f, 14336f); off = new float2(-7168f, -7168f); }
            min = new Vector2(off.x, off.y);
            max = new Vector2(off.x + area.x, off.y + area.y);
        }

        private void Step(int dx, int dz, int cells, string prefix)
        {
            GetBounds(out var min, out var max);
            float nx = Mathf.Clamp(x + dx * Cell * cells, min.x, max.x);
            float nz = Mathf.Clamp(z + dz * Cell * cells, min.y, max.y);
            bool edge = Mathf.Abs(nx - (x + dx * Cell * cells)) > 0.01f || Mathf.Abs(nz - (z + dz * Cell * cells)) > 0.01f;
            if (edge && Mathf.Approximately(nx, x) && Mathf.Approximately(nz, z)) { Speech.Say("Map edge"); return; }
            x = nx;
            z = nz;
            if (edge) prefix = "Map edge. " + (prefix ?? "");
            LeaveFollow();
            pendingApplyUntil = -1f;    // a Space still waiting was for the cell just left
            // Drawing a road or zoning a rectangle: how long or how big it is so far.
            string suffix = null;
            if (netStart != null && toolSystem.activeTool is NetToolSystem)
                suffix = Mathf.RoundToInt(Vector2.Distance(netStart.Value, Position)) + " meters from the start";
            else if (held && dragStart != null)
            {
                int w = Mathf.RoundToInt(Mathf.Abs(Position.x - dragStart.Value.x) / Cell) + 1;
                int h = Mathf.RoundToInt(Mathf.Abs(Position.y - dragStart.Value.y) / Cell) + 1;
                suffix = w + " by " + h + " cells";
            }
            MapReader.Instance?.SpeakCursor(prefix, Position, suffix);
            if (ToolActive) errorCheckFrame = Time.frameCount + 6;
        }

        // Following a citizen: stop, and go back to the normal camera, which follows the cursor.
        private void LeaveFollow()
        {
            var orbit = cameras.orbitCameraController;
            if (orbit != null && ReferenceEquals(cameras.activeCameraController, orbit) && orbit.followedEntity != Entity.Null)
            {
                orbit.followedEntity = Entity.Null;
                if (cameras.gamePlayController != null)
                {
                    cameras.gamePlayController.TryMatchPosition(orbit);
                    cameras.activeCameraController = cameras.gamePlayController;
                }
            }
        }

        /// <summary>Puts the cursor on a map position (the scanner); says nothing.</summary>
        public void JumpTo(Vector2 p)
        {
            GetBounds(out var min, out var max);
            x = Mathf.Clamp(p.x, min.x, max.x);
            z = Mathf.Clamp(p.y, min.y, max.y);
            LeaveFollow();
            pendingApplyUntil = -1f;
            if (ToolActive) errorCheckFrame = Time.frameCount + 6;
        }

        // Shift+Page Up / Page Down: a road higher or lower (bridges, tunnels), the game's own steps.
        private void ChangeElevation(bool up)
        {
            var tool = toolSystem.activeTool;
            if (!(tool is NetToolSystem net)) { Speech.Say("Height changes only for roads, pipes and lines"); return; }
            if (up) net.ElevationUp(); else net.ElevationDown();
            float h = net.elevation;
            Speech.Say(Mathf.Abs(h) < 0.5f ? "On the ground" : h > 0 ? "Raised " + Mathf.RoundToInt(h) + " meters" : "Underground " + Mathf.RoundToInt(-h) + " meters");
        }

        private void Jump(int dx, int dz)
        {
            if (jumpMode == JumpMode.Distance) { Step(dx, dz, jumpCells, jumpCells + " cells. "); return; }
            // To the next change: look at the next 120 cells at once, stop on the first that differs.
            GetBounds(out var min, out var max);
            var pts = new List<Vector2> { Position };
            for (int i = 1; i <= 120; i++)
            {
                var p = new Vector2(x + dx * Cell * i, z + dz * Cell * i);
                if (p.x < min.x || p.x > max.x || p.y < min.y || p.y > max.y) break;
                pts.Add(p);
            }
            if (pts.Count < 2) { Speech.Say("Map edge"); return; }
            var reader = MapReader.Instance;
            if (reader == null) return;
            reader.Probe(pts, texts =>
            {
                for (int i = 1; i < texts.Count; i++)
                {
                    if (texts[i] != texts[0]) { Step(dx, dz, i, i + (i == 1 ? " cell. " : " cells. ")); return; }
                }
                // Nothing different that far: go there anyway, so a long empty stretch can be crossed.
                int n = texts.Count - 1;
                Step(dx, dz, n, n >= 120 ? n + " cells, no change. " : n + " cells to the map edge, no change. ");
            });
        }

        private void CycleJumpMode()
        {
            jumpMode = jumpMode == JumpMode.Distance ? JumpMode.Change : JumpMode.Distance;
            Speech.Say(jumpMode == JumpMode.Distance ? "Control arrows jump " + jumpCells + " cells" : "Control arrows jump to the next change");
        }

        private void ChangeJumpDistance(int d)
        {
            jumpCells = Mathf.Clamp(jumpCells + d, 1, 500);
            jumpMode = JumpMode.Distance;
            Speech.Say("Jump " + jumpCells + (jumpCells == 1 ? " cell" : " cells"));
        }

        private void FollowCamera()
        {
            var cam = CityCamera();
            if (cam == null) return;
            if (cam is OrbitCameraController o && o.followedEntity != Entity.Null) return;
            // The middle of the screen should meet the ground exactly at the cursor: see where it does,
            // and move the camera by the difference (the camera looks at a point a little above the
            // ground, so its pivot alone is not quite the middle of the screen).
            if (Time.frameCount >= nextCamFix && cameras.TryGetViewer(out var viewer) && viewer.camera != null)
            {
                nextCamFix = Time.frameCount + 2;
                var ray = viewer.camera.ScreenPointToRay(new Vector3(Screen.width / 2f, Screen.height / 2f, 0f));
                if (ray.direction.y < -0.05f)
                {
                    float h = GroundHeight();
                    var hit = ray.origin + ray.direction * ((h - ray.origin.y) / ray.direction.y);
                    var err = new Vector2(x - hit.x, z - hit.z);
                    centered = err.sqrMagnitude < 1.5f * 1.5f;
                    if (err.sqrMagnitude > 0.09f && err.sqrMagnitude < 2000f * 2000f) camFix = Vector2.ClampMagnitude(camFix + err * 0.8f, 600f);
                }
            }
            KeepTopDown(cam);
            var p = cam.pivot;
            float tx = x + camFix.x, tz = z + camFix.y;
            if (Mathf.Abs(p.x - tx) > 0.05f || Mathf.Abs(p.z - tz) > 0.05f) cam.pivot = new Vector3(tx, p.y, tz);
        }
        // North up and looking almost straight down: arrows match the screen, and no hill or tall
        // building between the camera and the cursor can catch the game's aim (at the game's usual
        // 45 degrees a rise south of the cursor did, 40 to 80 meters short).
        private const float TopDownPitch = 80f;
        private void KeepTopDown(IGameCameraController cam)
        {
            var r = cam.rotation;
            float pitch = r.x > 180f ? r.x - 360f : r.x;
            float yaw = r.y > 180f ? r.y - 360f : r.y;
            if (Mathf.Abs(pitch - TopDownPitch) > 1f || Mathf.Abs(yaw) > 0.5f)
            {
                if (!loggedTilt) { loggedTilt = true; Log.Write("CURSOR camera rotation was " + r + ", setting pitch " + TopDownPitch); }
                cam.rotation = new Vector3(TopDownPitch, 0f, 0f);
            }
        }
        private bool loggedTilt;

        private Vector2 camFix;
        private int nextCamFix;
        private bool centered;   // the middle of the screen is on the cursor's cell
        private float lastGround = float.NaN;

        private float GroundHeight()
        {
            // The ray straight down at the cursor is right; the terrain data below can be off by tens
            // of meters, which put the middle of the screen (and the tools' aim) beside the cursor.
            if (MapReader.Instance != null && MapReader.Instance.TryCursorGround(Position, out var gy)) { lastGround = gy; return gy; }
            if (!float.IsNaN(lastGround)) return lastGround;
            try
            {
                var data = terrain.GetHeightData();
                return TerrainUtils.SampleHeight(ref data, new float3(x, 0f, z));
            }
            catch { var c = CityCamera(); return c != null ? c.pivot.y : 0f; }
        }

        // ------------------------------------------------------------------ the game's mouse

        // The mouse stays in the middle of the screen, where the camera has put the cursor's cell
        // (FollowCamera), so the game's tools aim at the cursor and the pointer you'd see is there too.
        // The real Windows pointer is moved only while the game window is in front, so the mouse is
        // left alone in other programs; otherwise only the game's own idea of the mouse is set.
        private void SyncMouse()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            var center = new Vector2(Mathf.Round(Screen.width / 2f), Mathf.Round(Screen.height / 2f));
            mousePos = center;
            if ((center - mouse.position.ReadValue()).sqrMagnitude < 1f) return;
            if (Application.isFocused) mouse.WarpCursorPosition(center);
            QueueMouse(buttonDown);
            MapReader.Instance?.RefreshPointerOverUI(center);
        }

        private void QueueMouse(bool left)
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            var st = new MouseState { position = mousePos };
            if (left) st = st.WithButton(MouseButton.Left, true);
            if (rightDown) st = st.WithButton(MouseButton.Right, true);
            InputSystem.QueueStateEvent(mouse, st);
            buttonDown = left;
        }

        private bool rightDown;

        // The right button (zoning off with the zone tool), kept down until let go.
        private void SetRightButton(bool down)
        {
            if (rightDown == down) return;
            rightDown = down;
            QueueMouse(buttonDown);
        }

        private void Click()
        {
            QueueMouse(true);
            releaseFrame = Time.frameCount + 2;
        }

        // ------------------------------------------------------------------ tools

        public void MenuClosed()
        {
            menuReleaseFrame = Time.frameCount + 2;
        }

        public void PickedFromMenu(PrefabBase prefab, string title)
        {
            bool ok = toolSystem.ActivatePrefabTool(prefab);
            lastTool = toolSystem.activeTool;
            lastPrefab = toolSystem.activePrefab;
            netStart = null;
            held = false;
            if (!ok) { Speech.Say("Can't use " + title); return; }
            string mode = ModeTitle();
            Speech.Say(title + (mode != null ? ", " + mode : "") + Hint());
        }

        private string Hint()
        {
            var tool = toolSystem.activeTool;
            string kind = tool?.toolID ?? "";
            if (hinted.Contains(kind)) return "";
            hinted.Add(kind);
            if (tool is NetToolSystem) return ". Space sets the start, then Space again builds to the cursor.";
            if (tool is ZoneToolSystem) return ". Space zones. Shift Tab changes how. F1 explains.";
            if (tool is ObjectToolSystem) return ". Space places it, Shift Space finds a place, Q and E rotate.";
            if (tool is BulldozeToolSystem) return ". Space removes what is at the cursor.";
            if (tool is AreaToolSystem) return ". Space adds a corner.";
            if (tool is SelectionToolSystem st && st.selectionType == SelectionType.MapTiles)
                return ". Move to land that is not yours (key 4 says) and press Space to choose that map tile; you hear its cost. Then F10 and the panel's Purchase button buy it.";
            return ". Space uses it.";
        }

        private string ModeTitle()
        {
            var tool = toolSystem.activeTool;
            if (tool == null || tool == defaultTool) return null;
            var modes = new List<ToolMode>();
            try { tool.GetUIModes(modes); } catch { }
            if (modes.Count < 2) return null;
            foreach (var m in modes) if (m.index == tool.uiModeIndex) return ModeName(tool, m.name);
            return null;
        }

        private static string ModeName(ToolBaseSystem tool, string name)
        {
            return Text.Translate("Tools.TOOL_MODE_TITLE[" + name + "]")
                ?? Text.Translate("Tools.TOOL_MODE[" + name + "]")
                ?? Text.Translate("Tools.MODE[" + name + "]")
                ?? Text.Humanize(name);
        }

        private void CycleToolMode()
        {
            var tool = toolSystem.activeTool;
            if (tool == null || tool == defaultTool) { Speech.Say("No tool"); return; }
            var modes = new List<ToolMode>();
            try { tool.GetUIModes(modes); } catch { }
            if (modes.Count < 2) { Speech.Say("This tool has one mode"); return; }
            int cur = modes.FindIndex(m => m.index == tool.uiModeIndex);
            var next = modes[(cur + 1) % modes.Count];
            switch (tool)
            {
                case NetToolSystem t: t.mode = (NetToolSystem.Mode)next.index; break;
                case ZoneToolSystem t: t.mode = (ZoneToolSystem.Mode)next.index; break;
                case BulldozeToolSystem t: t.mode = (BulldozeToolSystem.Mode)next.index; break;
                case AreaToolSystem t: t.mode = (AreaToolSystem.Mode)next.index; break;
                case ObjectToolSystem t: t.mode = (ObjectToolSystem.Mode)next.index; break;
                default: Speech.Say("Can't change this tool"); return;
            }
            if (held) { held = false; QueueMouse(false); }
            netStart = null;
            Speech.Say(ModeName(tool, next.name));
        }

        private bool Dragging(ToolBaseSystem tool)
        {
            return tool is ZoneToolSystem zt && (zt.mode == ZoneToolSystem.Mode.Marquee || zt.mode == ZoneToolSystem.Mode.Paint);
        }

        // The tool aims where the game's pointer is, a frame or more after it moves, and a tool just
        // picked needs a moment. Space waits (up to a second and a half) until the tool's own aim is on
        // the cursor's cell, so the click lands there.
        private float pendingApplyUntil = -1f;

        private bool ToolAimsAtCursor()
        {
            if (toolRaycast == null) toolRaycast = world.GetExistingSystemManaged<ToolRaycastSystem>();
            if (toolRaycast == null) return true;
            if (toolSystem.fullUpdateRequired) return false;
            if (toolSystem.activeTool is ZoneToolSystem) return centered;
            if (!toolRaycast.GetRaycastResult(out var r)) return false;
            // The bulldozer aims at a whole object, which the slanted view may hit off the cell (a tall
            // building's side).
            if (toolSystem.activeTool is BulldozeToolSystem) return true;
            // The zone tool's own aim can miss cells that have houses on them; the cursor's reading of
            // the cell is enough, as the pointer sits on the cursor.
            if (toolSystem.activeTool is ZoneToolSystem) return true;
            var p = r.m_Hit.m_HitPosition;
            // Buildings snap to the road beside them anyway, so their aim may be a little off the cell.
            float tol = toolSystem.activeTool is ObjectToolSystem ? Cell * 2f : Cell * 0.75f;
            return new Vector2(p.x - x, p.z - z).sqrMagnitude <= tol * tol;
        }
        private ToolRaycastSystem toolRaycast;

        private void Apply()
        {
            // Ending a drag lets go wherever the cursor is.
            if (held) { pendingApplyUntil = -1f; ApplyNow(); return; }
            if (!ToolAimsAtCursor())
            {
                // The zone tool only aims at zonable cells, so with nothing to aim at give up sooner.
                if (pendingApplyUntil < 0f) pendingApplyUntil = Time.realtimeSinceStartup + (toolSystem.activeTool is ZoneToolSystem ? 0.6f : 1.5f);
                return;
            }
            pendingApplyUntil = -1f;
            ApplyNow();
        }

        private void PendingApply()
        {
            if (pendingApplyUntil < 0f) return;
            if (!ToolActive) { pendingApplyUntil = -1f; return; }
            if (ToolAimsAtCursor()) { pendingApplyUntil = -1f; ApplyNow(); }
            else if (Time.realtimeSinceStartup > pendingApplyUntil)
            {
                pendingApplyUntil = -1f;
                try
                {
                    bool hit = toolRaycast != null && toolRaycast.GetRaycastResult(out var r);
                    string what = hit && toolRaycast.GetRaycastResult(out var r2) ? " hit " + r2.m_Hit.m_HitPosition + " entity " + r2.m_Owner : " no hit";
                    bool rayGround = MapReader.Instance != null && MapReader.Instance.TryCursorGround(Position, out var gy);
                    float sampled = float.NaN;
                    try { var data = terrain.GetHeightData(); sampled = TerrainUtils.SampleHeight(ref data, new float3(x, 0f, z)); } catch { }
                    string camInfo = "";
                    if (cameras.TryGetViewer(out var vw) && vw.camera != null)
                    {
                        var ray = vw.camera.ScreenPointToRay(new Vector3(Screen.width / 2f, Screen.height / 2f, 0f));
                        camInfo = " camera " + vw.camera.transform.position + " dir " + ray.direction + " screen " + Screen.width + "x" + Screen.height + " pixels " + vw.camera.pixelWidth + "x" + vw.camera.pixelHeight;
                    }
                    Log.Write("AIM gave up: tool " + toolSystem.activeTool?.toolID + " full " + toolSystem.fullUpdateRequired + what + " cursor " + x + " " + z + " mouse " + Mouse.current?.position.ReadValue()
                        + " ground " + GroundHeight() + " rayGround " + rayGround + " sampled " + sampled + " camFix " + camFix + " centered " + centered + camInfo);
                }
                catch { }
                Speech.Say("The tool isn't pointing here yet; press Space again");
            }
        }

        // ------------------------------------------------------------------ finding a place
        // Shift+Space with a building: try the cells around the cursor, nearest first, until the game
        // accepts the building there; the cursor stays on that cell and Space places it. Any key stops.
        private bool seeking;
        private Vector2 seekOrigin;
        private readonly List<Vector2> seekSpots = new List<Vector2>();
        private int seekIndex, seekWait;
        private const int SeekRadius = 10;

        private Vector2? seekFallback;
        private string seekFallbackWhy;

        private void SeekFound(Vector2 at, string warning)
        {
            seeking = false;
            float d = Vector2.Distance(seekOrigin, at);
            string where = d < 1f ? "It fits right here" : "Found a place " + Mathf.RoundToInt(d) + " meters " + Text.Compass(at.x - seekOrigin.x, at.y - seekOrigin.y);
            Speech.Say(where + (warning != null ? ", but with a warning: " + warning : "") + ". Space places it");
            MapReader.Instance?.QuietAt(Position);
            lastError = null;
        }

        private void StartSeek()
        {
            seekFallback = null;
            seekFallbackWhy = null;
            seekOrigin = Position;
            seekSpots.Clear();
            for (int dx = -SeekRadius; dx <= SeekRadius; dx++)
                for (int dz = -SeekRadius; dz <= SeekRadius; dz++)
                    if (dx * dx + dz * dz <= SeekRadius * SeekRadius) seekSpots.Add(new Vector2(dx, dz));
            seekSpots.Sort((a, b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));
            seekIndex = 0;
            seekWait = 6;
            seeking = true;
            Speech.Say("Looking for a place nearby");
        }

        private void SeekStep(Keyboard kb, bool toolActive)
        {
            if (!toolActive || !(toolSystem.activeTool is ObjectToolSystem)) { seeking = false; return; }
            if (kb.anyKey.wasPressedThisFrame && !kb.shiftKey.wasPressedThisFrame)
            {
                seeking = false;
                x = seekOrigin.x; z = seekOrigin.y;
                Speech.Say("Stopped looking");
                return;
            }
            if (seekWait > 0) { seekWait--; return; }
            if (!centered) { seekStable = 0; return; }
            if (++seekStable < 3) return;
            // This spot has had a few frames for the game to try the building here. Best is a spot
            // with no warning at all ("Road required" can be only a warning); a spot that is merely
            // allowed is kept in case nothing better is near.
            bool allowed = tempErrorQuery.IsEmptyIgnoreFilter && !tempObjectQuery.IsEmptyIgnoreFilter && ToolAimsAtCursor();
            string warnings = allowed ? ErrorReasons() : null;
            if (allowed && warnings == null && tempWarningQuery.IsEmptyIgnoreFilter) { SeekFound(Position, null); return; }
            if (allowed && seekFallback == null) { seekFallback = Position; seekFallbackWhy = warnings ?? "a warning"; }
            if (seekIndex >= seekSpots.Count)
            {
                if (seekFallback != null) { x = seekFallback.Value.x; z = seekFallback.Value.y; SeekFound(seekFallback.Value, seekFallbackWhy); return; }
                seeking = false;
                x = seekOrigin.x; z = seekOrigin.y;
                string why = ErrorReasons();
                Speech.Say("No place within " + Mathf.RoundToInt(SeekRadius * Cell) + " meters" + (why != null ? "; the game says: " + why : ""));
                return;
            }
            var off = seekSpots[seekIndex++];
            x = seekOrigin.x + off.x * Cell;
            z = seekOrigin.y + off.y * Cell;
            seekWait = 3;
            seekStable = 0;
        }
        private int seekStable;

        // The zone tool zones only the cells along roads; elsewhere a click does nothing.
        private bool ZoneToolOnZonableLand()
        {
            return MapReader.Instance == null || MapReader.Instance.ZoneCellAtCursor();
        }

        private void ApplyNow()
        {
            var tool = toolSystem.activeTool;
            // Fill on a cell that is not a zoning cell does nothing; Marquee and Paint can start anywhere
            // and the count afterwards says what they did.
            if (tool is ZoneToolSystem ztc && ztc.mode == ZoneToolSystem.Mode.FloodFill && !held && !ZoneToolOnZonableLand())
            {
                Speech.Say("No zonable land here; zoning goes along roads");
                return;
            }
            if (Dragging(tool))
            {
                var zt = (ZoneToolSystem)tool;
                if (!held)
                {
                    held = true;
                    dragStart = Position;
                    zoneCountBefore = CountZoneCells();
                    QueueMouse(true);
                    Speech.Say(zt.mode == ZoneToolSystem.Mode.Marquee ? "First corner. Move to the other corner and press Space." : "Painting. Move, then press Space to stop.");
                }
                else
                {
                    held = false;
                    QueueMouse(false);
                    zoneCheckFrame = Time.frameCount + 20;
                }
                return;
            }
            bool blocked = !tempErrorQuery.IsEmptyIgnoreFilter;
            string why = ErrorReasons();
            if (blocked)
            {
                Speech.Say("Can't place" + (why != null ? ": " + why : " here"));
                return;
            }
            if (tool is ZoneToolSystem) zoneCountBefore = CountZoneCells();
            // What it cost, said a moment later (with limited money): "Cost 4,000; 996,000 left".
            moneyBefore = Money();
            if (moneyBefore >= 0) moneyCheckFrame = Time.frameCount + 25;
            Click();
            string warn = !tempWarningQuery.IsEmptyIgnoreFilter && why != null ? ". Warning: " + why : "";
            if (tool is NetToolSystem)
            {
                if (netStart == null) Speech.Say("Start" + warn);
                else
                {
                    float m = Vector2.Distance(netStart.Value, Position);
                    Speech.Say("Built, " + Mathf.RoundToInt(m) + " meters" + warn);
                    // Then what its two ends joined, so you know the street is connected.
                    builtStart = netStart.Value;
                    builtEnd = Position;
                    builtEndFrame = Time.frameCount + 20;
                }
                netStart = Position;
            }
            else if (tool is ObjectToolSystem) Speech.Say("Placed" + warn);
            // The game may ask first ("Are you sure you want to bulldoze this building?"); that question
            // is read like any dialog, so "Removed" is said only if none came up.
            else if (tool is BulldozeToolSystem) bulldozeCheckFrame = Time.frameCount + 15;
            else if (tool is ZoneToolSystem) zoneCheckFrame = Time.frameCount + 20;
            else if (tool is SelectionToolSystem) tileCheckFrame = Time.frameCount + 20;
            else Speech.Say("Done" + warn);
        }

        // Zoning says how much it changed: Fill can spread over every connected cell of the same
        // zoning, across several streets, so the count tells whether it did what was meant.
        private int zoneCountBefore = -1;
        private int zoneCheckFrame = -1;
        private EntityQuery blockQuery;
        private Game.Zones.ZoneType zoneCounted;

        private int CountZoneCells()
        {
            try
            {
                var prefab = toolSystem.activePrefab;
                if (prefab == null) return -1;
                var pe = prefabs.GetEntity(prefab);
                if (!em.HasComponent<ZoneData>(pe)) return -1;
                zoneCounted = em.GetComponentData<ZoneData>(pe).m_ZoneType;
                if (blockQuery == default) blockQuery = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Zones.Block>(), ComponentType.ReadOnly<Game.Zones.Cell>());
                int n = 0;
                using (var blocks = blockQuery.ToEntityArray(Allocator.Temp))
                {
                    foreach (var b in blocks)
                    {
                        if (em.HasComponent<Temp>(b)) continue;
                        var cells = em.GetBuffer<Game.Zones.Cell>(b, true);
                        for (int i = 0; i < cells.Length; i++)
                            if ((cells[i].m_State & Game.Zones.CellFlags.Visible) != 0 && cells[i].m_Zone.Equals(zoneCounted)) n++;
                    }
                }
                return n;
            }
            catch (Exception e) { Log.Write("ERROR zone count: " + e.Message); return -1; }
        }

        private void SayZoneResult()
        {
            int after = CountZoneCells();
            if (zoneCountBefore < 0 || after < 0) { Speech.Say("Zoned"); return; }
            int d = after - zoneCountBefore;
            zoneCountBefore = -1;
            if (d > 0) Speech.Say("Zoned " + d + (d == 1 ? " cell" : " cells"));
            else if (d < 0) Speech.Say("Removed zoning from " + (-d) + " cells");
            else Speech.Say("Nothing changed: already zoned that way, or no zoning cells there");
        }

        // The reasons the game shows for a placement that does not work ("Not enough money").
        private string ErrorReasons()
        {
            var names = new List<string>();
            using (var icons = iconQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var e in icons)
                {
                    var pf = em.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (!em.HasComponent<ToolErrorData>(pf)) continue;
                    string n = null;
                    try { n = Text.Translate("Notifications.TITLE[" + prefabs.GetPrefabName(pf) + "]"); } catch { }
                    if (n == null) n = Text.Humanize(em.GetComponentData<ToolErrorData>(pf).m_Error.ToString());
                    if (!names.Contains(n)) names.Add(n);
                }
            }
            // The game lists them in no set order; sort so the same problems read the same each time.
            names.Sort(StringComparer.Ordinal);
            return names.Count > 0 ? string.Join(", ", names) : null;
        }

        // A city with nobody in it yet: where to begin.
        private bool tipped;
        private float tipAt = -1f;
        private void NewCityTip()
        {
            try
            {
                var city = world.GetExistingSystemManaged<CitySystem>()?.City ?? Entity.Null;
                if (city == Entity.Null || !em.HasComponent<Game.City.Population>(city)) return;
                if (em.GetComponentData<Game.City.Population>(city).m_Population > 0) return;
                Speech.Say("New city. F1 says the keys. To begin, Control Page Down to Road ends, then Page Down: the open ends of the roads the map starts with, which lead to the highway. Build your streets on from there with Tab, Roads, zone along them, then add power, water and sewage.", false);
            }
            catch { }
        }

        // ------------------------------------------------------------------ for the fix menu

        public EntityManager EM => em;

        public void InspectHere() => Inspect();

        public List<BuildMenu.Asset> BuildMenuAssets(Func<Entity, bool> filter) => menu.Assets(filter);

        /// <summary>The City helper's recommended building for a system, built in a good place.</summary>
        public void HelperBuild(string system) => helper.BuildFor(system);
        public bool HasAny(string system) => helper.HasAny(system);

        private void GoTo(Vector2 p, string title)
        {
            Vector2 from = Position;
            float d = Vector2.Distance(from, p);
            JumpTo(p);
            MapReader.Instance?.QuietAt(Position);
            Speech.Say(title + ". " + (d < 4f ? "here" : Mathf.RoundToInt(d) + " meters " + Text.Compass(p.x - from.x, p.y - from.y)));
        }

        public void GoToNearest(string what, Func<Entity, Entity, bool> match)
        {
            if (scanner.Nearest("Services", Position, (e, t) => em.Exists(e) && match(e, em.HasComponent<PrefabRef>(e) ? em.GetComponentData<PrefabRef>(e).m_Prefab : Entity.Null), out var p, out var title)) GoTo(p, title);
            else Speech.Say("No " + what + " yet");
        }

        public void GoToNearestService(string keyword)
        {
            if (scanner.Nearest("Services", Position, (e, t) => (scanner.ServiceOf(e) ?? "").IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0, out var p, out var title)) GoTo(p, title);
            else Speech.Say("No " + keyword.ToLowerInvariant() + " service yet");
        }

        public void GoToNearestShore()
        {
            if (scanner.Nearest("Water", Position, null, out var p, out var title)) GoTo(p, title);
            else Speech.Say("No water found nearby");
        }

        public void GoToNearestUnzoned()
        {
            if (scanner.Nearest("Zones", Position, (e, t) => t.StartsWith("Not zoned", StringComparison.Ordinal), out var p, out var title)) GoTo(p, title);
            else Speech.Say("No unzoned land beside the roads; build more roads first");
        }

        public void GoToNearestRoad()
        {
            if (scanner.Nearest("Roads", Position, null, out var p, out var title)) GoTo(p, title);
            else Speech.Say("No roads yet");
        }

        public void OpenBuildMenuAt(string menuName, string categoryName = null)
        {
            menu.OpenAt(menuName, categoryName);
        }

        // Bulldozer on, then Space on the building at the cursor (the game asks to confirm).
        public void BulldozeHere()
        {
            var e = menu.BulldozerEntity();
            if (e == Entity.Null || !prefabs.TryGetPrefab<PrefabBase>(e, out var p)) { Speech.Say("No bulldozer"); return; }
            if (!(toolSystem.activeTool is BulldozeToolSystem)) toolSystem.ActivatePrefabTool(p);
            lastTool = toolSystem.activeTool; lastPrefab = toolSystem.activePrefab;
            Speech.Say("Bulldozing");
            pendingApplyUntil = Time.realtimeSinceStartup + 2f;
        }

        private void Inspect()
        {
            // With no tool, a click selects what is there and the game opens its information panel.
            Click();
            inspectCheckFrame = Time.frameCount + 12;
        }

        private void ToggleBulldozer()
        {
            if (toolSystem.activeTool is BulldozeToolSystem) { toolSystem.activeTool = defaultTool; return; }
            var e = menu.BulldozerEntity();
            if (e != Entity.Null && prefabs.TryGetPrefab<PrefabBase>(e, out var p)) toolSystem.ActivatePrefabTool(p);
            else Speech.Say("No bulldozer");
        }

        private void DeferredChecks(bool toolActive)
        {
            int f = Time.frameCount;
            if (f == errorCheckFrame)
            {
                errorCheckFrame = -1;
                if (toolActive && !held && (!(toolSystem.activeTool is NetToolSystem) || netStart != null))
                {
                    string err = tempErrorQuery.IsEmptyIgnoreFilter ? null : (ErrorReasons() ?? "blocked");
                    if (err != null && err != lastError) Speech.Say("Can't place: " + err, false);
                    else if (err == null && lastError != null) Speech.Say("Can place here", false);
                    lastError = err;
                }
            }
            if (f == rotationCheckFrame) { rotationCheckFrame = -1; SayRotation(); }
            if (zoneCheckFrame >= 0 && f >= zoneCheckFrame) { zoneCheckFrame = -1; SayZoneResult(); }
            if (tileCheckFrame >= 0 && f >= tileCheckFrame)
            {
                // Map tiles: what is chosen now, its price, and anything stopping the purchase.
                tileCheckFrame = -1;
                var mt = world.GetExistingSystemManaged<MapTilePurchaseSystem>();
                if (mt != null)
                {
                    var st = mt.status;
                    var why = new List<string>();
                    if ((st & TilePurchaseErrorFlags.NoSelection) != 0) why.Add("nothing chosen; this land may be yours already");
                    if ((st & TilePurchaseErrorFlags.InsufficientFunds) != 0) why.Add("not enough money");
                    if ((st & TilePurchaseErrorFlags.InsufficientPermits) != 0) why.Add("no tile permits left; reach the next milestone for more");
                    if ((st & (TilePurchaseErrorFlags.NoAvailable | TilePurchaseErrorFlags.NoCurrentlyAvailable)) != 0) why.Add("no tiles can be bought now");
                    string cost = mt.cost > 0 ? "Chosen, costs " + mt.cost.ToString("N0", CultureInfo.InvariantCulture) + (mt.upkeep > 0 ? ", upkeep " + mt.upkeep.ToString("N0", CultureInfo.InvariantCulture) + " a month" : "") : "Chosen";
                    Speech.Say(why.Count > 0 ? (mt.cost > 0 ? cost + ". " : "") + "Can't buy: " + string.Join(", ", why) : cost + ". F10, then the Purchase button, buys it", false);
                }
            }
            if (moneyCheckFrame >= 0 && f >= moneyCheckFrame)
            {
                moneyCheckFrame = -1;
                int now = Money();
                if (now >= 0 && moneyBefore >= 0 && now < moneyBefore)
                    Speech.Say("Cost " + (moneyBefore - now).ToString("N0", CultureInfo.InvariantCulture) + "; " + now.ToString("N0", CultureInfo.InvariantCulture) + " left", false);
                else if (now >= 0 && moneyBefore >= 0 && now > moneyBefore && toolSystem.activeTool is BulldozeToolSystem)
                    Speech.Say("Refund " + (now - moneyBefore).ToString("N0", CultureInfo.InvariantCulture) + "; " + now.ToString("N0", CultureInfo.InvariantCulture) + " now", false);
            }
            if (bulldozeCheckFrame >= 0 && f >= bulldozeCheckFrame) { bulldozeCheckFrame = -1; if (JsMapFocus) Speech.Say("Removed"); }
            if (builtEndFrame >= 0 && f >= builtEndFrame)
            {
                builtEndFrame = -1;
                string own = NewStreetName(builtStart, builtEnd);
                string a = EndReport(builtStart, own), b = EndReport(builtEnd, own);
                if (a != null && b != null) Speech.Say("Start " + a + "; end " + b, false);
            }
            if (f == escapeCheckFrame)
            {
                escapeCheckFrame = -1;
                if (toolActive && escapeHadStart && toolSystem.activeTool is NetToolSystem) Speech.Say("Start cleared");
            }
            if (f == inspectCheckFrame)
            {
                inspectCheckFrame = -1;
                if (toolSystem.selected == Entity.Null) Speech.Say("Nothing to select here");
            }
        }

        // Q and E: turn the building a step (45 degrees) the way the game's own right click does,
        // through the object tool's rotate. A building lined up with a road can't be turned.
        private static readonly System.Reflection.MethodInfo RotateMethod = typeof(ObjectToolSystem).GetMethod("Rotate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, new[] { typeof(float), typeof(bool), typeof(bool) }, null);
        private static readonly System.Reflection.FieldInfo RotationField = typeof(ObjectToolSystem).GetField("m_Rotation", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        private bool IsSnapped(ObjectToolSystem tool)
        {
            try
            {
                object native = RotationField?.GetValue(tool);
                if (native == null) return false;
                object rot = native.GetType().GetProperty("Value").GetValue(native);
                var f = rot.GetType().GetField("m_IsSnapped");
                return f != null && (bool)f.GetValue(rot);
            }
            catch { return false; }
        }

        private void RotateObject(ObjectToolSystem tool, int dir)
        {
            if (IsSnapped(tool)) { Speech.Say("Lined up with the road; move away from the road to turn it"); return; }
            if (RotateMethod == null) { Speech.Say("Can't turn it"); return; }
            try { RotateMethod.Invoke(tool, new object[] { dir * Mathf.PI / 4f, false, true }); }
            catch (Exception e) { Log.Write("ERROR rotate: " + e); Speech.Say("Can't turn it"); return; }
            rotationCheckFrame = Time.frameCount + 3;
        }

        private void SayRotation()
        {
            Entity want = Entity.Null;
            try { if (toolSystem.activePrefab != null) want = prefabs.GetEntity(toolSystem.activePrefab); } catch { }
            using (var objs = tempObjectQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var e in objs)
                {
                    if (want != Entity.Null && em.GetComponentData<PrefabRef>(e).m_Prefab != want) continue;
                    var rot = em.GetComponentData<Game.Objects.Transform>(e).m_Rotation;
                    float3 fwd = math.mul(rot, new float3(0f, 0f, 1f));
                    float deg = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
                    if (deg < 0) deg += 360f;
                    Speech.Say("Facing " + Text.Compass(fwd.x, fwd.z) + ", " + Mathf.RoundToInt(deg) + " degrees");
                    return;
                }
            }
            Speech.Say("Rotated");
        }

        // Says when the tool changes by other means (Escape, the game's own shortcuts).
        private void WatchTool(bool active)
        {
            var tool = toolSystem.activeTool;
            var prefab = toolSystem.activePrefab;
            if (ReferenceEquals(tool, lastTool) && ReferenceEquals(prefab, lastPrefab)) return;
            var oldPrefab = lastPrefab;
            lastTool = tool;
            lastPrefab = prefab;
            netStart = null;
            lastError = null;
            if (held) { held = false; QueueMouse(false); }
            if (!active) return;
            // The helper's jobs switch tools themselves and say what they did.
            if (JobRunning || autoToolOffFrame >= 0 || Time.frameCount < toolQuietUntil) return;
            if (tool == null || tool == defaultTool)
            {
                string was = menu.TitleOfPrefab(oldPrefab);
                Speech.Say(was != null ? was + " off" : "Tool off");
            }
            else
            {
                string title = menu.TitleOfPrefab(prefab) ?? Text.Humanize(tool.toolID);
                string mode = ModeTitle();
                Speech.Say(title + (mode != null ? ", " + mode : "") + Hint());
            }
        }

        private void WatchSpeed(bool active)
        {
            if (sim == null) return;
            float s = sim.selectedSpeed;
            if (lastSpeed < 0f) { lastSpeed = s; return; }
            if (Mathf.Approximately(s, lastSpeed)) return;
            lastSpeed = s;
            if (active) Speech.Say(SpeedText(s));
        }

        // Shift+1, 2, 3: the game's speeds 1, 2 and 4 (WatchSpeed says it).
        private void SetSpeed(int index)
        {
            if (sim == null) return;
            float s = Mathf.Pow(2f, index);
            if (Mathf.Approximately(sim.selectedSpeed, s)) Speech.Say(SpeedText(s));
            sim.selectedSpeed = s;
        }

        // Alerts, like RimWorld's: said when the city runs short of power, water or sewage and when it
        // has enough again; Alt+A says what is wrong now.
        private float nextAlertCheck;
        private string alertPower, alertWater, alertSewage;
        private bool alertsKnown;

        private void WatchAlerts(bool active)
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextAlertCheck) return;
            nextAlertCheck = now + 3f;
            string p = PowerAlert(), w = WaterAlert(false), s = WaterAlert(true);
            // A newly loaded city takes a few seconds to settle: take stock quietly first.
            if (now < quietUntil) alertsKnown = false;
            if (alertsKnown && active)
            {
                if (p != alertPower) Notify(p ?? "Power is enough again");
                if (w != alertWater) Notify(w ?? "Water is enough again");
                if (s != alertSewage) Notify(s ?? "Sewage is handled again");
            }
            // A short only counts once it has been seen; growing numbers in it are not said each time.
            alertPower = p; alertWater = w; alertSewage = s;
            alertsKnown = true;
        }

        private string PowerAlert()
        {
            var el = world.GetExistingSystemManaged<ElectricityStatisticsSystem>();
            if (el == null || el.consumption <= 0) return null;
            return el.fulfilledConsumption < el.consumption ? "Alert: not enough electricity" : null;
        }

        private string WaterAlert(bool sewage)
        {
            var wa = world.GetExistingSystemManaged<WaterStatisticsSystem>();
            if (wa == null) return null;
            if (!sewage) return wa.freshConsumption > 0 && wa.fulfilledFreshConsumption < wa.freshConsumption ? "Alert: not enough water" : null;
            return wa.sewageConsumption > 0 && wa.fulfilledSewageConsumption < wa.sewageConsumption ? "Alert: sewage is backing up" : null;
        }

        private void SayAlerts(bool always)
        {
            var parts = new List<string>();
            foreach (var a in new[] { PowerAlert(), WaterAlert(false), WaterAlert(true) }) if (a != null) parts.Add(a.Replace("Alert: ", ""));
            // Buildings missing a connection: the usual cause is a road not joined to the rest.
            int noPower = 0, noWater = 0, noSewage = 0;
            try
            {
                var q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Game.Buildings.ElectricityConsumer>());
                using (var list = q.ToEntityArray(Allocator.Temp))
                    foreach (var b in list)
                    {
                        if (em.HasComponent<Temp>(b)) continue;
                        var ec = em.GetComponentData<Game.Buildings.ElectricityConsumer>(b);
                        if (ec.m_WantedConsumption > 0 && !ec.electricityConnected) noPower++;
                    }
                var q2 = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Game.Buildings.WaterConsumer>());
                using (var list = q2.ToEntityArray(Allocator.Temp))
                    foreach (var b in list)
                    {
                        if (em.HasComponent<Temp>(b)) continue;
                        var wc = em.GetComponentData<Game.Buildings.WaterConsumer>(b);
                        if (wc.m_WantedConsumption <= 0) continue;
                        if (!wc.waterConnected) noWater++;
                        if (!wc.sewageConnected) noSewage++;
                    }
            }
            catch (Exception e) { Log.Write("ERROR alerts: " + e.Message); }
            if (noPower > 0) parts.Add(noPower + (noPower == 1 ? " building" : " buildings") + " not connected to power");
            if (noWater > 0) parts.Add(noWater + (noWater == 1 ? " building" : " buildings") + " not connected to water");
            if (noSewage > 0) parts.Add(noSewage + (noSewage == 1 ? " building" : " buildings") + " not connected to sewage");
            // The game's warnings over buildings, by kind, most first: "Lack of Labor at 21 buildings".
            var counts = ProblemCounts();
            var kinds = new List<KeyValuePair<string, int>>(counts);
            kinds.Sort((a, b) => b.Value.CompareTo(a.Value));
            foreach (var k in kinds) parts.Add(k.Key + " at " + k.Value + (k.Value == 1 ? " building" : " buildings"));
            if (parts.Count == 0) { if (always) Speech.Say("No alerts"); return; }
            Speech.Say("Alerts: " + string.Join(". ", parts) + ". Control Page Down to Problems goes to them; Enter there offers fixes");
        }

        // How many buildings show each of the game's warnings (by its title), power and water ones left
        // out as they are counted above.
        private Dictionary<string, int> ProblemCounts()
        {
            var counts = new Dictionary<string, int>();
            var reader = MapReader.Instance;
            if (reader == null) return counts;
            try
            {
                var q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Game.Notifications.IconElement>());
                using (var list = q.ToEntityArray(Allocator.Temp))
                    foreach (var b in list)
                    {
                        if (em.HasComponent<Temp>(b)) continue;
                        foreach (var t in reader.ProblemIcons(b, true)) counts[t] = counts.TryGetValue(t, out var n) ? n + 1 : 1;
                    }
            }
            catch (Exception e) { Log.Write("ERROR problem counts: " + e.Message); }
            return counts;
        }

        // A kind of warning showing up in the city for the first time is said once, like a RimWorld
        // alert ("Alert: Garbage piling up, 2 buildings"); it is said again only after it has gone.
        private readonly HashSet<string> knownProblems = new HashSet<string>();
        private float nextProblemCheck;
        private bool problemsKnown;

        private void WatchProblems(bool active)
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextProblemCheck) return;
            nextProblemCheck = now + 10f;
            var counts = ProblemCounts();
            if (now < quietUntil + 5f) problemsKnown = false;
            if (problemsKnown && active)
                foreach (var kv in counts)
                    if (!knownProblems.Contains(kv.Key)) Notify("Alert: " + kv.Key + ", " + kv.Value + (kv.Value == 1 ? " building" : " buildings"));
            knownProblems.Clear();
            foreach (var k in counts.Keys) knownProblems.Add(k);
            problemsKnown = true;
        }

        private static string SpeedText(float s)
        {
            if (s <= 0f) return "Paused";
            return "Speed " + (s <= 1.01f ? 1 : s <= 2.01f ? 2 : 3);
        }

        private void SayTime()
        {
            string when = "";
            try
            {
                var dt = timeSystem.GetCurrentDateTime();
                when = dt.ToString("HH:mm", CultureInfo.InvariantCulture) + ", " + dt.ToString("MMMM yyyy", CultureInfo.InvariantCulture) + ". ";
            }
            catch { }
            Speech.Say(when + (sim != null ? SpeedText(sim.selectedSpeed) : ""));
        }

        private void SayCoordinates()
        {
            Speech.Say(string.Format(CultureInfo.InvariantCulture, "{0:0} meters {1}, {2:0} meters {3} of the map centre",
                Mathf.Abs(x), x >= 0 ? "east" : "west", Mathf.Abs(z), z >= 0 ? "north" : "south"));
        }
    }
}





