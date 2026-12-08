using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Input;
using Game.Net;
using Game.Prefabs;
using Game.Rendering;
using Game.SceneFlow;
using Game.Tools;
using Game.UI;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;
using Building = Game.Buildings.Building;

namespace CS2Access
{
    /// <summary>
    /// What is on the map under the game's pointer (the mouse; with a controller, the middle of the screen).
    /// Every frame it casts two rays through the game's raycast service, the same way the game's tools do:
    /// one for buildings, roads, other objects, terrain and water, and one for zone cells. When what is
    /// under the pointer changes, it is spoken in short ("123 Oak Street, low density residential, no power").
    /// Keys in the city: K details of what is there; L automatic reading on or off; J puts the mouse
    /// pointer in the middle of the screen.
    /// </summary>
    internal class MapReader : MonoBehaviour
    {
        private readonly object objectRay = new object();
        private readonly object zoneRay = new object();

        private World world;
        private EntityManager em;
        private RaycastSystem raycast;
        private NameSystem names;
        private PrefabSystem prefabs;
        private ZoneSystem zoneSystem;
        private CameraUpdateSystem cameras;
        private Game.Simulation.WaterSystem waterSystem;

        public static MapReader Instance;
        private Spot lastSpot;
        private bool auto = true;
        private string lastSpoken = "";
        private bool queued;
        private bool inCity;
        private string candidate = "";
        private float candidateSince;

        private struct Spot
        {
            public bool hasObject;
            public RaycastResult obj;
            public bool hasZone;
            public RaycastResult zone;
        }

        private bool Ready()
        {
            if (GameManager.instance == null || GameManager.instance.gameMode != GameMode.Game) return false;
            if (world == null || !world.IsCreated)
            {
                world = World.DefaultGameObjectInjectionWorld;
                if (world == null) return false;
                em = world.EntityManager;
                raycast = world.GetExistingSystemManaged<RaycastSystem>();
                names = world.GetExistingSystemManaged<NameSystem>();
                prefabs = world.GetExistingSystemManaged<PrefabSystem>();
                zoneSystem = world.GetExistingSystemManaged<ZoneSystem>();
                cameras = world.GetExistingSystemManaged<CameraUpdateSystem>();
            }
            return raycast != null && names != null && prefabs != null && cameras != null;
        }

        private void Update()
        {
            if (!Ready())
            {
                queued = false;
                lastSpoken = "";
                inCity = false;
                return;
            }
            if (!inCity)
            {
                // Just arrived in the city: start with the pointer in the middle of the view.
                inCity = true;
                if (InputManager.instance != null && !InputManager.instance.isGamepadControlSchemeActive) CenterPointer();
            }
            try
            {
                var imx = InputManager.instance;
                if (imx != null && !imx.isGamepadControlSchemeActive && Time.realtimeSinceStartup >= nextPointerRefresh)
                {
                    nextPointerRefresh = Time.realtimeSinceStartup + 0.5f;
                    RefreshPointerOverUI(imx.mousePosition);
                }
                Spot spot = queued ? ReadResults() : default;
                bool spotFromCursor = queuedCursor;
                Vector2 spotAt = queuedAt;
                lastSpot = spot;
                lastSpotFromCursor = spotFromCursor;
                lastSpotAt = spotAt;
                ReadProbe();
                QueueRays();
                QueueProbe();
                HandleKeys(spot);
                var cursor = MapCursor.Instance;
                if (cursor != null && cursor.Active)
                {
                    // The keyboard cursor: speak what is on the cell it moved to, as soon as it is known.
                    if (spotFromCursor && speakPending && spotAt == speakAt)
                    {
                        speakPending = false;
                        string text = Describe(spot, false);
                        lastSpoken = text;
                        spokenHere.Clear();
                        spokenHere.Add(text);
                        watchAt = spotAt;
                        candidate = text;
                        candidateSince = Time.realtimeSinceStartup;
                        string said = speakPrefix == null ? text : (auto ? speakPrefix + text : speakPrefix.TrimEnd(' ', '.'));
                        if (speakSuffix != null) said = (auto || speakPrefix != null ? said + ". " : "") + speakSuffix;
                        if (speakQuiet) speakQuiet = false;
                        else if (speakPrefix != null || speakSuffix != null || auto) Speech.Say(said, true);
                    }
                    else if (auto && spotFromCursor && !speakPending && spotAt == cursor.Position && !cursor.ToolActive && !cursor.MenuOpen)
                    {
                        // What is on the cell changed while the cursor stayed (a house was finished).
                        // Each text once per stay: a cell on the edge of a house and a road would
                        // otherwise go back and forth between them.
                        if (watchAt != spotAt) { spokenHere.Clear(); watchAt = spotAt; }
                        string text = Describe(spot, false);
                        float now = Time.realtimeSinceStartup;
                        if (text != candidate) { candidate = text; candidateSince = now; }
                        else if (!string.IsNullOrEmpty(text) && !spokenHere.Contains(text) && now - candidateSince >= 1f)
                        {
                            lastSpoken = text;
                            spokenHere.Add(text);
                            Speech.Say(text, false);
                        }
                    }
                }
                else if (auto && queued && PointerOnMap())
                {
                    // Speak once what is under the pointer has stayed the same for a moment, so a
                    // moving camera does not chatter over every edge it crosses.
                    string text = Describe(spot, false);
                    float now = Time.realtimeSinceStartup;
                    if (text != candidate) { candidate = text; candidateSince = now; }
                    else if (!string.IsNullOrEmpty(text) && text != lastSpoken && now - candidateSince >= 0.12f)
                    {
                        lastSpoken = text;
                        Speech.Say(text, true);
                    }
                }
            }
            catch (Exception e)
            {
                Log.Write("ERROR map reader: " + e);
                enabled = false;
            }
        }

        // The pointer is over the map, not over a panel or menu, and the map is being controlled.
        private static bool PointerOnMap()
        {
            var im = InputManager.instance;
            if (im == null) return false;
            if (!im.controlOverWorld) return false;
            if (im.mouseOverUI && !im.isGamepadControlSchemeActive) return false;
            return true;
        }

        // ------------------------------------------------------------------ the keyboard cursor

        private Vector2 watchAt;
        private readonly List<string> spokenHere = new List<string>();
        private bool queuedCursor;
        private Vector2 queuedAt;
        private bool speakPending;
        private string speakPrefix;
        private Vector2 speakAt;

        public bool Auto => auto;

        /// <summary>There is a zoning cell under the cursor (zoned or not, built on or not).</summary>
        public bool ZoneCellAtCursor()
        {
            var c = MapCursor.Instance;
            if (c == null || !lastSpotFromCursor || lastSpotAt != c.Position) return true;   // not known yet: let the game decide
            return ZoneAt(lastSpot, false) != null;
        }
        private bool lastSpotFromCursor;
        private Vector2 lastSpotAt;

        /// <summary>Say what is at the cursor's cell once it is known, after prefix (may be null).</summary>
        public void SpeakCursor(string prefix, Vector2 at, string suffix = null)
        {
            speakPending = true;
            speakQuiet = false;
            speakPrefix = prefix;
            speakSuffix = suffix;
            speakAt = at;
        }
        private string speakSuffix;
        private bool speakQuiet;

        /// <summary>The cursor was put here and what it is was already said: take the cell as known.</summary>
        public void QuietAt(Vector2 at)
        {
            speakPending = true;
            speakQuiet = true;
            speakPrefix = null;
            speakSuffix = null;
            speakAt = at;
        }

        // A straight down line through a map position. It starts a few hundred meters above the ground:
        // the game's raycast leaves out objects that look tiny from where the line starts.
        private Game.Simulation.TerrainSystem terrainSystem;
        private Colossal.Mathematics.Line3.Segment Down(Vector2 p)
        {
            float ground = 0f;
            try
            {
                if (terrainSystem == null) terrainSystem = world.GetExistingSystemManaged<Game.Simulation.TerrainSystem>();
                var data = terrainSystem.GetHeightData();
                ground = Game.Simulation.TerrainUtils.SampleHeight(ref data, new Unity.Mathematics.float3(p.x, 0f, p.y));
            }
            catch { }
            return new Colossal.Mathematics.Line3.Segment(new Unity.Mathematics.float3(p.x, ground + 500f, p.y), new Unity.Mathematics.float3(p.x, ground - 100f, p.y));
        }

        // Many cells at once (for the cursor's jumps): what each would say, a frame later.
        private List<Vector2> probePoints;
        private Action<List<string>> probeDone;
        private bool probeQueued;
        private readonly List<object> probeKeys = new List<object>();

        public bool Probe(List<Vector2> points, Action<List<string>> done)
        {
            if (probePoints != null) return false;
            probePoints = points;
            probeDone = done;
            probeQueued = false;
            return true;
        }

        private void QueueProbe()
        {
            if (probePoints == null || probeQueued) return;
            while (probeKeys.Count < probePoints.Count * 2) probeKeys.Add(new object());
            for (int i = 0; i < probePoints.Count; i++)
            {
                var line = Down(probePoints[i]);
                raycast.AddInput(probeKeys[2 * i], ObjectInput(line));
                raycast.AddInput(probeKeys[2 * i + 1], ZoneInput(line));
            }
            probeQueued = true;
        }

        private void ReadProbe()
        {
            if (probePoints == null || !probeQueued) return;
            var texts = new List<string>();
            for (int i = 0; i < probePoints.Count; i++)
            {
                var spot = new Spot();
                var r = raycast.GetResult(probeKeys[2 * i]);
                if (r.IsCreated && r.Length > 0 && r[0].m_Owner != Entity.Null) { spot.hasObject = true; spot.obj = r[0]; }
                var z = raycast.GetResult(probeKeys[2 * i + 1]);
                if (z.IsCreated && z.Length > 0 && z[0].m_Owner != Entity.Null) { spot.hasZone = true; spot.zone = z[0]; }
                texts.Add(Describe(spot, false));
            }
            var done = probeDone;
            probePoints = null;
            probeDone = null;
            probeQueued = false;
            try { done?.Invoke(texts); } catch (Exception e) { Log.Write("ERROR probe: " + e); }
        }

        private static RaycastInput ObjectInput(Colossal.Mathematics.Line3.Segment line)
        {
            return new RaycastInput
            {
                m_Line = line,
                m_TypeMask = TypeMask.Terrain | TypeMask.StaticObjects | TypeMask.Net | TypeMask.Water,
                m_CollisionMask = CollisionMask.OnGround | CollisionMask.Overground,
                m_NetLayerMask = Layer.All & ~(Layer.MarkerPathway | Layer.MarkerTaxiway | Layer.LaneEditor),
                m_Flags = RaycastFlags.OutsideConnections | RaycastFlags.BuildingLots,
                m_AreaTypeMask = Game.Areas.AreaTypeMask.None,
            };
        }

        private static RaycastInput ZoneInput(Colossal.Mathematics.Line3.Segment line)
        {
            return new RaycastInput
            {
                m_Line = line,
                m_TypeMask = TypeMask.Zones,
                m_CollisionMask = CollisionMask.OnGround | CollisionMask.Overground,
            };
        }

        private void QueueRays()
        {
            var cursor = MapCursor.Instance;
            if (cursor != null && cursor.Active)
            {
                var down = Down(cursor.Position);
                raycast.AddInput(objectRay, ObjectInput(down));
                raycast.AddInput(zoneRay, ZoneInput(down));
                // The bare ground under the cursor, for the camera to put the cursor in the middle.
                raycast.AddInput(groundRay, new RaycastInput { m_Line = down, m_TypeMask = TypeMask.Terrain, m_CollisionMask = CollisionMask.OnGround | CollisionMask.Overground });
                groundQueued = true;
                groundQueuedAt = cursor.Position;
                queuedCursor = true;
                queuedAt = cursor.Position;
                queued = true;
                return;
            }
            queuedCursor = false;
            if (!cameras.TryGetViewer(out var viewer) || viewer.camera == null) { queued = false; return; }
            var line = ToolRaycastSystem.CalculateRaycastLine(viewer.camera);
            var objects = new RaycastInput
            {
                m_Line = line,
                m_TypeMask = TypeMask.Terrain | TypeMask.StaticObjects | TypeMask.Net | TypeMask.Water,
                m_CollisionMask = CollisionMask.OnGround | CollisionMask.Overground,
                m_NetLayerMask = Layer.All & ~(Layer.MarkerPathway | Layer.MarkerTaxiway | Layer.LaneEditor),
                m_Flags = RaycastFlags.OutsideConnections | RaycastFlags.BuildingLots,
                m_AreaTypeMask = Game.Areas.AreaTypeMask.None,
            };
            var zones = new RaycastInput
            {
                m_Line = line,
                m_TypeMask = TypeMask.Zones,
                m_CollisionMask = CollisionMask.OnGround | CollisionMask.Overground,
            };
            raycast.AddInput(objectRay, objects);
            raycast.AddInput(zoneRay, zones);
            queued = true;
        }

        private readonly object groundRay = new object();
        private bool groundQueued;
        private Vector2 groundQueuedAt;
        private Vector2 groundAt = new Vector2(float.NaN, float.NaN);
        private float groundY;

        /// <summary>The ground height under the cursor, from a ray straight down (when known for that spot).</summary>
        public bool TryCursorGround(Vector2 at, out float y)
        {
            y = groundY;
            return groundAt == at;
        }

        private Spot ReadResults()
        {
            if (groundQueued)
            {
                groundQueued = false;
                var g = raycast.GetResult(groundRay);
                if (g.IsCreated && g.Length > 0 && g[0].m_Owner != Entity.Null) { groundY = g[0].m_Hit.m_HitPosition.y; groundAt = groundQueuedAt; }
            }
            var spot = new Spot();
            var r = raycast.GetResult(objectRay);
            if (r.IsCreated && r.Length > 0 && r[0].m_Owner != Entity.Null) { spot.hasObject = true; spot.obj = r[0]; }
            var z = raycast.GetResult(zoneRay);
            if (z.IsCreated && z.Length > 0 && z[0].m_Owner != Entity.Null) { spot.hasZone = true; spot.zone = z[0]; }
            return spot;
        }

        private void HandleKeys(Spot spot)
        {
            var kb = Keyboard.current;
            var im = InputManager.instance;
            if (kb == null || im == null || im.hasInputFieldFocus) return;
            if (kb.ctrlKey.isPressed || kb.altKey.isPressed) return;
            // Letters search the build menu while it is open.
            if (MapCursor.Instance != null && MapCursor.Instance.MenuOpen) return;
            if (kb.kKey.wasPressedThisFrame)
            {
                if (!queued) Speech.Say("Nothing under the pointer yet");
                else
                {
                    string text = Describe(spot, true);
                    Speech.Say(string.IsNullOrEmpty(text) ? "Nothing here" : text);
                }
            }
            else if (kb.nKey.wasPressedThisFrame)
            {
                Speech.Say(CitySummary());
            }
            else if (kb.lKey.wasPressedThisFrame)
            {
                auto = !auto;
                lastSpoken = "";
                Speech.Say(auto ? "Map reading on" : "Map reading off");
            }
            else if (kb.jKey.wasPressedThisFrame)
            {
                CenterPointer();
                Speech.Say("Pointer in the middle of the screen");
            }
        }

        private void Awake() { Instance = this; }

        // Puts the mouse pointer in the middle of the screen. The game only notices where the pointer is
        // (over the map or over a panel) when it moves, so this also brings that up to date.
        public void CenterPointer()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            mouse.WarpCursorPosition(new Vector2(Screen.width / 2f, Screen.height / 2f));
            lastSpoken = "";
            RefreshPointerOverUI(new Vector2(Screen.width / 2f, Screen.height / 2f));
        }

        // Tells the game's UI where the pointer is, as a mouse move would. The game only updates whether
        // the pointer is over a panel or over the map on mouse events, so with a still mouse (a blind player
        // rarely moves it) that would go out of date when panels open and close.
        private float nextPointerRefresh;
        public void RefreshPointerOverUI(Vector2 screenPos)
        {
            try
            {
                var uiView = GameManager.instance?.userInterface?.view;
                if (uiView?.View == null || Screen.width <= 0 || Screen.height <= 0) return;
                using (var md = new cohtml.Net.MouseEventData())
                {
                    md.Type = cohtml.Net.MouseEventData.EventType.MouseMove;
                    md.X = (int)(screenPos.x / Screen.width * uiView.width);
                    md.Y = (int)((1f - screenPos.y / Screen.height) * uiView.height);
                    uiView.View.MouseEvent(md);
                }
            }
            catch (Exception e) { Log.Write("ERROR pointer refresh: " + e.Message); }
        }

        // Development: moves the camera's centre to a map position.
        public void GoTo(float x, float z, float y = float.NaN)
        {
            if (!Ready()) return;
            var cam = cameras.activeCameraController;
            if (cam == null) return;
            var p = cam.pivot;
            cam.pivot = new Vector3(x, float.IsNaN(y) ? p.y : y, z);
            Log.Write("GOTO " + x + " " + z);
        }

        // Development: where some roads are, to the log.
        public void FindRoads()
        {
            if (!Ready()) return;
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Edge>());
            using (var list = q.ToEntityArray(Allocator.Temp))
            {
                Log.Write("ROADS " + list.Length);
                for (int i = 0; i < list.Length && i < 12; i++)
                {
                    var b = em.GetComponentData<Curve>(list[i]).m_Bezier;
                    Log.Write("ROAD " + PrefabTitle(PrefabOf(list[i])) + " from " + b.a + " to " + b.d);
                }
            }
        }

        // Development: what the reader sees right now, to the log.
        public void DebugHere()
        {
            var im = InputManager.instance;
            Log.Write("HERE ready=" + Ready() + " queued=" + queued + " auto=" + auto + " onMap=" + PointerOnMap() + " mouse=" + (im != null ? im.mousePosition.ToString() : "?") + " overUI=" + (im != null && im.mouseOverUI) + " control=" + (im != null && im.controlOverWorld) + " gamepad=" + (im != null && im.isGamepadControlSchemeActive));
            Log.Write("HERE object=" + lastSpot.hasObject + (lastSpot.hasObject ? " owner=" + lastSpot.obj.m_Owner + " hit=" + lastSpot.obj.m_Hit.m_HitEntity + " pos=" + lastSpot.obj.m_Hit.m_HitPosition : "") + " zone=" + lastSpot.hasZone + (lastSpot.hasZone ? " zoneOwner=" + lastSpot.zone.m_Owner + " block=" + lastSpot.zone.m_Hit.m_HitEntity + " cell=" + lastSpot.zone.m_Hit.m_CellIndex : ""));
            Log.Write("HERE brief: " + Describe(lastSpot, false));
            Log.Write("HERE details: " + Describe(lastSpot, true));
        }

        // ------------------------------------------------------------------ describing

        private string Describe(Spot spot, bool details)
        {
            var parts = new List<string>();
            Entity e = spot.hasObject ? spot.obj.m_Owner : Entity.Null;
            bool ground = e == Entity.Null || em.HasComponent<Game.Common.Terrain>(e) || em.HasComponent<Game.Areas.Terrain>(e);
            // Trees are part of the ground: moving over a forest should not chatter. Details mention them.
            bool tree = !ground && em.Exists(e) && em.HasComponent<Game.Objects.Tree>(e);
            if (tree) ground = true;
            if (!ground && em.Exists(e))
            {
                if (em.HasComponent<Building>(e)) DescribeBuilding(e, parts, details);
                else if (em.HasComponent<Edge>(e)) DescribeRoad(e, parts, details);
                else if (em.HasComponent<Game.Net.Node>(e)) DescribeNode(e, parts, details);
                else if (em.HasComponent<Game.Objects.Tree>(e)) parts.Add("Tree");
                else DescribeOther(e, parts);
            }
            string zone = ZoneAt(spot, details);
            if (parts.Count == 0)
            {
                if (spot.hasObject && IsWater(spot.obj))
                {
                    parts.Add("Water");
                    if (details) parts.Add(string.Format(CultureInfo.InvariantCulture, "{0:F0} meters deep", WaterDepth(spot.obj.m_Hit.m_HitPosition)));
                }
                else if (zone != null) parts.Add(zone);
                else parts.Add(spot.hasObject ? "Empty land" : "Nothing");
            }
            else if (details && zone != null) parts.Add("land: " + zone);
            if (details && tree) parts.Add("trees");
            if (details && spot.hasObject)
            {
                var p = spot.obj.m_Hit.m_HitPosition;
                parts.Add(string.Format(CultureInfo.InvariantCulture, "height {0:F0} meters", p.y));
            }
            return string.Join(", ", parts.FindAll(s => !string.IsNullOrEmpty(s)));
        }

        // ------------------------------------------------------------------ number keys at the cursor
        // Like RimWorld Access's 1 to 7: one topic at a time about the cell under the cursor.
        //   1 the building or road: what it is, level, condition, who lives or works there
        //   2 power   3 water and sewage   4 land and zone   5 the nearest city services

        public string Info(int n)
        {
            if (!Ready() || !queued) return "Nothing under the cursor yet";
            var spot = lastSpot;
            Entity e = spot.hasObject ? spot.obj.m_Owner : Entity.Null;
            // A building's part (a chimney, a lot) stands for the building.
            for (int i = 0; i < 4 && e != Entity.Null && em.HasComponent<Owner>(e) && !em.HasComponent<Building>(e); i++) e = em.GetComponentData<Owner>(e).m_Owner;
            bool building = e != Entity.Null && em.Exists(e) && em.HasComponent<Building>(e);
            switch (n)
            {
                case 1: return InfoWhat(spot, e, building);
                case 2: return InfoPower(e, building);
                case 3: return InfoWater(e, building);
                case 4: return InfoLand(spot);
                case 5: return InfoServices(spot);
            }
            return null;
        }

        /// <summary>A road's traffic flow, 0 to 100 (100 = moving freely), as the game's traffic view.</summary>
        public static int TrafficFlow(Road road)
        {
            var f = NetUtils.GetTrafficFlowSpeed(road);
            return Mathf.RoundToInt((f.x + f.y + f.z + f.w) / 4f * 100f);
        }

        public static string FlowWords(int pct)
        {
            return pct >= 75 ? "flowing freely" : pct >= 50 ? "busy" : pct >= 25 ? "slow" : "jammed";
        }

        private string InfoWhat(Spot spot, Entity e, bool building)
        {
            if (!building && e != Entity.Null && em.Exists(e) && em.HasComponent<Road>(e))
            {
                int pct = TrafficFlow(em.GetComponentData<Road>(e));
                return Describe(spot, false) + ". Traffic " + FlowWords(pct) + ", " + pct + " percent";
            }
            if (!building) return Describe(spot, false);
            var parts = new List<string>();
            DescribeBuilding(e, parts, false);
            var prefab = PrefabOf(e);
            if (prefab != Entity.Null && em.HasComponent<SpawnableBuildingData>(prefab)) parts.Add("level " + em.GetComponentData<SpawnableBuildingData>(prefab).m_Level);
            if (em.HasComponent<BuildingCondition>(e)) parts.Add("condition " + em.GetComponentData<BuildingCondition>(e).m_Condition);
            int households = 0, people = 0, companies = 0, workers = 0, jobs = 0;
            if (em.HasBuffer<Renter>(e))
            {
                var renters = em.GetBuffer<Renter>(e, true);
                for (int i = 0; i < renters.Length; i++)
                {
                    var r = renters[i].m_Renter;
                    if (em.HasBuffer<Game.Citizens.HouseholdCitizen>(r)) { households++; people += em.GetBuffer<Game.Citizens.HouseholdCitizen>(r, true).Length; }
                    else if (em.HasComponent<Game.Companies.WorkProvider>(r))
                    {
                        companies++;
                        jobs += em.GetComponentData<Game.Companies.WorkProvider>(r).m_MaxWorkers;
                        if (em.HasBuffer<Game.Companies.Employee>(r)) workers += em.GetBuffer<Game.Companies.Employee>(r, true).Length;
                    }
                }
            }
            if (em.HasComponent<Game.Companies.WorkProvider>(e))
            {
                jobs += em.GetComponentData<Game.Companies.WorkProvider>(e).m_MaxWorkers;
                if (em.HasBuffer<Game.Companies.Employee>(e)) workers += em.GetBuffer<Game.Companies.Employee>(e, true).Length;
            }
            if (households > 0) parts.Add(people + (people == 1 ? " resident in " : " residents in ") + households + (households == 1 ? " household" : " households"));
            if (companies > 0) parts.Add(companies == 1 ? "1 business" : companies + " businesses");
            if (jobs > 0) parts.Add(workers + " of " + jobs + " workers");
            if (households == 0 && companies == 0 && prefab != Entity.Null && em.HasComponent<SpawnableBuildingData>(prefab) && !em.HasComponent<Game.Objects.UnderConstruction>(e)) parts.Add("empty, nobody has moved in");
            return string.Join(", ", parts.FindAll(s => !string.IsNullOrEmpty(s)));
        }

        private string InfoPower(Entity e, bool building)
        {
            var parts = new List<string>();
            if (building)
            {
                string name = NameOf(e) ?? PrefabTitle(PrefabOf(e));
                if (em.HasComponent<Game.Buildings.ElectricityProducer>(e))
                {
                    var p = em.GetComponentData<Game.Buildings.ElectricityProducer>(e);
                    parts.Add(name + " makes power: " + Kw(p.m_LastProduction) + " now, up to " + Kw(p.m_Capacity));
                }
                if (em.HasComponent<ElectricityConsumer>(e))
                {
                    var ec = em.GetComponentData<ElectricityConsumer>(e);
                    if (ec.m_WantedConsumption <= 0) parts.Add(name + " uses no power right now");
                    else if (!ec.electricityConnected)
                    {
                        var els = world.GetExistingSystemManaged<Game.Simulation.ElectricityStatisticsSystem>();
                        if (els == null || els.production <= 0) parts.Add(name + " is not connected to power: there is no power plant yet. Build one beside a road joined to this one");
                        else parts.Add(name + " is not connected to power. Buildings get power through the road in front of them; check this road is joined to the roads of a power plant");
                    }
                    else if (ec.m_FulfilledConsumption >= ec.m_WantedConsumption) parts.Add(name + " is powered, " + KwPair(ec.m_FulfilledConsumption, ec.m_WantedConsumption));
                    else if (ec.m_FulfilledConsumption <= 0) parts.Add(name + " has no power, gets 0 of " + Kw(ec.m_WantedConsumption) + ": the city makes too little");
                    else parts.Add(name + " has low power, " + KwPair(ec.m_FulfilledConsumption, ec.m_WantedConsumption));
                }
                if (parts.Count == 0) parts.Add(name + " uses no power");
            }
            else parts.Add(e != Entity.Null && em.HasComponent<Edge>(e) ? "Roads carry power to the buildings along them" : "Nothing here uses power");
            parts.Add(CityPower());
            return string.Join(". ", parts);
        }

        private string CityPower()
        {
            var el = world.GetExistingSystemManaged<Game.Simulation.ElectricityStatisticsSystem>();
            if (el == null) return "";
            if (el.production <= 0) return "City: no power plant yet";
            string state = el.consumption <= 0 ? "nothing uses it yet" : el.fulfilledConsumption >= el.consumption ? "enough" : "not enough";
            return "City: makes " + Kw(el.production) + ", uses " + Kw(el.consumption) + ", " + state;
        }

        private string InfoWater(Entity e, bool building)
        {
            var parts = new List<string>();
            if (building)
            {
                string name = NameOf(e) ?? PrefabTitle(PrefabOf(e));
                if (em.HasComponent<Game.Buildings.WaterPumpingStation>(e))
                {
                    var w = em.GetComponentData<Game.Buildings.WaterPumpingStation>(e);
                    parts.Add(name + " pumps " + w.m_LastProduction + " of " + w.m_Capacity + " cubic meters a month");
                }
                if (em.HasComponent<Game.Buildings.SewageOutlet>(e))
                {
                    var s = em.GetComponentData<Game.Buildings.SewageOutlet>(e);
                    parts.Add(name + " handles " + s.m_LastProcessed + " of " + s.m_Capacity + " cubic meters of sewage a month");
                }
                if (em.HasComponent<WaterConsumer>(e))
                {
                    var wc = em.GetComponentData<WaterConsumer>(e);
                    if (wc.m_WantedConsumption <= 0) parts.Add(name + " uses no water right now");
                    else
                    {
                        if (!wc.waterConnected) parts.Add(name + " has no water connection");
                        else parts.Add(name + (wc.m_FulfilledFresh >= wc.m_WantedConsumption ? " has water" : " is short of water") + ", " + wc.m_FulfilledFresh + " of " + wc.m_WantedConsumption);
                        if (!wc.sewageConnected) parts.Add("no sewage connection");
                        else parts.Add(wc.m_FulfilledSewage >= wc.m_WantedConsumption ? "sewage taken away" : "sewage backing up");
                    }
                }
                if (parts.Count == 0) parts.Add(name + " uses no water");
            }
            else parts.Add(e != Entity.Null && em.HasComponent<Edge>(e) ? "Roads carry water and sewage pipes" : "Nothing here uses water");
            var wa = world.GetExistingSystemManaged<Game.Simulation.WaterStatisticsSystem>();
            if (wa != null)
            {
                if (wa.freshCapacity <= 0) parts.Add("City: no water supply yet");
                else parts.Add("City water: " + wa.freshConsumption + " used of " + wa.freshCapacity + (wa.fulfilledFreshConsumption >= wa.freshConsumption ? ", enough" : ", not enough"));
                if (wa.sewageCapacity <= 0) parts.Add("no sewage treatment yet");
                else parts.Add("sewage: " + wa.sewageConsumption + " of " + wa.sewageCapacity + (wa.fulfilledSewageConsumption >= wa.sewageConsumption ? ", enough" : ", not enough"));
            }
            return string.Join(". ", parts);
        }

        /// <summary>Whether the map tile at a spot is the city's: true, false, or null if not known.</summary>
        public bool? OwnsLand(Vector2 at)
        {
            if (!Ready()) return null;
            try
            {
                var q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Areas.MapTile>(), ComponentType.ReadOnly<Game.Areas.Node>());
                using (var tiles = q.ToEntityArray(Allocator.Temp))
                    foreach (var t in tiles)
                    {
                        var nodes = em.GetBuffer<Game.Areas.Node>(t, true);
                        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
                        for (int i = 0; i < nodes.Length; i++)
                        {
                            var p = nodes[i].m_Position;
                            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
                        }
                        if (at.x >= minX && at.x <= maxX && at.y >= minZ && at.y <= maxZ) return !em.HasComponent<Native>(t);
                    }
            }
            catch { }
            return null;
        }

        private string InfoLand(Spot spot)
        {
            var parts = new List<string>();
            var c = MapCursor.Instance;
            if (c != null)
            {
                var own = OwnsLand(c.Position);
                if (own == true) parts.Add("Your land");
                else if (own == false) parts.Add("Not your land yet: buy this map tile with M, the Map Tiles tool");
            }
            string zone = ZoneAt(spot, true);
            parts.Add(zone != null ? "Zone: " + zone : "Not a zoning cell: zoning goes on the cells along roads");
            if (spot.hasObject)
            {
                var p = spot.obj.m_Hit.m_HitPosition;
                float depth = WaterDepth(p);
                if (depth > 0.3f) parts.Add(string.Format(CultureInfo.InvariantCulture, "water {0:F0} meters deep", depth));
                parts.Add(string.Format(CultureInfo.InvariantCulture, "height {0:F0} meters", p.y));
            }
            return string.Join(". ", parts);
        }

        // The nearest building of each city service, with how far and which way.
        private string InfoServices(Spot spot)
        {
            var c = MapCursor.Instance != null ? MapCursor.Instance.Position : Vector2.zero;
            var best = new Dictionary<string, KeyValuePair<float, string>>();
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
            });
            using (var list = q.ToEntityArray(Allocator.Temp))
            {
                foreach (var b in list)
                {
                    var prefab = em.GetComponentData<PrefabRef>(b).m_Prefab;
                    if (!em.HasComponent<ServiceObjectData>(prefab)) continue;
                    var service = em.GetComponentData<ServiceObjectData>(prefab).m_Service;
                    string sname = PrefabTitle(service) ?? "Service";
                    try { var sn = prefabs.GetPrefabName(service); sname = Text.Translate("Services.NAME[" + sn + "]") ?? sname; } catch { }
                    var p3 = em.GetComponentData<Game.Objects.Transform>(b).m_Position;
                    float d = Vector2.Distance(c, new Vector2(p3.x, p3.z));
                    if (best.TryGetValue(sname, out var cur) && cur.Key <= d) continue;
                    string where = d < 8f ? "here" : Mathf.RoundToInt(d) + " meters " + Text.Compass(p3.x - c.x, p3.z - c.y);
                    best[sname] = new KeyValuePair<float, string>(d, sname + ": " + (NameOf(b) ?? PrefabTitle(prefab)) + ", " + where);
                }
            }
            if (best.Count == 0) return "No city services yet";
            var all = new List<KeyValuePair<float, string>>(best.Values);
            all.Sort((a, b) => a.Key.CompareTo(b.Key));
            return "Nearest services. " + string.Join(". ", all.ConvertAll(v => v.Value));
        }

        // ------------------------------------------------------------------ problems, for the fix menu

        public struct Problem
        {
            public string key;          // the game's notification name, or the mod's own
            public string title;
            public string description;
        }

        /// <summary>The building under the cursor (a part of one counts as the building), or Null.</summary>
        public Entity CursorBuilding()
        {
            var c = MapCursor.Instance;
            if (!Ready() || c == null || !lastSpotFromCursor || lastSpotAt != c.Position || !lastSpot.hasObject) return Entity.Null;
            var e = lastSpot.obj.m_Owner;
            for (int i = 0; i < 4 && e != Entity.Null && em.Exists(e) && em.HasComponent<Owner>(e) && !em.HasComponent<Building>(e); i++) e = em.GetComponentData<Owner>(e).m_Owner;
            return e != Entity.Null && em.Exists(e) && em.HasComponent<Building>(e) ? e : Entity.Null;
        }

        /// <summary>The road under the cursor, said with its traffic, or null when there is none.</summary>
        public string CursorRoad()
        {
            var c = MapCursor.Instance;
            if (!Ready() || c == null || !lastSpotFromCursor || lastSpotAt != c.Position || !lastSpot.hasObject) return null;
            var e = lastSpot.obj.m_Owner;
            // A road's end or a junction: the road piece joined to it.
            if (e != Entity.Null && em.Exists(e) && em.HasBuffer<Game.Net.ConnectedEdge>(e) && !em.HasComponent<Game.Net.Edge>(e))
            {
                var ce = em.GetBuffer<Game.Net.ConnectedEdge>(e, true);
                e = ce.Length > 0 ? ce[0].m_Edge : Entity.Null;
            }
            if (e == Entity.Null || !em.Exists(e) || !em.HasComponent<Road>(e) || !em.HasComponent<Game.Net.Edge>(e)) return null;
            int pct = TrafficFlow(em.GetComponentData<Road>(e));
            return (StreetOf(e) ?? "road") + ", traffic " + FlowWords(pct);
        }

        /// <summary>The type of a building ("Windmill", "EU Low Density Housing").</summary>
        public string TypeName(Entity e) => Ready() && em.Exists(e) ? PrefabTitle(PrefabOf(e)) : null;

        /// <summary>The road piece under the cursor (a road end counts as its road), or Null.</summary>
        public Entity CursorRoadEdge()
        {
            var c = MapCursor.Instance;
            if (!Ready() || c == null || !lastSpotFromCursor || lastSpotAt != c.Position || !lastSpot.hasObject) return Entity.Null;
            var e = lastSpot.obj.m_Owner;
            if (e != Entity.Null && em.Exists(e) && em.HasBuffer<Game.Net.ConnectedEdge>(e) && !em.HasComponent<Game.Net.Edge>(e))
            {
                var ce = em.GetBuffer<Game.Net.ConnectedEdge>(e, true);
                e = ce.Length > 0 ? ce[0].m_Edge : Entity.Null;
            }
            return e != Entity.Null && em.Exists(e) && em.HasComponent<Game.Net.Edge>(e) ? e : Entity.Null;
        }

        public string BuildingName(Entity e) => Ready() && em.Exists(e) ? (NameOf(e) ?? PrefabTitle(PrefabOf(e)) ?? "Building") : "Building";

        /// <summary>Everything wrong with a building: the game's warning icons and its utilities.</summary>
        public List<Problem> BuildingProblems(Entity e)
        {
            var list = new List<Problem>();
            if (!Ready() || !em.Exists(e)) return list;
            void Add(string key, string title, string desc)
            {
                if (list.Exists(p => p.key == key)) return;
                list.Add(new Problem
                {
                    key = key,
                    title = Text.Translate("Notifications.TITLE[" + key + "]") ?? title ?? Text.Humanize(key),
                    description = Text.Translate("Notifications.DESCRIPTION[" + key + "]") ?? desc ?? "",
                });
            }
            if (em.HasBuffer<Game.Notifications.IconElement>(e))
            {
                var icons = em.GetBuffer<Game.Notifications.IconElement>(e, true);
                for (int i = 0; i < icons.Length; i++)
                {
                    var icon = icons[i].m_Icon;
                    if (!em.Exists(icon) || !em.HasComponent<PrefabRef>(icon)) continue;
                    if (em.HasComponent<Game.Notifications.Icon>(icon) && em.GetComponentData<Game.Notifications.Icon>(icon).m_Priority < Game.Notifications.IconPriority.Problem) continue;
                    string name = null;
                    try { name = prefabs.GetPrefabName(em.GetComponentData<PrefabRef>(icon).m_Prefab); } catch { }
                    if (!string.IsNullOrEmpty(name)) Add(name, null, null);
                }
            }
            if (em.HasComponent<ElectricityConsumer>(e))
            {
                var ec = em.GetComponentData<ElectricityConsumer>(e);
                if (ec.m_WantedConsumption > 0 && !ec.electricityConnected) Add("NoPowerConnection", "Not connected to power", "Buildings get power through the road in front of them. This road is not joined to the roads of a power plant, or there is no power plant yet.");
                else if (ec.m_WantedConsumption > 0 && ec.m_FulfilledConsumption < ec.m_WantedConsumption) Add("Electricity Notification", "Not enough electricity", "The city makes less power than it uses.");
            }
            if (em.HasComponent<WaterConsumer>(e))
            {
                var wc = em.GetComponentData<WaterConsumer>(e);
                if (wc.m_WantedConsumption > 0)
                {
                    if (!wc.waterConnected) Add("NoWaterConnection", "Not connected to water", "Water reaches buildings through the pipes in the roads. This road is not joined to the roads of a water pump.");
                    else if (wc.m_FulfilledFresh < wc.m_WantedConsumption) Add("Water Notification", "Not enough water", "The city pumps less water than it uses.");
                    if (!wc.sewageConnected) Add("NoSewageConnection", "Not connected to sewage", "Sewage leaves buildings through the pipes in the roads. This road is not joined to the roads of a sewage outlet or treatment plant.");
                    else if (wc.m_FulfilledSewage < wc.m_WantedConsumption) Add("Sewage Notification", "Backed up sewer", "The city handles less sewage than it makes.");
                }
            }
            if (em.HasComponent<Abandoned>(e)) Add("Abandoned", "Abandoned", null);
            if (em.HasComponent<Destroyed>(e)) Add("Destroyed", "Destroyed", null);
            if (em.HasComponent<Condemned>(e)) Add("Condemned", "Condemned", null);
            if (em.HasComponent<Game.Events.OnFire>(e)) Add("Fire Notification", "On fire", null);
            return list;
        }

        /// <summary>The street name of a road piece ("Ashbourne Street"), or its road type.</summary>
        public string StreetOf(Entity edge)
        {
            if (!Ready() || !em.Exists(edge)) return null;
            if (em.HasComponent<Aggregated>(edge))
            {
                var agg = em.GetComponentData<Aggregated>(edge).m_Aggregate;
                string n = agg != Entity.Null && em.Exists(agg) ? NameOf(agg) : null;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            return PrefabTitle(PrefabOf(edge));
        }

        /// <summary>What a building or road is, as moving onto it would say (for the scanner).</summary>
        public string DescribeEntity(Entity e)
        {
            if (!Ready() || !em.Exists(e)) return null;
            var parts = new List<string>();
            if (em.HasComponent<Building>(e)) DescribeBuilding(e, parts, false);
            else if (em.HasComponent<Edge>(e)) DescribeRoad(e, parts, false);
            else DescribeOther(e, parts);
            return string.Join(", ", parts.FindAll(s => !string.IsNullOrEmpty(s)));
        }

        // Water depth at a spot, from the game's water simulation (0 on dry land).
        private float WaterDepth(Unity.Mathematics.float3 pos)
        {
            try
            {
                if (waterSystem == null) waterSystem = world.GetExistingSystemManaged<Game.Simulation.WaterSystem>();
                if (waterSystem == null) return 0f;
                var data = waterSystem.GetSurfaceData(out var deps);
                deps.Complete();
                return Game.Simulation.WaterUtils.SampleDepth(ref data, pos);
            }
            catch { return 0f; }
        }

        private bool IsWater(RaycastResult r)
        {
            return WaterDepth(r.m_Hit.m_HitPosition) > 0.3f;
        }

        private void DescribeBuilding(Entity e, List<string> parts, bool details)
        {
            Entity prefab = PrefabOf(e);
            string name = NameOf(e);
            string type = PrefabTitle(prefab);
            string zoneName = null;
            int level = 0;
            if (prefab != Entity.Null && em.HasComponent<SpawnableBuildingData>(prefab))
            {
                var sb = em.GetComponentData<SpawnableBuildingData>(prefab);
                zoneName = PrefabTitle(sb.m_ZonePrefab);
                level = sb.m_Level;
            }
            parts.Add(name);
            if (zoneName != null) parts.Add(zoneName);
            else if (type != null && type != name) parts.Add(type);
            if (details && level > 0) parts.Add("level " + level);

            // Problems are always said; the full status only with details.
            if (em.HasComponent<Game.Objects.UnderConstruction>(e)) parts.Add("under construction");
            if (em.HasComponent<Abandoned>(e)) parts.Add("abandoned");
            if (em.HasComponent<Condemned>(e)) parts.Add("condemned");
            if (em.HasComponent<Destroyed>(e)) parts.Add("destroyed");
            if (em.HasComponent<Game.Events.OnFire>(e)) parts.Add("on fire");

            // Utilities: what is not connected is said together ("no power, water or sewage
            // connection"), then what is connected but short.
            var unconnected = new List<string>();
            var utility = new List<string>();
            if (em.HasComponent<ElectricityConsumer>(e))
            {
                var ec = em.GetComponentData<ElectricityConsumer>(e);
                if (ec.m_WantedConsumption > 0)
                {
                    if (!ec.electricityConnected) unconnected.Add("power");
                    else if (ec.m_FulfilledConsumption <= 0) utility.Add("no power");
                    else if (ec.m_FulfilledConsumption < ec.m_WantedConsumption) utility.Add("low power");
                    else if (details) utility.Add("powered");
                    if (details) utility.Add("electricity " + KwPair(ec.m_FulfilledConsumption, ec.m_WantedConsumption));
                }
            }
            else if (details) utility.Add("uses no electricity");
            if (em.HasComponent<WaterConsumer>(e))
            {
                var wc = em.GetComponentData<WaterConsumer>(e);
                if (wc.m_WantedConsumption > 0)
                {
                    if (!wc.waterConnected) unconnected.Add("water");
                    else if (wc.m_FulfilledFresh <= 0) utility.Add("no water");
                    else if (wc.m_FulfilledFresh < wc.m_WantedConsumption) utility.Add("low water");
                    else if (details) utility.Add("water supplied");
                    if (!wc.sewageConnected) unconnected.Add("sewage");
                    else if (wc.m_FulfilledSewage < wc.m_WantedConsumption) utility.Add("sewage backing up");
                    else if (details) utility.Add("sewage handled");
                }
            }
            if (unconnected.Count > 0) parts.Add("no " + JoinOr(unconnected) + " connection");
            parts.AddRange(utility);
            // The game's own problem icons over the building ("Garbage piling up", "No customers"),
            // other than the power and water ones said above.
            foreach (var t in ProblemIcons(e, true)) if (!parts.Contains(t)) parts.Add(t);
            if (details)
            {
                if (em.HasComponent<BuildingCondition>(e))
                {
                    int c = em.GetComponentData<BuildingCondition>(e).m_Condition;
                    parts.Add("condition " + c);
                }
                if (em.HasBuffer<Renter>(e))
                {
                    int n = em.GetBuffer<Renter>(e, true).Length;
                    parts.Add(n == 1 ? "1 renter" : n + " renters");
                }
            }
        }

        /// <summary>The titles of the game's problem icons over a building (priority Problem and up).</summary>
        public List<string> ProblemIcons(Entity e, bool skipUtilities)
        {
            var list = new List<string>();
            if (!em.HasBuffer<Game.Notifications.IconElement>(e)) return list;
            var icons = em.GetBuffer<Game.Notifications.IconElement>(e, true);
            for (int i = 0; i < icons.Length; i++)
            {
                var icon = icons[i].m_Icon;
                if (!em.Exists(icon) || !em.HasComponent<PrefabRef>(icon)) continue;
                if (em.HasComponent<Game.Notifications.Icon>(icon) && em.GetComponentData<Game.Notifications.Icon>(icon).m_Priority < Game.Notifications.IconPriority.Problem) continue;
                string name = null;
                try { name = prefabs.GetPrefabName(em.GetComponentData<PrefabRef>(icon).m_Prefab); } catch { }
                if (string.IsNullOrEmpty(name)) continue;
                if (skipUtilities && System.Text.RegularExpressions.Regex.IsMatch(name, "Electric|Power|Water|Sewage", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                string title = Text.Translate("Notifications.TITLE[" + name + "]") ?? Text.Humanize(name);
                if (!list.Contains(title)) list.Add(title);
            }
            return list;
        }

        // "power", "power or water", "power, water or sewage".
        private static string JoinOr(List<string> items)
        {
            if (items.Count == 1) return items[0];
            return string.Join(", ", items.GetRange(0, items.Count - 1)) + " or " + items[items.Count - 1];
        }

        // "0 of 0.6 kilowatts": the unit once, unless the two numbers need different units.
        private static string KwPair(int got, int wanted)
        {
            string a = Kw(got), b = Kw(wanted);
            string unitA = a.Substring(a.IndexOf(' ') + 1), unitB = b.Substring(b.IndexOf(' ') + 1);
            if (unitA == unitB) a = a.Substring(0, a.IndexOf(' '));
            return a + " of " + b;
        }

        private static string Kw(int value)
        {
            // Stored in tenths of a kilowatt, shown like the game: kilowatts, megawatts from 1000 kW.
            if (Math.Abs(value) >= 10000) return (value / 10000f).ToString("0.##", CultureInfo.InvariantCulture) + " megawatts";
            return (value / 10f).ToString("0.#", CultureInfo.InvariantCulture) + " kilowatts";
        }

        private void DescribeRoad(Entity e, List<string> parts, bool details)
        {
            Entity prefab = PrefabOf(e);
            string type = PrefabTitle(prefab);
            string street = null;
            if (em.HasComponent<Aggregated>(e))
            {
                var agg = em.GetComponentData<Aggregated>(e).m_Aggregate;
                if (agg != Entity.Null && em.Exists(agg)) street = NameOf(agg);
            }
            if (!string.IsNullOrEmpty(street) && street != type) parts.Add(street);
            parts.Add(type ?? "Road");
            if (em.HasComponent<Game.Objects.UnderConstruction>(e)) parts.Add("under construction");
        }

        private void DescribeNode(Entity e, List<string> parts, bool details)
        {
            var streets = new List<string>();
            if (em.HasBuffer<ConnectedEdge>(e))
            {
                var edges = em.GetBuffer<ConnectedEdge>(e, true);
                for (int i = 0; i < edges.Length; i++)
                {
                    var edge = edges[i].m_Edge;
                    string s = null;
                    if (em.HasComponent<Aggregated>(edge)) s = NameOf(em.GetComponentData<Aggregated>(edge).m_Aggregate);
                    if (string.IsNullOrEmpty(s)) s = PrefabTitle(PrefabOf(edge));
                    if (!string.IsNullOrEmpty(s) && !streets.Contains(s)) streets.Add(s);
                }
            }
            int edgeCount = em.HasBuffer<ConnectedEdge>(e) ? em.GetBuffer<ConnectedEdge>(e, true).Length : 0;
            if (streets.Count >= 2) parts.Add("Intersection of " + string.Join(" and ", streets));
            else if (streets.Count == 1 && edgeCount >= 2)
            {
                // Two pieces of the same street join here: that is just the street.
                DescribeRoad(em.GetBuffer<ConnectedEdge>(e, true)[0].m_Edge, parts, details);
            }
            else if (streets.Count == 1) parts.Add(streets[0] + ", end");
            else parts.Add(PrefabTitle(PrefabOf(e)) ?? "Road node");
        }

        private void DescribeOther(Entity e, List<string> parts)
        {
            string t = PrefabTitle(PrefabOf(e));
            string n = NameOf(e);
            if (!string.IsNullOrEmpty(n) && n != t) parts.Add(n);
            if (!string.IsNullOrEmpty(t)) parts.Add(t);
        }

        // The zone of the cell under the pointer: "low density residential zone, empty".
        private string ZoneAt(Spot spot, bool details)
        {
            if (!spot.hasZone) return null;
            Entity blockEntity = spot.zone.m_Owner;
            if (!em.Exists(blockEntity) || !em.HasComponent<Block>(blockEntity)) blockEntity = spot.zone.m_Hit.m_HitEntity;
            if (!em.Exists(blockEntity) || !em.HasComponent<Block>(blockEntity) || !em.HasBuffer<Cell>(blockEntity)) return null;
            var block = em.GetComponentData<Block>(blockEntity);
            var cells = em.GetBuffer<Cell>(blockEntity, true);
            var idx = spot.zone.m_Hit.m_CellIndex;
            int i = idx.y * block.m_Size.x + idx.x;
            if (i < 0 || i >= cells.Length) return null;
            var cell = cells[i];
            if ((cell.m_State & CellFlags.Visible) == 0) return null;
            string state = (cell.m_State & CellFlags.Occupied) != 0 ? "built" : (cell.m_State & CellFlags.Blocked) != 0 ? "blocked" : "empty";
            if (cell.m_Zone.Equals(ZoneType.None)) return state == "empty" ? "Empty land, zonable" : "Zonable land, " + state;
            Entity zonePrefab = zoneSystem != null ? zoneSystem.GetPrefab(cell.m_Zone) : Entity.Null;
            string zoneName = PrefabTitle(zonePrefab) ?? "zoned";
            return zoneName + " zone, " + state;
        }

        // The whole city's electricity, water and sewage: what is produced against what is needed.
        private string CitySummary()
        {
            var parts = new List<string>();
            var el = world.GetExistingSystemManaged<Game.Simulation.ElectricityStatisticsSystem>();
            if (el != null)
            {
                string state = el.consumption <= 0 ? "no demand yet" : el.fulfilledConsumption >= el.consumption ? "enough" : "not enough";
                parts.Add("Electricity " + state + ": production " + Kw(el.production) + ", demand " + Kw(el.consumption) + ", supplied " + Kw(el.fulfilledConsumption));
                if (el.batteryCapacity > 0) parts.Add("batteries " + (100L * el.batteryCharge / el.batteryCapacity) + " percent");
            }
            var wa = world.GetExistingSystemManaged<Game.Simulation.WaterStatisticsSystem>();
            if (wa != null)
            {
                string ws = wa.freshConsumption <= 0 ? "no demand yet" : wa.fulfilledFreshConsumption >= wa.freshConsumption ? "enough" : "not enough";
                parts.Add("Water " + ws + ": capacity " + wa.freshCapacity + ", demand " + wa.freshConsumption + " cubic meters a month");
                string ss = wa.sewageConsumption <= 0 ? "no demand yet" : wa.fulfilledSewageConsumption >= wa.sewageConsumption ? "enough" : "not enough";
                parts.Add("Sewage " + ss + ": capacity " + wa.sewageCapacity + ", demand " + wa.sewageConsumption);
            }
            return parts.Count > 0 ? string.Join(". ", parts) : "No city data yet";
        }

        // ------------------------------------------------------------------ names

        private Entity PrefabOf(Entity e)
        {
            return e != Entity.Null && em.HasComponent<PrefabRef>(e) ? em.GetComponentData<PrefabRef>(e).m_Prefab : Entity.Null;
        }

        private readonly Dictionary<Entity, string> prefabTitles = new Dictionary<Entity, string>();

        // The game's display name of a prefab ("Two-Lane Road", "Low Density Residential").
        private string PrefabTitle(Entity prefab)
        {
            if (prefab == Entity.Null) return null;
            if (prefabTitles.TryGetValue(prefab, out var cached)) return cached;
            string title = null;
            try
            {
                string name = prefabs.GetPrefabName(prefab);
                if (!string.IsNullOrEmpty(name))
                {
                    title = Translate("Assets.NAME[" + name + "]");
                    if (title == null && prefabs.TryGetPrefab<ZonePrefab>(prefab, out _)) title = Translate("Zones.NAME[" + name + "]");
                    if (title == null) title = Humanize(name);
                }
            }
            catch { }
            prefabTitles[prefab] = title;
            return title;
        }

        private static string Translate(string id)
        {
            var lm = GameManager.instance?.localizationManager;
            if (lm == null || id == null) return null;
            return lm.activeDictionary.TryGetValue(id, out var value) && !string.IsNullOrEmpty(value) ? value : null;
        }

        private static string Humanize(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '_' || c == '-') { sb.Append(' '); continue; }
                if (i > 0 && char.IsUpper(c) && char.IsLower(s[i - 1])) sb.Append(' ');
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        private static readonly FieldInfo NameType = typeof(NameSystem.Name).GetField("m_NameType", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo NameId = typeof(NameSystem.Name).GetField("m_NameID", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo NameArgs = typeof(NameSystem.Name).GetField("m_NameArgs", BindingFlags.NonPublic | BindingFlags.Instance);

        public string EntityName(Entity e) => Ready() ? NameOf(e) : null;

        // The name the game shows for an entity, as text.
        private string NameOf(Entity e)
        {
            if (e == Entity.Null) return null;
            try
            {
                object n = names.GetName(e);
                var type = (NameSystem.NameType)NameType.GetValue(n);
                string id = (string)NameId.GetValue(n);
                if (type == NameSystem.NameType.Custom) return id;
                string text = Translate(id) ?? id;
                if (type == NameSystem.NameType.Formatted)
                {
                    var args = (string[])NameArgs.GetValue(n);
                    if (args != null)
                        for (int i = 0; i + 1 < args.Length; i += 2)
                            text = text.Replace("{" + args[i] + "}", Translate(args[i + 1]) ?? args[i + 1]);
                }
                if (text != null && text.StartsWith("Assets.", StringComparison.Ordinal)) return null;
                return text;
            }
            catch
            {
                return null;
            }
        }
    }
}
