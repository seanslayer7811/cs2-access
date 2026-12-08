using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Buildings;
using Game.Prefabs;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CS2Access
{
    /// <summary>
    /// The City helper (H on the map, or Enter on a road): every city system with how it is doing, and
    /// what can be built for it, built for you in a good place. Roads already carry water, sewage and
    /// power, so the helper is about the buildings that make them and the services.
    /// Up and Down move (they stop at the ends), Enter chooses, Escape goes back and closes.
    /// </summary>
    internal class HelperMenu
    {
        private class Option { public string label; public Func<string> make; public Action run; }

        private class Sys
        {
            public string name;
            public Func<Entity, bool> isBuilding;           // the building prefabs of this system
            public Func<Entity, MapCursor.PlaceWhere> where;
            public string[] problemKey;                    // parts of the game's warning names for it
            public Func<string> state;                     // "enough, makes 12 megawatts, uses 1"
            public Func<bool> needed;
            public Func<Entity, string> about;             // "makes 2 megawatts"
        }

        private readonly MapCursor cursor;
        private readonly List<Option> options = new List<Option>();
        private int index;
        private bool inSystem;
        public bool IsOpen { get; private set; }
        private List<Sys> systems;
        private List<List<string>> problems;
        // Systems the helper built for lately: their warnings take a while to clear, so they are not
        // "missing" again straight away (3 minutes).
        private static readonly Dictionary<string, float> recentlyBuilt = new Dictionary<string, float>();
        // (Not when none of them stands any more: it was bulldozed.)
        private bool Recent(Sys s) => recentlyBuilt.TryGetValue(s.name, out var t) && UnityEngine.Time.realtimeSinceStartup - t < 180f && BuildingCount(s.isBuilding) > 0;
        private void Build(Sys sys, BuildMenu.Asset a)
        {
            string name = sys.name;
            cursor.AutoPlace(a.entity, a.title, sys.where(a.entity), ok => { if (ok) recentlyBuilt[name] = UnityEngine.Time.realtimeSinceStartup; }, sys.isBuilding);
        }

        public HelperMenu(MapCursor cursor) { this.cursor = cursor; }

        private EntityManager EM => cursor.EM;
        private World World => cursor.EM.World;

        // ------------------------------------------------------------------ the systems

        private void MakeSystems()
        {
            var em = EM;
            var el = World.GetExistingSystemManaged<ElectricityStatisticsSystem>();
            var wa = World.GetExistingSystemManaged<WaterStatisticsSystem>();
            string Kw(int v) => Math.Abs(v) >= 10000 ? (v / 10000f).ToString("0.#", CultureInfo.InvariantCulture) + " megawatts" : (v / 10f).ToString("0.#", CultureInfo.InvariantCulture) + " kilowatts";
            int Count(string[] parts) => Problems().FindAll(keys => keys.Exists(k => Array.Exists(parts, p => k.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0))).Count;
            MapCursor.PlaceWhere ShoreIf(Entity p, MapCursor.PlaceWhere otherwise)
            {
                if (em.HasComponent<PlaceableObjectData>(p) && (em.GetComponentData<PlaceableObjectData>(p).m_Flags & Game.Objects.PlacementFlags.Shoreline) != 0) return MapCursor.PlaceWhere.Shore;
                if (em.HasComponent<WaterPumpingStationData>(p) && (em.GetComponentData<WaterPumpingStationData>(p).m_Types & AllowedWaterTypes.SurfaceWater) != 0) return MapCursor.PlaceWhere.Shore;
                return otherwise;
            }
            int Have(int i) => BuildingCount(systems[i].isBuilding);
            systems = new List<Sys>
            {
                new Sys
                {
                    name = "Electricity",
                    isBuilding = p => (em.HasComponent<PowerPlantData>(p) || em.HasComponent<WindPoweredData>(p)) && !em.HasComponent<EmergencyGeneratorData>(p),
                    where = p => MapCursor.PlaceWhere.Industrial,
                    state = () => Have(0) == 0 ? "no power plant yet" : el == null || el.production <= 0 ? Have(0) + " built, not running yet" : (el.fulfilledConsumption >= el.consumption ? "enough" : "not enough") + ", makes " + Kw(el.production) + ", uses " + Kw(el.consumption),
                    needed = () => Have(0) == 0 || el != null && el.production > 0 && el.fulfilledConsumption < el.consumption,
                    about = p => em.HasComponent<PowerPlantData>(p) && em.GetComponentData<PowerPlantData>(p).m_ElectricityProduction > 0 ? "makes " + Kw(em.GetComponentData<PowerPlantData>(p).m_ElectricityProduction) : em.HasComponent<WindPoweredData>(p) ? "wind, up to " + Kw(em.GetComponentData<WindPoweredData>(p).m_Production) : null,
                },
                new Sys
                {
                    name = "Water",
                    isBuilding = p => em.HasComponent<WaterPumpingStationData>(p),
                    where = p => ShoreIf(p, MapCursor.PlaceWhere.Clean),
                    state = () => Have(1) == 0 ? "no water supply yet" : wa == null || wa.freshCapacity <= 0 ? Have(1) + " built, not running yet" : (wa.fulfilledFreshConsumption >= wa.freshConsumption ? "enough" : "not enough") + ", " + wa.freshConsumption.ToString("N0", CultureInfo.InvariantCulture) + " used of " + wa.freshCapacity.ToString("N0", CultureInfo.InvariantCulture),
                    needed = () => Have(1) == 0 || wa != null && wa.freshCapacity > 0 && wa.fulfilledFreshConsumption < wa.freshConsumption,
                    about = p => { var d = em.GetComponentData<WaterPumpingStationData>(p); return ((d.m_Types & AllowedWaterTypes.SurfaceWater) != 0 ? "at a shore" : "from groundwater") + ", pumps " + d.m_Capacity.ToString("N0", CultureInfo.InvariantCulture) + " a month"; },
                },
                new Sys
                {
                    name = "Sewage",
                    isBuilding = p => em.HasComponent<SewageOutletData>(p),
                    where = p => ShoreIf(p, MapCursor.PlaceWhere.Industrial),
                    state = () => Have(2) == 0 ? "nothing handles sewage yet" : wa == null || wa.sewageCapacity <= 0 ? Have(2) + " built, not running yet" : (wa.fulfilledSewageConsumption >= wa.sewageConsumption ? "enough" : "not enough") + ", " + wa.sewageConsumption.ToString("N0", CultureInfo.InvariantCulture) + " of " + wa.sewageCapacity.ToString("N0", CultureInfo.InvariantCulture),
                    needed = () => Have(2) == 0 || wa != null && wa.sewageCapacity > 0 && wa.fulfilledSewageConsumption < wa.sewageConsumption,
                    about = p => (ShoreIf(p, MapCursor.PlaceWhere.AwayFromHomes) == MapCursor.PlaceWhere.Shore ? "at a shore" : "anywhere beside a road") + ", handles " + em.GetComponentData<SewageOutletData>(p).m_Capacity.ToString("N0", CultureInfo.InvariantCulture) + " a month",
                },
                Service("Garbage", p => em.HasComponent<GarbageFacilityData>(p) && !em.GetComponentData<GarbageFacilityData>(p).m_IndustrialWasteOnly, MapCursor.PlaceWhere.Industrial, new[] { "Garbage" }, "garbage piling up",
                    p => "holds " + em.GetComponentData<GarbageFacilityData>(p).m_GarbageCapacity.ToString("N0", CultureInfo.InvariantCulture)),
                Service("Healthcare", p => em.HasComponent<HospitalData>(p), MapCursor.PlaceWhere.NearHomes, new[] { "Ambulance", "Hospital" }, "waiting for an ambulance",
                    p => em.GetComponentData<HospitalData>(p).m_PatientCapacity + " patients"),
                Service("Deathcare", p => em.HasComponent<DeathcareFacilityData>(p), MapCursor.PlaceWhere.AwayFromHomes, new[] { "Hearse" }, "waiting for a hearse",
                    p => em.GetComponentData<DeathcareFacilityData>(p).m_HearseCapacity + " hearses"),
                Service("Fire", p => em.HasComponent<FireStationData>(p), MapCursor.PlaceWhere.NearHomes, new[] { "Fire Notification" }, "on fire",
                    p => em.GetComponentData<FireStationData>(p).m_FireEngineCapacity + " fire engines"),
                Service("Police", p => em.HasComponent<PoliceStationData>(p), MapCursor.PlaceWhere.NearHomes, new[] { "Crime" }, "crime",
                    p => em.GetComponentData<PoliceStationData>(p).m_PatrolCarCapacity + " patrol cars"),
                Service("Education", p => em.HasComponent<SchoolData>(p), MapCursor.PlaceWhere.NearHomes, new[] { "MissingEducatedWorkers" }, "short of educated workers",
                    p => { var s = em.GetComponentData<SchoolData>(p); return (s.m_EducationLevel <= 1 ? "elementary" : s.m_EducationLevel == 2 ? "high school" : "college or university") + ", " + s.m_StudentCapacity + " students"; }),
            };

            Sys Service(string name, Func<Entity, bool> isB, MapCursor.PlaceWhere where, string[] key, string problemWords, Func<Entity, string> about)
            {
                var sys = new Sys { name = name, isBuilding = isB, where = p => where, problemKey = key, about = about };
                sys.state = () =>
                {
                    int have = BuildingCount(isB), bad = Count(key);
                    string s = have == 0 ? "none yet" : have + (have == 1 ? " building" : " buildings");
                    if (bad > 0) s += ", " + problemWords + " at " + bad + (bad == 1 ? " building" : " buildings");
                    return s;
                };
                sys.needed = () => BuildingCount(isB) == 0 || Count(key) > 0;
                return sys;
            }
        }

        private readonly Dictionary<Func<Entity, bool>, int> countCache = new Dictionary<Func<Entity, bool>, int>();
        private int BuildingCount(Func<Entity, bool> isB)
        {
            if (countCache.TryGetValue(isB, out var n)) return n;
            n = 0;
            var em = EM;
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>());
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var b in list)
                    if (!em.HasComponent<Game.Tools.Temp>(b) && isB(em.GetComponentData<PrefabRef>(b).m_Prefab)) n++;
            countCache[isB] = n;
            return n;
        }

        private List<List<string>> Problems() { if (problems == null) problems = CountProblems(); return problems; }

        // The game's warnings over buildings, counted by name.
        private List<List<string>> CountProblems()
        {
            var counts = new List<List<string>>();
            var em = EM;
            var reader = MapReader.Instance;
            if (reader == null) return counts;
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Notifications.IconElement>());
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var b in list)
                    { var ps = reader.BuildingProblems(b); if (ps.Count > 0) counts.Add(ps.ConvertAll(p => p.key)); }
            return counts;
        }

        // ------------------------------------------------------------------ the menu

        public void Open() => Open(true);

        private void Open(bool speak)
        {
            countCache.Clear();
            choiceCache.Clear();
            problems = null;         // counted when a system's line is first read
            MakeSystems();
            ShowSystems(0);
            IsOpen = true;
            if (speak) Speech.Say("City helper. " + Describe());
        }

        /// <summary>Enter on a road: what the road does, then the City helper.</summary>
        public void OpenForRoad(string roadText)
        {
            Open(false);
            string about = roadText + ". It carries water, sewage and power to every building beside it; there is nothing to pipe or wire";
            options.Insert(0, new Option { label = about, run = () => Speech.Say("Every road has water pipes, sewage pipes and power cables. A building gets them when its road is joined, through any roads, to a water pump, a sewage outlet and a power plant. Build what is missing, below, places those for you.") });
            options.Insert(1, new Option { label = "Open the road's information panel", run = () => { Close(true); cursor.InspectHere(); } });
            index = 0;
            Speech.Say("City helper. " + Describe());
        }

        // What the top level shows, worked out only when you reach it (so the helper opens at once).
        private List<MapCursor.ZoneNeed> snapNeeds; private int snapFree;
        private List<MapCursor.ConnectNeed> snapConns;
        private List<Entity> snapClear;
        private List<MapCursor.ZoneNeed> Needs() { if (snapNeeds == null) { try { snapNeeds = cursor.ZoneNeeds(out snapFree); } catch (Exception e) { Log.Write("ERROR zone needs: " + e); snapNeeds = new List<MapCursor.ZoneNeed>(); } } return snapNeeds; }
        private List<MapCursor.ConnectNeed> Conns() { if (snapConns == null) { try { snapConns = cursor.ConnectNeeds(); } catch (Exception e) { Log.Write("ERROR connect needs: " + e); snapConns = new List<MapCursor.ConnectNeed>(); } } return snapConns; }
        private List<Entity> Ruins() { if (snapClear == null) { try { snapClear = cursor.ClearTargets(); } catch { snapClear = new List<Entity>(); } } return snapClear; }
        private List<Sys> Missing() => systems.FindAll(s => s.needed() && Unlocked(s) && !Recent(s));

        private void ShowSystems(int at)
        {
            inSystem = false;
            back = null;
            options.Clear();
            snapNeeds = null; snapConns = null; snapClear = null;

            options.Add(new Option
            {
                label = "Tell the helper what to build or do: Enter, then type it" + (cursor.LastRequest != null ? ". Last time: " + cursor.LastRequest : ""),
                run = StartTyping,
            });
            // Everything at once, in a sensible order: join cut-off roads, build what is missing,
            // clear ruins, then zone.
            options.Add(new Option
            {
                make = () =>
                {
                    var todo = TodoWords();
                    return todo.Count > 0 ? "Do what the city needs: " + string.Join("; ", todo) : "Nothing is needed now";
                },
                run = () => { if (TodoWords().Count > 0) FixEverything(); else Speech.Say("Every system has a building and no shortage, everything is joined up, and no zone is asked for"); },
            });
            options.Add(new Option { make = () => "Zones: " + ZoneWords(Needs(), snapFree), run = () => ShowZones(Needs(), snapFree) });
            options.Add(new Option
            {
                make = () => Conns().Count > 0 ? "Connections: " + ConnWords(Conns()) : "Connections: every building is joined to power, water and sewage",
                run = () => { if (Conns().Count > 0) ShowConnections(Conns()); else Speech.Say("Nothing to join. Every road with buildings is joined to the roads of a power plant, a water pump and a sewage outlet, or there is none of those yet: see the systems below"); },
            });
            options.Add(new Option
            {
                make = () => Ruins().Count > 0 ? "Abandoned and destroyed: " + Ruins().Count + (Ruins().Count == 1 ? " building" : " buildings") + ". Enter clears them with the bulldozer" : "Abandoned and destroyed: none",
                run = () => { if (Ruins().Count > 0) { Close(true); cursor.StartClear(Ruins()); } else Speech.Say("No abandoned, condemned or destroyed buildings"); },
            });
            options.Add(new Option { make = () => { Needs(); return "Streets: " + snapFree + " free cells beside your roads to zone"; }, run = ShowStreets });
            options.Add(new Option { make = () => "Money: " + cursor.MoneyWords(), run = ShowMoney });
            options.Add(new Option { make = () => { int on = 0; try { on = cursor.CityPolicies().FindAll(p => p.active && !p.locked).Count; } catch { } return "Policies: " + on + " on"; }, run = ShowPolicies });
            options.Add(new Option { make = () => "Land: " + cursor.LandWords(out _), run = ShowLand });
            options.Add(new Option { make = () => "Notifications: " + cursor.News.Count + (cursor.News.Count > 0 ? ", latest: " + cursor.News[cursor.News.Count - 1] : ""), run = ShowNews });
            foreach (var s in systems)
            {
                var sys = s;
                options.Add(new Option { make = () => sys.name + ": " + (Unlocked(sys) ? sys.state() + (Recent(sys) ? ", one was just built" : "") : LockedWords(sys)), run = () => ShowSystem(sys) });
            }
            options.Add(new Option { label = "How this works", run = () => Speech.Say("The helper does with the game's own tools what you can do by hand. The first entry takes a request in your own words: build, zone, delete, fix, find, speed, or a question about the city; anything that deletes asks you first. Do what the city needs does everything listed there, one job after another; any key stops. Zones asks what to zone, which zone, how much and where. Connections joins roads that have no power, water or sewage to roads that have. Abandoned clears ruins. Streets builds a new straight street. Money has taxes and loans, Policies switches city policies, Land buys map tiles. Each system lists what you can build for it, best first, and builds it in a good place beside your roads. Roads carry water, sewage and power to every building beside them.") });
            options.Add(new Option { label = "Close", run = () => Close(false) });
            index = Math.Max(0, Math.Min(options.Count - 1, at));
        }

        private List<string> TodoWords()
        {
            var todo = new List<string>();
            var conns = Conns();
            int cut = 0; foreach (var c in conns) cut += c.buildings;
            if (conns.Count > 0) todo.Add("connect " + cut + (cut == 1 ? " building" : " buildings"));
            var missing = Missing();
            if (missing.Count > 0) todo.Add("build " + string.Join(", ", missing.ConvertAll(s => s.name.ToLowerInvariant())));
            if (Ruins().Count > 0) todo.Add("clear " + Ruins().Count + " abandoned or destroyed");
            var zoneNow = Needs().FindAll(n => n.blocks > 0 && !n.locked);
            if (zoneNow.Count > 0) todo.Add("zone " + string.Join(", ", zoneNow.ConvertAll(n => n.name)));
            return todo;
        }

        /// <summary>Everything the city needs now: join cut-off roads, build what is missing, clear ruins, zone.</summary>
        public void FixEverything()
        {
            if (systems == null) MakeSystems();
            countCache.Clear(); choiceCache.Clear(); problems = null;
            snapNeeds = null; snapConns = null; snapClear = null;
            var zones = Needs().FindAll(n => n.blocks > 0 && !n.locked);
            var conns = Conns(); var missing = Missing(); var ruins = Ruins();
            if (conns.Count == 0 && missing.Count == 0 && ruins.Count == 0 && zones.Count == 0) { cursor.Notify("Nothing needs fixing: every system has a building and no shortage, everything is joined up, and no zone is asked for"); return; }
            DoAll(conns, missing, ruins, zones);
        }
        private Action back;

        private static string ZoneWords(List<MapCursor.ZoneNeed> needs, int free)
        {
            var parts = needs.ConvertAll(n => n.name + " " + (n.locked ? "locked" : MapCursor.Demand(n.demand)) + (n.recent ? ", just zoned" : ""));
            var now = needs.FindAll(n => n.blocks > 0 && !n.locked);
            return (now.Count > 0 ? "needed for " + string.Join(" and ", now.ConvertAll(n => n.name)) : "nothing needed now")
                + ". Demand: " + string.Join(", ", parts);
        }

        private static string ConnWords(List<MapCursor.ConnectNeed> conns)
        {
            var parts = conns.ConvertAll(c => c.buildings + (c.buildings == 1 ? " building" : " buildings") + " without " + c.utility + (c.street != null ? " on " + c.street : ""));
            return string.Join(", ", parts);
        }

        private void DoAll(List<MapCursor.ConnectNeed> conns, List<Sys> missing, List<Entity> clear, List<MapCursor.ZoneNeed> zones)
        {
            Close(true);
            foreach (var c in conns) { var seg = LineFor(c); if (seg != null) cursor.EnqueueSkill(() => cursor.StartLines(SegTitle(c), new List<MapCursor.Seg> { seg })); }
            if (missing.Count > 0) cursor.EnqueueSkill(() => BuildMissing(missing));
            if (clear.Count > 0) cursor.EnqueueSkill(() => cursor.StartClear(clear));
            if (zones.Count > 0) cursor.EnqueueSkill(() => cursor.StartZoning(zones));
        }

        // A sub-list: its entries, Back at the end, and Escape or Left going back too.
        private void Sub(string intro, List<Option> opts, Action backTo)
        {
            options.Clear();
            options.AddRange(opts);
            options.Add(new Option { label = "Back", run = backTo });
            back = backTo;
            index = 0;
            Speech.Say(intro + " " + Describe());
        }

        private Action ToTop(int from) => () => { ShowSystems(from); Speech.Say(Describe()); };

        private static string KindName(MapCursor.ZoneClass k) => k == MapCursor.ZoneClass.Homes ? "homes" : k == MapCursor.ZoneClass.Shops ? "shops" : k == MapCursor.ZoneClass.Industry ? "industry" : "offices";

        private void ShowZones(List<MapCursor.ZoneNeed> needs, int free)
        {
            int from = index;
            var opts = new List<Option>();
            var now = needs.FindAll(n => n.blocks > 0 && !n.locked);
            if (now.Count > 0)
                opts.Add(new Option { label = "Zone what the city asks for: " + string.Join(", ", now.ConvertAll(n => n.name + " " + n.blocks + (n.blocks == 1 ? " block" : " blocks"))) + ", recommended", run = () => { Close(true); cursor.StartZoning(now); } });
            Action self = null;
            self = () => ShowZones(needs, free);
            foreach (MapCursor.ZoneClass kind in new[] { MapCursor.ZoneClass.Homes, MapCursor.ZoneClass.Shops, MapCursor.ZoneClass.Industry, MapCursor.ZoneClass.Offices })
            {
                var k = kind;
                var need = needs.Find(n => n.kind == k);
                string words = need == null ? "" : need.locked ? ", locked" : ", demand " + MapCursor.Demand(need.demand) + (need.recent ? ", just zoned" : "") + ", " + need.empty + " cells zoned and still empty";
                opts.Add(new Option { label = Cap(KindName(k)) + words, run = () => ShowZoneTypes(k, need, self) });
            }
            opts.Add(new Option { label = "Remove zoning", run = () => ShowDezone(self) });
            Sub("Zones. " + free + " free cells beside your roads. Choose what to zone.", opts, ToTop(from));
        }

        // Step 2: which zone of that kind.
        private void ShowZoneTypes(MapCursor.ZoneClass kind, MapCursor.ZoneNeed need, Action backTo)
        {
            var opts = new List<Option>();
            Action self = null;
            self = () => ShowZoneTypes(kind, need, backTo);
            foreach (var a in cursor.ZoneTypes(kind))
            {
                var asset = a;
                if (asset.locked) { opts.Add(new Option { label = asset.title + ", locked" + (asset.unlocks != null ? ", " + asset.unlocks : ""), run = () => Speech.Say(asset.title + " is locked" + (asset.unlocks != null ? ": " + asset.unlocks : "")) }); continue; }
                bool rec = need != null && need.prefab == asset.entity;
                opts.Add(new Option { label = asset.title + (rec ? ", recommended for the demand now" : ""), run = () => ShowZoneAmount(kind, asset, self) });
            }
            if (opts.Count == 0) { Speech.Say("No " + KindName(kind) + " zones in the build menu"); return; }
            Sub(Cap(KindName(kind)) + ". Which zone?", opts, backTo);
        }

        // Step 3: how much.
        private void ShowZoneAmount(MapCursor.ZoneClass kind, BuildMenu.Asset zone, Action backTo)
        {
            var opts = new List<Option>();
            Action self = null;
            self = () => ShowZoneAmount(kind, zone, backTo);
            foreach (int n in new[] { 1, 2, 3, 5, 8 })
            {
                int count = n;
                opts.Add(new Option { label = count + (count == 1 ? " block, one side of one street piece" : " blocks") + (count == 2 ? ", recommended" : ""), run = () => ShowZoneWhere(kind, zone, count, self) });
            }
            string street = cursor.StreetAtCursor();
            opts.Add(new Option
            {
                label = street != null ? "All the free land along " + street + ", the street at the cursor" : "All the free land along the street at the cursor (no street at the cursor now)",
                run = () => { Close(true); cursor.ZoneChoice(zone.entity, zone.title, kind, KindName(kind), 99, MapCursor.ZoneWhere.Street); },
            });
            Sub(zone.title + ". How much? A block is one side of a street between two crossings, up to six cells deep.", opts, backTo);
        }

        // Step 4: where.
        private void ShowZoneWhere(MapCursor.ZoneClass kind, BuildMenu.Asset zone, int count, Action backTo)
        {
            string rule = kind == MapCursor.ZoneClass.Homes ? "next to other homes, away from industry and pollution"
                : kind == MapCursor.ZoneClass.Shops ? "near the homes and other shops"
                : kind == MapCursor.ZoneClass.Industry ? "next to other industry, away from the homes"
                : "near the shops and homes";
            string street = cursor.StreetAtCursor();
            var opts = new List<Option>
            {
                new Option { label = "Where it fits best: " + rule + ", recommended", run = () => { Close(true); cursor.ZoneChoice(zone.entity, zone.title, kind, KindName(kind), count, MapCursor.ZoneWhere.Best); } },
                new Option { label = "Nearest the cursor", run = () => { Close(true); cursor.ZoneChoice(zone.entity, zone.title, kind, KindName(kind), count, MapCursor.ZoneWhere.NearCursor); } },
                new Option { label = street != null ? "Along " + street + ", the street at the cursor" : "Along the street at the cursor (no street at the cursor now)", run = () => { Close(true); cursor.ZoneChoice(zone.entity, zone.title, kind, KindName(kind), count, MapCursor.ZoneWhere.Street); } },
            };
            Sub(count + (count == 1 ? " block" : " blocks") + " of " + zone.title + ". Where?", opts, backTo);
        }

        private void ShowDezone(Action backTo)
        {
            string street = cursor.StreetAtCursor();
            var opts = new List<Option>
            {
                new Option { label = "Take the zoning off the block at the cursor", run = () => { Close(true); cursor.StartDezone(false); } },
                new Option { label = street != null ? "Take the zoning off all along " + street : "Take the zoning off all along the street at the cursor (no street at the cursor now)", run = () => { Close(true); cursor.StartDezone(true); } },
            };
            Sub("Remove zoning. Buildings standing on it leave. Move the cursor to the place first.", opts, backTo);
        }

        // ------------------------------------------------------------------ money, policies, land, notifications

        private void ShowMoney()
        {
            int from = index;
            Action self = null;
            self = () => ShowMoney();
            int rate = cursor.TaxRate;
            var opts = new List<Option>
            {
                new Option { label = "Raise taxes by 1 percent" + (rate >= 0 ? ", from " + rate : ""), run = () => { cursor.ChangeTaxes(1); options[0].label = "Raise taxes by 1 percent, from " + cursor.TaxRate; options[1].label = "Lower taxes by 1 percent, from " + cursor.TaxRate; } },
                new Option { label = "Lower taxes by 1 percent" + (rate >= 0 ? ", from " + rate : ""), run = () => { cursor.ChangeTaxes(-1); options[0].label = "Raise taxes by 1 percent, from " + cursor.TaxRate; options[1].label = "Lower taxes by 1 percent, from " + cursor.TaxRate; } },
            };
            foreach (int more in new[] { 50000, 200000 })
            {
                int m = more;
                if (cursor.LoanOffer(m, out int total, out int daily, out int limit) && total > cursor.CurrentLoan)
                    opts.Add(new Option { label = "Take a loan of " + (total - cursor.CurrentLoan).ToString("N0", CultureInfo.InvariantCulture) + ", paying " + daily.ToString("N0", CultureInfo.InvariantCulture) + " a day, up to " + limit.ToString("N0", CultureInfo.InvariantCulture) + " can be borrowed", run = () => { cursor.SetLoan(total); } });
            }
            if (!opts.Exists(op => op.label.StartsWith("Take a loan", StringComparison.Ordinal)))
            {
                cursor.LoanOffer(0, out _, out _, out int lim);
                opts.Add(new Option { label = "Loans: none can be taken now; the city can borrow " + lim.ToString("N0", CultureInfo.InvariantCulture) + ". It grows with the city", run = () => Speech.Say("The bank lends more as the city grows") });
            }
            if (cursor.CurrentLoan > 0) opts.Add(new Option { label = "Pay back the loan of " + cursor.CurrentLoan.ToString("N0", CultureInfo.InvariantCulture), run = () => { cursor.SetLoan(0); } });
            opts.Add(new Option { label = "The Economy panel has the budget, each tax and service fees: Z on the map", run = () => Speech.Say("Close the helper, then press Z") });
            Sub("Money: " + cursor.MoneyWords() + ".", opts, ToTop(from));
        }

        private void ShowPolicies()
        {
            int from = index;
            var list = cursor.CityPolicies();
            var opts = new List<Option>();
            foreach (var p in list)
            {
                var pol = p;
                if (pol.locked) { opts.Add(new Option { label = pol.name + ", locked", run = () => Speech.Say(pol.name + " unlocks with a later milestone. " + (pol.description ?? "")) }); continue; }
                opts.Add(new Option
                {
                    label = pol.name + (pol.active ? ", on" : ", off") + (pol.description != null ? ". " + pol.description : ""),
                    run = () => { cursor.SetPolicy(pol, !pol.active, pol.slider ? pol.value : 0f); pol.active = !pol.active; options[index].label = pol.name + (pol.active ? ", on" : ", off") + (pol.description != null ? ". " + pol.description : ""); },
                });
            }
            if (opts.Count == 0) { Speech.Say("No city policies"); return; }
            Sub("City policies. Enter switches one on or off.", opts, ToTop(from));
        }

        private void ShowLand()
        {
            int from = index;
            string words = cursor.LandWords(out bool canBuy);
            var opts = new List<Option>
            {
                new Option { label = canBuy ? "Buy the tile next to your land nearest the homes, recommended" : "Buy a tile: not possible now", run = () => { if (canBuy) { Close(true); cursor.StartBuyTile(); } else Speech.Say(words); } },
            };
            Sub("Land: " + words + ".", opts, ToTop(from));
        }

        private void ShowNews()
        {
            int from = index;
            var opts = new List<Option>
            {
                new Option { label = "Read Chirper posts aloud: " + (MapCursor.ReadChirper ? "on" : "off"), run = () => { MapCursor.ReadChirper = !MapCursor.ReadChirper; options[index].label = "Read Chirper posts aloud: " + (MapCursor.ReadChirper ? "on" : "off"); Speech.Say(options[index].label); } },
            };
            var news = cursor.News;
            for (int i = news.Count - 1; i >= 0 && i >= news.Count - 30; i--) { string t = news[i]; opts.Add(new Option { label = t, run = () => Speech.Say(t) }); }
            Sub("Notifications, newest first. Alt N on the map says them too.", opts, ToTop(from));
        }
        private static string Cap(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;

        private MapCursor.Seg LineFor(MapCursor.ConnectNeed c)
        {
            var p = cursor.LinePrefab(c.utility);
            if (p == Entity.Null) return null;
            return new MapCursor.Seg { prefab = p, what = c.utility == "power" ? "power line" : c.utility + " pipe", a = c.from, b = c.to };
        }

        private static string SegTitle(MapCursor.ConnectNeed c) =>
            "Joining " + c.buildings + (c.buildings == 1 ? " building" : " buildings") + (c.street != null ? " on " + c.street : "") + " to " + c.utility + ": " + (c.utility == "power" ? "a power line " : "a " + c.utility + " pipe ") + Mathf.RoundToInt(c.meters) + " meters";

        private void ShowConnections(List<MapCursor.ConnectNeed> conns)
        {
            int from = index;
            options.Clear();
            var segs = new List<MapCursor.Seg>();
            foreach (var c in conns) { var s = LineFor(c); if (s != null) segs.Add(s); }
            if (segs.Count > 1)
                options.Add(new Option { label = "Join them all: " + segs.Count + " power lines and pipes, recommended", run = () => { Close(true); cursor.StartLines("Joining the cut-off roads", segs); } });
            foreach (var c in conns)
            {
                var conn = c;
                var seg = LineFor(conn);
                if (seg == null) options.Add(new Option { label = Cap(conn.utility) + ": no " + (conn.utility == "power" ? "power line" : "pipe") + " unlocked to join " + conn.buildings + " buildings", run = () => Speech.Say("Locked; join the roads with a road instead") });
                else options.Add(new Option { label = SegTitle(conn) + (segs.Count == 1 ? ", recommended" : ""), run = () => { Close(true); cursor.StartLines(SegTitle(conn), new List<MapCursor.Seg> { seg }); } });
            }
            // A road joins everything at once, and lets traffic through.
            var road = cursor.LinePrefab("road");
            var seen = new HashSet<string>();
            foreach (var c in conns)
            {
                string key = Mathf.RoundToInt(c.to.x) + "," + Mathf.RoundToInt(c.to.y);
                if (road == Entity.Null || !seen.Add(key)) continue;
                var conn = c;
                options.Add(new Option
                {
                    label = "Or join " + (conn.street ?? "them") + " with a road, " + Mathf.RoundToInt(conn.meters) + " meters: carries power, water and sewage, and traffic",
                    run = () => { Close(true); cursor.StartLines("Joining " + (conn.street ?? "the roads") + " with a road", new List<MapCursor.Seg> { new MapCursor.Seg { prefab = road, what = "road", a = conn.from, b = conn.to } }); },
                });
            }
            options.Add(new Option { label = "Back", run = () => { ShowSystems(from); Speech.Say(Describe()); } });
            back = () => { ShowSystems(from); Speech.Say(Describe()); };
            index = 0;
            Speech.Say("Connections. " + Describe());
        }

        private void ShowStreets()
        {
            int from = index;
            options.Clear();
            options.Add(new Option { label = "Build a new street for homes, near the homes", run = () => { Close(true); cursor.StartStreet(MapCursor.ZoneClass.Homes); } });
            options.Add(new Option { label = "Build a new street for industry, by the industry", run = () => { Close(true); cursor.StartStreet(MapCursor.ZoneClass.Industry); } });
            options.Add(new Option { label = "Back", run = () => { ShowSystems(from); Speech.Say(Describe()); } });
            back = () => { ShowSystems(from); Speech.Say(Describe()); };
            index = 0;
            Speech.Say("Streets. New streets go straight on from a road end or off the side of a street, on free dry land, 44 meters or more from other roads so there is room to zone both sides. " + Describe());
        }
        private int systemIndex;

        private void ShowSystem(Sys sys)
        {
            systemIndex = index;
            inSystem = true;
            options.Clear();
            var assets = Choices(sys);
            int money = Money();
            foreach (var a in assets)
            {
                var asset = a;
                string about = sys.about(asset.entity);
                string label = asset.title + (about != null ? ", " + about : "") + (asset.cost > 0 ? ", costs " + asset.cost.ToString("N0", CultureInfo.InvariantCulture) : "");
                if (asset.locked) { options.Add(new Option { label = label + ", locked" + (asset.unlocks != null ? ", " + asset.unlocks : ""), run = () => Speech.Say(asset.title + " is locked" + (asset.unlocks != null ? ": " + asset.unlocks : "")) }); continue; }
                if (money >= 0 && asset.cost > money) { options.Add(new Option { label = label + ", not enough money", run = () => Speech.Say("Not enough money for " + asset.title) }); continue; }
                options.Add(new Option { label = "Build " + label, run = () => { Close(true); Build(sys, asset); } });
            }
            if (options.Count > 0 && options[0].label.StartsWith("Build ", StringComparison.Ordinal)) options[0].label += ", recommended";
            options.Add(new Option { label = "Go to the nearest " + sys.name.ToLowerInvariant() + " building", run = () => { Close(true); cursor.GoToNearest(sys.name.ToLowerInvariant() + " building", (e, p) => sys.isBuilding(p)); } });
            options.Add(new Option { label = "Back", run = () => ShowSystems(systemIndex) });
            index = 0;
            Speech.Say(sys.name + ": " + (Unlocked(sys) ? sys.state() : LockedWords(sys)) + ". " + Describe());
        }

        private readonly Dictionary<Sys, List<BuildMenu.Asset>> choiceCache = new Dictionary<Sys, List<BuildMenu.Asset>>();
        private bool Unlocked(Sys sys) => Choices(sys).Exists(a => !a.locked);
        private string LockedWords(Sys sys)
        {
            var list = Choices(sys);
            var first = list.Find(a => a.unlocks != null);
            return "locked" + (first.unlocks != null ? ", " + first.unlocks : "");
        }

        // What can be built for a system: unlocked and affordable first, cheapest first (best for a
        // young city); for schools, elementary first.
        private List<BuildMenu.Asset> Choices(Sys sys)
        {
            if (choiceCache.TryGetValue(sys, out var cached)) return cached;
            var list = cursor.BuildMenuAssets(sys.isBuilding);
            int money = Money();
            var em = EM;
            int Rank(BuildMenu.Asset a) => a.locked ? 2 : (money >= 0 && a.cost > money ? 1 : 0);
            // Schools: the lowest level the city has none of yet comes first.
            var builtLevels = new HashSet<int>();
            if (sys.name == "Education")
            {
                var q = em.CreateEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>());
                using (var bl = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                    foreach (var pr in bl) if (em.HasComponent<SchoolData>(pr.m_Prefab)) builtLevels.Add(em.GetComponentData<SchoolData>(pr.m_Prefab).m_EducationLevel);
            }
            int Level(BuildMenu.Asset a)
            {
                if (!em.HasComponent<SchoolData>(a.entity)) return 0;
                int lv = em.GetComponentData<SchoolData>(a.entity).m_EducationLevel;
                return builtLevels.Contains(lv) ? lv + 10 : lv;
            }
            list.Sort((a, b) =>
            {
                int c = Rank(a).CompareTo(Rank(b));
                if (c == 0) c = Level(a).CompareTo(Level(b));
                if (c == 0) c = a.cost.CompareTo(b.cost);
                return c;
            });
            choiceCache[sys] = list;
            return list;
        }

        private Sys Fresh(string name, bool withProblems = true)
        {
            countCache.Clear();
            choiceCache.Clear();
            problems = withProblems ? CountProblems() : null;
            MakeSystems();
            return systems.Find(s => s.name == name);
        }

        /// <summary>From the fix list: whether the city has any building of a system.</summary>
        public bool HasAny(string name)
        {
            var sys = Fresh(name, false);
            return sys != null && BuildingCount(sys.isBuilding) > 0;
        }

        /// <summary>The name of the helper's system this building prefab belongs to, or null.</summary>
        public string SystemOf(Entity prefab)
        {
            MakeSystems();
            foreach (var s in systems) if (s.isBuilding != null && s.isBuilding(prefab)) return s.name;
            return null;
        }

        /// <summary>From the fix list: the recommended building of a system, built in a good place.</summary>
        public void BuildFor(string name)
        {
            var sys = Fresh(name, false);
            if (sys == null) return;
            if (!Unlocked(sys)) { Speech.Say(sys.name + " is " + LockedWords(sys)); return; }
            var choice = Choices(sys).Find(a => !a.locked && (Money() < 0 || a.cost <= Money()));
            if (choice.entity == Entity.Null) { Speech.Say("Not enough money for anything in " + sys.name); return; }
            Build(sys, choice);
        }

        // For each system that is missing or short: its recommended building, one after another.
        private void BuildMissing(List<Sys> missing)
        {
            Close(true);
            int queued = 0;
            var names = new List<string>();
            foreach (var sys in missing)
            {
                var choice = Choices(sys).Find(a => !a.locked && (Money() < 0 || a.cost <= Money()));
                if (choice.entity == Entity.Null) { Speech.Say(sys.name + ": nothing unlocked or affordable to build", false); continue; }
                Build(sys, choice);
                names.Add(choice.title);
                queued++;
            }
            if (queued == 0) Speech.Say("Nothing could be built now", false);
        }

        // ------------------------------------------------------------------ the edit box

        private bool typing;
        private readonly System.Text.StringBuilder typed = new System.Text.StringBuilder();

        private void StartTyping()
        {
            typing = true;
            cursor.WarmPlanner();
            typed.Clear();
            if (typedBefore) { Speech.Say("Type your request. Enter sends it, Control Up brings back the last one"); return; }
            typedBefore = true;
            Speech.Say("Type what you want, for example: a small grid of streets with 3 blocks of homes near the water; delete the windmill; fix my city; take me to the school; how is my city doing. Anything that deletes asks you first. Enter sends it, Escape cancels, Up reads back what you typed, Control V pastes, Control Up brings back your last request.");
        }
        private bool typedBefore;

        private void TypeUpdate(Keyboard kb)
        {
            bool ctrl = kb.ctrlKey.isPressed, shift = kb.shiftKey.isPressed;
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
            {
                string text = typed.ToString().Trim();
                if (text.Length == 0) { Speech.Say("Nothing typed yet"); return; }
                typing = false;
                Close(true);
                cursor.AskPlanner(text);
            }
            else if (kb.escapeKey.wasPressedThisFrame) { typing = false; Speech.Say("Cancelled. " + Describe()); }
            else if (KeyRepeat.Pressed(kb.backspaceKey))
            {
                if (typed.Length == 0) { Speech.Say("Empty"); return; }
                char c = typed[typed.Length - 1];
                typed.Length--;
                Speech.Say(c == ' ' ? "space" : c.ToString());
            }
            else if (ctrl && kb.upArrowKey.wasPressedThisFrame)
            {
                if (cursor.LastRequest == null) { Speech.Say("No last request"); return; }
                typed.Clear(); typed.Append(cursor.LastRequest);
                Speech.Say(typed.ToString());
            }
            else if (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame) Speech.Say(typed.Length > 0 ? typed.ToString() : "Empty");
            else if (ctrl && kb.vKey.wasPressedThisFrame)
            {
                string clip = null;
                try { clip = UnityEngine.GUIUtility.systemCopyBuffer; } catch { }
                if (string.IsNullOrEmpty(clip)) { Speech.Say("Nothing to paste"); return; }
                clip = clip.Replace("\r", " ").Replace("\n", " ");
                typed.Append(clip);
                Speech.Say("Pasted: " + clip);
            }
            else if (!ctrl)
            {
                foreach (var k in kb.allKeys)
                {
                    if (k == null || !k.wasPressedThisFrame) continue;
                    char? c = CharOf(k.keyCode, shift);
                    if (c == null) continue;
                    typed.Append(c.Value);
                    if (c.Value == ' ')
                    {
                        // The word just finished, as screen readers do.
                        string t = typed.ToString().TrimEnd();
                        int sp = t.LastIndexOf(' ');
                        Speech.Say(sp >= 0 ? t.Substring(sp + 1) : t);
                    }
                    else Speech.Say(c.Value.ToString());
                    break;
                }
            }
        }

        private static char? CharOf(Key k, bool shift)
        {
            if (k >= Key.A && k <= Key.Z) { char c = (char)('a' + (k - Key.A)); return shift ? char.ToUpperInvariant(c) : c; }
            if (k >= Key.Digit1 && k <= Key.Digit9) return shift ? "!@#$%^&*("[k - Key.Digit1] : (char)('1' + (k - Key.Digit1));
            if (k >= Key.Numpad0 && k <= Key.Numpad9) return (char)('0' + (k - Key.Numpad0));
            switch (k)
            {
                case Key.Digit0: return shift ? ')' : '0';
                case Key.Space: return ' ';
                case Key.Period: return '.';
                case Key.Comma: return ',';
                case Key.Minus: return shift ? '_' : '-';
                case Key.Quote: return shift ? '"' : '\'';
                case Key.Slash: return shift ? '?' : '/';
                case Key.Semicolon: return shift ? ':' : ';';
            }
            return null;
        }

        /// <summary>For the planner: each system and how it is doing.</summary>
        public List<string> SystemSummaries()
        {
            countCache.Clear();
            choiceCache.Clear();
            problems = CountProblems();
            MakeSystems();
            return systems.ConvertAll(s => s.name + ": " + (Unlocked(s) ? s.state() : LockedWords(s)));
        }

        /// <summary>For a plan: build what is missing now.</summary>
        public void BuildMissingNow()
        {
            countCache.Clear();
            choiceCache.Clear();
            problems = CountProblems();
            MakeSystems();
            var missing = systems.FindAll(s => s.needed() && Unlocked(s) && !Recent(s));
            if (missing.Count == 0) { cursor.Notify("Power, water, sewage and the services are all there"); return; }
            BuildMissing(missing);
        }

        private int Money()
        {
            try
            {
                var city = World.GetExistingSystemManaged<CitySystem>()?.City ?? Entity.Null;
                if (city == Entity.Null || !EM.HasComponent<Game.City.PlayerMoney>(city)) return -1;
                var m = EM.GetComponentData<Game.City.PlayerMoney>(city);
                return m.m_Unlimited ? -1 : m.money;
            }
            catch { return -1; }
        }

        private string Describe()
        {
            var o = options[index];
            if (o.label == null)
            {
                try { o.label = o.make != null ? o.make() : ""; }
                catch (Exception e) { Log.Write("ERROR helper label: " + e); o.label = "(could not be read)"; }
            }
            return o.label + ", " + (index + 1) + " of " + options.Count;
        }

        public void Close(bool silent)
        {
            if (!IsOpen) return;
            IsOpen = false;
            cursor.MenuClosed();
            if (!silent) Speech.Say("Closed");
        }

        public void Update(Keyboard kb)
        {
            if (typing) { TypeUpdate(kb); return; }
            if (KeyRepeat.Pressed(kb.downArrowKey)) { if (index < options.Count - 1) index++; Speech.Say(Describe()); }
            else if (KeyRepeat.Pressed(kb.upArrowKey)) { if (index > 0) index--; Speech.Say(Describe()); }
            else if (kb.homeKey.wasPressedThisFrame) { index = 0; Speech.Say(Describe()); }
            else if (kb.endKey.wasPressedThisFrame) { index = options.Count - 1; Speech.Say(Describe()); }
            else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame)
            {
                try { options[index].run(); } catch (Exception e) { Log.Write("ERROR helper: " + e); }
            }
            else if (kb.escapeKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame)
            {
                if (inSystem) { ShowSystems(systemIndex); Speech.Say(Describe()); }
                else if (back != null) back();
                else if (kb.escapeKey.wasPressedThisFrame) Close(false);
            }
            else if (kb.hKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame) Close(false);
        }
    }
}
