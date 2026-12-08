using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CS2Access
{
    /// <summary>
    /// The City helper's other skills, each done with the game's own tools at the cursor, the way a
    /// player would: zoning what the city asks for in sensible places (homes together and away from
    /// industry, shops near the homes, industry with industry), joining roads that have no power,
    /// water or sewage to the ones that do (power lines and pipes, or a road), building new streets
    /// when there is no land left to zone, and clearing abandoned or destroyed buildings.
    /// Every job can be stopped with any key; each says what it did.
    /// </summary>
    internal partial class MapCursor
    {
        // ------------------------------------------------------------------ the city's layout

        public enum ZoneClass { None, Homes, Shops, Industry, Offices }

        private static string ZoneClassWords(ZoneClass k) =>
            k == ZoneClass.Homes ? "residential" : k == ZoneClass.Shops ? "commercial" : k == ZoneClass.Industry ? "industrial" : k == ZoneClass.Offices ? "office" : "";

        /// <summary>A kind of zone from words like "homes", "shops", "industrial", "office".</summary>
        public static ZoneClass? ZoneClassOf(string w)
        {
            w = (w ?? "").ToLowerInvariant();
            if (w.Contains("hous") || w.Contains("home") || w.Contains("resid")) return ZoneClass.Homes;
            if (w.Contains("shop") || w.Contains("commerc") || w.Contains("store") || w.Contains("retail")) return ZoneClass.Shops;
            if (w.Contains("industr") || w.Contains("factor")) return ZoneClass.Industry;
            if (w.Contains("office")) return ZoneClass.Offices;
            return null;
        }

        /// <summary>Where things are: the zoned land of each kind, polluters, road ends.</summary>
        private class Layout
        {
            public readonly List<Vector2> homes = new List<Vector2>(), shops = new List<Vector2>(), industry = new List<Vector2>(), offices = new List<Vector2>();
            public readonly List<Vector2> polluters = new List<Vector2>(), roadEnds = new List<Vector2>();
            public readonly HashSet<long> zoned = new HashSet<long>();
            public readonly int[] empty = new int[5];
            public readonly int[] zonedCells = new int[5];
            public int freeCells;          // zonable cells beside the city's roads, not zoned yet
            public Vector2 centre;
            public List<Vector2> Of(ZoneClass c) => c == ZoneClass.Homes ? homes : c == ZoneClass.Shops ? shops : c == ZoneClass.Industry ? industry : offices;
        }

        private static long Key8(float px, float pz) => ((long)Mathf.FloorToInt(px / 8f) << 32) ^ (uint)Mathf.FloorToInt(pz / 8f);
        private static long Key16(float px, float pz) => ((long)Mathf.FloorToInt(px / 16f) << 32) ^ (uint)Mathf.FloorToInt(pz / 16f);

        private static float NearestOf(List<Vector2> list, Vector2 p)
        {
            float best = float.MaxValue;
            foreach (var v in list) { float d = (v - p).sqrMagnitude; if (d < best) best = d; }
            return best == float.MaxValue ? float.MaxValue : Mathf.Sqrt(best);
        }

        private readonly Dictionary<ushort, ZoneClass> zoneClasses = new Dictionary<ushort, ZoneClass>();
        private ZoneClass ClassOfZone(ushort index)
        {
            if (index == 0) return ZoneClass.None;
            if (zoneClasses.TryGetValue(index, out var c)) return c;
            c = ZoneClass.None;
            try
            {
                var zs = world.GetExistingSystemManaged<Game.Prefabs.ZoneSystem>();
                var zp = zs.GetPrefab(new Game.Zones.ZoneType { m_Index = index });
                c = ClassOfZonePrefab(zp);
            }
            catch { }
            zoneClasses[index] = c;
            return c;
        }

        private ZoneClass ClassOfZonePrefab(Entity zp)
        {
            if (zp == Entity.Null || !em.HasComponent<ZoneData>(zp)) return ZoneClass.None;
            var zd = em.GetComponentData<ZoneData>(zp);
            switch (zd.m_AreaType)
            {
                case Game.Zones.AreaType.Residential: return ZoneClass.Homes;
                case Game.Zones.AreaType.Commercial: return ZoneClass.Shops;
                case Game.Zones.AreaType.Industrial: return zd.IsOffice() ? ZoneClass.Offices : ZoneClass.Industry;
            }
            return ZoneClass.None;
        }

        private Layout MakeLayout(HashSet<Entity> mainRoads)
        {
            var L = new Layout();
            var seen = new HashSet<long>[5];
            for (int i = 0; i < 5; i++) seen[i] = new HashSet<long>();
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Zones.Block>(), ComponentType.ReadOnly<Game.Zones.Cell>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using (var blocks = q.ToEntityArray(Allocator.Temp))
                foreach (var be in blocks)
                {
                    var block = em.GetComponentData<Game.Zones.Block>(be);
                    var cells = em.GetBuffer<Game.Zones.Cell>(be, true);
                    bool onCity = mainRoads == null || em.HasComponent<Owner>(be) && mainRoads.Contains(em.GetComponentData<Owner>(be).m_Owner);
                    for (int i = 0; i < cells.Length; i++)
                    {
                        var cell = cells[i];
                        if ((cell.m_State & Game.Zones.CellFlags.Visible) == 0) continue;
                        var p3 = Game.Zones.ZoneUtils.GetCellPosition(block, new Unity.Mathematics.int2(i % block.m_Size.x, i / block.m_Size.x));
                        var p = new Vector2(p3.x, p3.z);
                        bool occupied = (cell.m_State & Game.Zones.CellFlags.Occupied) != 0;
                        bool blocked = (cell.m_State & Game.Zones.CellFlags.Blocked) != 0;
                        ushort zi = cell.m_Zone.m_Index;
                        if (zi != 0 || occupied) L.zoned.Add(Key8(p.x, p.y));
                        if (zi == 0) { if (!occupied && !blocked && onCity) L.freeCells++; continue; }
                        var c = ClassOfZone(zi);
                        int ci = (int)c;
                        L.zonedCells[ci]++;
                        if (!occupied && !blocked) L.empty[ci]++;
                        if (c != ZoneClass.None && seen[ci].Add(Key16(p.x, p.y))) L.Of(c).Add(p);
                    }
                }
            // Buildings that pollute (coal plants, landfills, sewage, industry).
            var bq = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using (var ents = bq.ToEntityArray(Allocator.Temp))
                foreach (var b in ents)
                {
                    var pf = em.GetComponentData<PrefabRef>(b).m_Prefab;
                    bool dirty = em.HasComponent<GarbageFacilityData>(pf) || em.HasComponent<SewageOutletData>(pf)
                        || em.HasComponent<PowerPlantData>(pf) && !em.HasComponent<WindPoweredData>(pf) && !em.HasComponent<SolarPoweredData>(pf);
                    if (!dirty && em.HasComponent<PollutionData>(pf) && !em.HasComponent<SpawnableBuildingData>(pf))
                    {
                        var pd = em.GetComponentData<PollutionData>(pf);
                        dirty = pd.m_GroundPollution + pd.m_AirPollution > 0f;
                    }
                    if (!dirty) continue;
                    var t = em.GetComponentData<Game.Objects.Transform>(b).m_Position;
                    L.polluters.Add(new Vector2(t.x, t.z));
                }
            // Open road ends of the city's roads.
            var nq = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using (var nodes = nq.ToEntityArray(Allocator.Temp))
                foreach (var n in nodes)
                {
                    var ce = em.GetBuffer<ConnectedEdge>(n, true);
                    if (ce.Length != 1 || !em.HasComponent<Road>(ce[0].m_Edge)) continue;
                    if (mainRoads != null && !mainRoads.Contains(ce[0].m_Edge)) continue;
                    var np = em.GetComponentData<Node>(n).m_Position;
                    L.roadEnds.Add(new Vector2(np.x, np.z));
                }
            if (L.homes.Count > 0)
            {
                var sum = Vector2.zero;
                foreach (var h in L.homes) sum += h;
                L.centre = sum / L.homes.Count;
            }
            else
            {
                var pts = RoadPoints();
                // No homes yet: the middle of the roads on your own land (a new city's roads run
                // off to the highway, far outside it).
                var sum = Vector2.zero; int n = 0;
                foreach (var rp in pts) if (Owned(rp.p)) { sum += rp.p; n++; }
                if (n == 0) foreach (var rp in pts) { sum += rp.p; n++; }
                L.centre = n > 0 ? sum / n : Position;
            }
            return L;
        }

        // Whether land is yours (cached in 64 meter squares for a few seconds).
        private readonly Dictionary<long, bool> ownedCache = new Dictionary<long, bool>();
        private float ownedCacheAt;
        public bool Owned(Vector2 p)
        {
            if (Time.realtimeSinceStartup - ownedCacheAt > 5f) { ownedCache.Clear(); ownedCacheAt = Time.realtimeSinceStartup; }
            long k = ((long)Mathf.FloorToInt(p.x / 64f) << 32) ^ (uint)Mathf.FloorToInt(p.y / 64f);
            if (ownedCache.TryGetValue(k, out var o)) return o;
            var reader = MapReader.Instance;
            o = reader == null || reader.OwnsLand(new Vector2(Mathf.Floor(p.x / 64f) * 64f + 32f, Mathf.Floor(p.y / 64f) * 64f + 32f)) != false;
            ownedCache[k] = o;
            return o;
        }

        // ------------------------------------------------------------------ jobs: queue and common steps

        // Further skills to run once the current job is done ("Do what the city needs").
        private readonly Queue<Action> skillQueue = new Queue<Action>();
        public bool JobRunning => auto != null || zoneJob != null || lineJob != null || clearJob != null || tileJob != null || pendingSteps != null;

        public void EnqueueSkill(Action start)
        {
            skillQueue.Enqueue(start);
            if (!JobRunning && autoQueue.Count == 0 && autoNextFrame < 0) autoNextFrame = Time.frameCount + 2;
        }

        private void NextSkillSoon()
        {
            if (autoQueue.Count > 0 || skillQueue.Count > 0) autoNextFrame = Time.frameCount + 8;
        }

        private void StopAllJobs()
        {
            autoQueue.Clear();
            skillQueue.Clear();
        }

        private void ToolOff()
        {
            // The game may switch tools again a frame or two later: say nothing about it.
            toolQuietUntil = Time.frameCount + 30;
            if (toolSystem.activeTool != defaultTool) { toolSystem.activeTool = defaultTool; lastTool = defaultTool; lastPrefab = null; }
        }
        private int toolQuietUntil = -1;

        private bool UseTool(Entity prefabEntity)
        {
            if (!prefabs.TryGetPrefab<PrefabBase>(prefabEntity, out var prefab)) return false;
            ToolOff();
            if (!toolSystem.ActivatePrefabTool(prefab)) return false;
            if (toolSystem.activeTool is NetToolSystem nt) nt.mode = NetToolSystem.Mode.Straight;
            lastTool = toolSystem.activeTool; lastPrefab = toolSystem.activePrefab;
            hinted.Add(toolSystem.activeTool?.toolID ?? "");
            return true;
        }

        // A few frames at the spot, with the camera there, before the game's tool has tried it.
        private bool Settled(ref int wait, ref int stable, int need = 3)
        {
            if (wait > 0) { wait--; return false; }
            if (!centered) { stable = 0; return false; }
            return ++stable >= need;
        }

        // A piece of this net within 6 meters of the point (pieces can be merged, so counting them can miss).
        private bool NetAt(Vector2 p, Entity prefab)
        {
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Curve>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var e in list)
                {
                    if (em.GetComponentData<PrefabRef>(e).m_Prefab != prefab) continue;
                    foreach (var pt in EdgePoints(e, 4f)) if ((pt - p).sqrMagnitude < 36f) return true;
                }
            return false;
        }

        private int CountEdgesOf(Entity prefab)
        {
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            int n = 0;
            using (var list = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                foreach (var p in list) if (p.m_Prefab == prefab) n++;
            return n;
        }

        // ------------------------------------------------------------------ zoning

        public class ZoneNeed
        {
            public ZoneClass kind;
            public string name;            // "homes", "shops", "industry", "offices"
            public Entity prefab;          // the zone to paint
            public string zoneTitle;
            public int demand;             // 0 to 100
            public int empty;              // zoned cells of this kind with nothing built yet
            public int blocks;             // how many blocks to zone now (0: not needed)
            public bool locked;
            public bool recent;            // zoned by the helper a moment ago
            public ZoneWhere where = ZoneWhere.Best;
            public string onStreet;        // for ZoneWhere.Street
            public HashSet<Entity> onEdges; // only along these streets (a grid just built)
            public Vector2 point;           // for ZoneWhere.NearPoint
        }

        /// <summary>Where to zone: where the kind fits best, nearest the cursor, or along the street at the cursor.</summary>
        public enum ZoneWhere { Best, NearCursor, Street, NearPoint }
        private static readonly Dictionary<ZoneClass, float> recentlyZoned = new Dictionary<ZoneClass, float>();

        /// <summary>What the city asks for, kind by kind, and how much to zone for it.</summary>
        public List<ZoneNeed> ZoneNeeds(out int freeCells)
        {
            var list = new List<ZoneNeed>();
            freeCells = 0;
            var main = MainNetwork(RoadQuery());
            var L = MakeLayout(main);
            freeCells = L.freeCells;
            var res = world.GetExistingSystemManaged<ResidentialDemandSystem>();
            var com = world.GetExistingSystemManaged<CommercialDemandSystem>();
            var ind = world.GetExistingSystemManaged<IndustrialDemandSystem>();
            var zones = menu.Assets(p => em.HasComponent<ZoneData>(p));
            ZoneNeed Make(ZoneClass c, string name, int demand, Func<BuildMenu.Asset, bool> pick)
            {
                var n = new ZoneNeed { kind = c, name = name, demand = demand, empty = L.empty[(int)c] };
                var mine = zones.FindAll(a => ClassOfZonePrefab(a.entity) == c);
                var best = mine.Find(a => !a.locked && pick(a));
                if (best.entity == Entity.Null) best = mine.Find(a => !a.locked);
                if (best.entity == Entity.Null) { n.locked = true; return n; }
                n.prefab = best.entity; n.zoneTitle = best.title;
                // How many blocks (one side of one street): more for stronger demand, none when
                // plenty is zoned and still empty.
                int want = demand >= 67 ? 3 : demand >= 34 ? 2 : demand > 0 ? 1 : 0;
                if (n.empty >= 150) want = 0;
                else if (n.empty >= 60) want = Math.Min(want, 1);
                if (demand < 34 && n.empty >= 20) want = 0;
                // Demand takes a while to follow new zoning: not again straight away.
                if (recentlyZoned.TryGetValue(c, out var at) && Time.realtimeSinceStartup - at < 180f) { want = 0; n.recent = true; }
                n.blocks = want;
                return n;
            }
            if (res != null)
            {
                var r = res.buildingDemand;
                // The density the city wants most; low density when it is all the same.
                int best = r.x; string dens = "Low";
                if (r.y > best + 10) { best = r.y; dens = "Medium"; }
                if (r.z > best + 10) { best = r.z; dens = "High"; }
                var homes = Make(ZoneClass.Homes, "homes", best, a => a.title.IndexOf(dens + " Density", StringComparison.OrdinalIgnoreCase) >= 0 && a.title.IndexOf("Rent", StringComparison.OrdinalIgnoreCase) < 0);
                if (homes.prefab != Entity.Null && homes.zoneTitle.IndexOf(dens, StringComparison.OrdinalIgnoreCase) < 0 && dens != "Low")
                {
                    // That density is locked: low density, with the low density demand.
                    homes = Make(ZoneClass.Homes, "homes", r.x, a => a.title.IndexOf("Low Density", StringComparison.OrdinalIgnoreCase) >= 0 && a.title.IndexOf("Rent", StringComparison.OrdinalIgnoreCase) < 0);
                }
                list.Add(homes);
            }
            if (com != null) list.Add(Make(ZoneClass.Shops, "shops", com.buildingDemand, a => a.title.IndexOf("Low", StringComparison.OrdinalIgnoreCase) >= 0));
            if (ind != null)
            {
                list.Add(Make(ZoneClass.Industry, "industry", Math.Max(ind.industrialBuildingDemand, ind.storageBuildingDemand), a => a.title.IndexOf("Manufactur", StringComparison.OrdinalIgnoreCase) >= 0));
                list.Add(Make(ZoneClass.Offices, "offices", ind.officeBuildingDemand, a => a.title.IndexOf("Low", StringComparison.OrdinalIgnoreCase) >= 0));
            }
            return list;
        }

        private class ZoneItem
        {
            public Entity prefab;
            public string zoneTitle, name, street;
            public ushort zoneIndex;
            public Entity block;
            public Vector2 a, b;
            public int before, free;
            public string unit;            // the street side it is on: pieces of one side are zoned together
            public bool remove;            // taking zoning away (right mouse button)
        }

        private class ZoneJob
        {
            public List<ZoneItem> items = new List<ZoneItem>();
            public int i = -1, step, wait, stable, tries, checkAt;
            public Vector2 origin;
            public readonly Dictionary<string, int> zonedBy = new Dictionary<string, int>();
            public readonly List<string> streets = new List<string>();
            public readonly HashSet<string> saidUnits = new HashSet<string>();
            public bool streetTried;
            public List<ZoneNeed> needs;
        }
        private ZoneJob zoneJob;

        // The blocks (one side of a street piece) to zone for a kind, best first: homes together and
        // away from industry and pollution, shops near the homes and other shops, industry with
        // industry and away from homes, offices near shops and homes.
        private List<ZoneItem> PlanZoning(ZoneNeed need, int count, Layout L, HashSet<Entity> main, HashSet<Entity> used)
        {
            var cands = new List<(ZoneItem item, float score)>();
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Zones.Block>(), ComponentType.ReadOnly<Game.Zones.Cell>(), ComponentType.ReadOnly<Owner>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            ushort zoneIndex = em.HasComponent<ZoneData>(need.prefab) ? em.GetComponentData<ZoneData>(need.prefab).m_ZoneType.m_Index : (ushort)0;
            var mine = L.Of(need.kind);
            using (var blocks = q.ToEntityArray(Allocator.Temp))
                foreach (var be in blocks)
                {
                    if (used.Contains(be)) continue;
                    var road = em.GetComponentData<Owner>(be).m_Owner;
                    if (main != null && !main.Contains(road)) continue;
                    if (need.where == ZoneWhere.Street && MapReader.Instance?.StreetOf(road) != need.onStreet) continue;
                    if (need.onEdges != null && !need.onEdges.Contains(road)) continue;
                    var block = em.GetComponentData<Game.Zones.Block>(be);
                    var cells = em.GetBuffer<Game.Zones.Cell>(be, true);
                    int visible = 0, free = 0, x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
                    for (int i = 0; i < cells.Length; i++)
                    {
                        var c = cells[i];
                        if ((c.m_State & Game.Zones.CellFlags.Visible) == 0) continue;
                        visible++;
                        if (c.m_Zone.m_Index != 0 || (c.m_State & (Game.Zones.CellFlags.Occupied | Game.Zones.CellFlags.Blocked)) != 0) continue;
                        free++;
                        int cx = i % block.m_Size.x, cy = i / block.m_Size.x;
                        x0 = Math.Min(x0, cx); x1 = Math.Max(x1, cx); y0 = Math.Min(y0, cy); y1 = Math.Max(y1, cy);
                    }
                    // Mostly free pieces only. The game cuts a street side into several pieces; they are
                    // put together below, so a "block" is one side of a street between two crossings.
                    if (need.where == ZoneWhere.Street ? free < 2 : free < 2 || free < visible * 3 / 4) continue;
                    string unit;
                    {
                        var bz = em.GetComponentData<Curve>(road).m_Bezier;
                        var ea = new Vector2(bz.a.x, bz.a.z); var ev = new Vector2(bz.d.x, bz.d.z) - ea;
                        var rel = new Vector2(block.m_Position.x, block.m_Position.z) - (ea + ev / 2f);
                        unit = road.Index + ":" + road.Version + (ev.x * rel.y - ev.y * rel.x >= 0f ? "L" : "R");
                    }
                    var pa = Game.Zones.ZoneUtils.GetCellPosition(block, new Unity.Mathematics.int2(x0, y0));
                    var pb = Game.Zones.ZoneUtils.GetCellPosition(block, new Unity.Mathematics.int2(x1, y1));
                    var centre = new Vector2(block.m_Position.x, block.m_Position.z);
                    float dHomes = L.homes.Count > 0 ? NearestOf(L.homes, centre) : Vector2.Distance(centre, L.centre);
                    float dInd = L.industry.Count > 0 ? NearestOf(L.industry, centre) : float.MaxValue;
                    float dDirty = L.polluters.Count > 0 ? NearestOf(L.polluters, centre) : float.MaxValue;
                    float dShops = L.shops.Count > 0 ? NearestOf(L.shops, centre) : dHomes;
                    float dMine = mine.Count > 0 ? NearestOf(mine, centre) : float.MaxValue;
                    float score;
                    switch (need.kind)
                    {
                        case ZoneClass.Homes:
                            score = (mine.Count > 0 ? dMine : Vector2.Distance(centre, L.centre))
                                + Mathf.Max(0f, 220f - dInd) * 5f + Mathf.Max(0f, 220f - dDirty) * 4f;
                            break;
                        case ZoneClass.Shops:
                            score = dHomes * 0.6f + dShops * 0.4f + Mathf.Max(0f, 150f - dInd) * 3f;
                            break;
                        case ZoneClass.Industry:
                            score = (mine.Count > 0 ? dMine : Mathf.Abs(dHomes - 300f))
                                + (L.homes.Count > 0 ? Mathf.Max(0f, 220f - dHomes) * 5f : 0f);
                            break;
                        default:
                            score = dShops * 0.5f + dHomes * 0.5f + Mathf.Max(0f, 150f - dInd) * 2f;
                            break;
                    }
                    // A street looks better with the same kind on both sides: the cells across it.
                    // (Row 0 or the last row is the one on the road: the Roadside cells.)
                    bool row0Road = false;
                    for (int cx = 0; cx < block.m_Size.x && cx < cells.Length; cx++) if ((cells[cx].m_State & Game.Zones.CellFlags.Roadside) != 0) { row0Road = true; break; }
                    var p0 = Game.Zones.ZoneUtils.GetCellPosition(block, new Unity.Mathematics.int2(0, 0));
                    var toRow0 = new Vector2(p0.x, p0.z) - centre;
                    var dirV = block.m_Direction.ToV2();
                    if (Vector2.Dot(toRow0, dirV) < 0f) dirV = -dirV;              // dirV now points at row 0
                    if (!row0Road) dirV = -dirV;                                     // ... and now at the road
                    var across = centre + dirV * (block.m_Size.y * 8f + 16f);
                    foreach (ZoneClass other in new[] { ZoneClass.Homes, ZoneClass.Shops, ZoneClass.Industry, ZoneClass.Offices })
                    {
                        float d = NearestOf(L.Of(other), across);
                        if (d < 24f) score += other == need.kind ? -60f : (Clash(need.kind, other) ? 400f : 60f);
                    }
                    // You chose the place: nearest the cursor first.
                    if (need.where != ZoneWhere.Best) score = Vector2.Distance(centre, need.where == ZoneWhere.NearPoint ? need.point : Position);
                    cands.Add((new ZoneItem
                    {
                        prefab = need.prefab, zoneTitle = need.zoneTitle, name = need.name, zoneIndex = zoneIndex, block = be,
                        a = new Vector2(pa.x, pa.z), b = new Vector2(pb.x, pb.z), street = MapReader.Instance?.StreetOf(road), free = free, unit = unit,
                    }, score));
                }
            cands.Sort((x, y) => x.score.CompareTo(y.score));
            var result = new List<ZoneItem>();
            var units = new HashSet<string>();
            foreach (var c in cands)
            {
                if (units.Count >= count) break;
                if (units.Contains(c.item.unit)) continue;
                // The whole street side: all its pieces, if there is enough of it.
                var members = cands.FindAll(o => o.item.unit == c.item.unit);
                int total = 0; foreach (var m in members) total += m.item.free;
                if (need.where != ZoneWhere.Street && total < 16) continue;
                units.Add(c.item.unit);
                foreach (var m in members) { result.Add(m.item); used.Add(m.item.block); }
                var mid = (c.item.a + c.item.b) / 2f;
                Log.Write("ZONE plan " + need.name + " at " + mid + " score " + Mathf.RoundToInt(c.score) + ", " + members.Count + " pieces, " + total + " free cells, nearest homes " + Mathf.RoundToInt(NearestOf(L.homes, mid)) + ", industry " + Mathf.RoundToInt(NearestOf(L.industry, mid)) + ", pollution " + Mathf.RoundToInt(NearestOf(L.polluters, mid)));
                // The next block of this kind goes next to this one.
                mine.Add(mid);
            }
            return result;
        }

        private static string Cap1(string t) => string.IsNullOrEmpty(t) ? t : char.ToUpperInvariant(t[0]) + t.Substring(1);

        private int ZonedAny(Entity block)
        {
            if (!em.Exists(block) || !em.HasBuffer<Game.Zones.Cell>(block)) return 0;
            var cells = em.GetBuffer<Game.Zones.Cell>(block, true);
            int n = 0;
            for (int i = 0; i < cells.Length; i++) if (cells[i].m_Zone.m_Index != 0 && (cells[i].m_State & Game.Zones.CellFlags.Visible) != 0) n++;
            return n;
        }

        /// <summary>The street nearest the cursor (within 48 meters), or null.</summary>
        public string StreetAtCursor()
        {
            float best = 48f * 48f; Entity bestE = Entity.Null;
            using (var list = RoadQuery().ToEntityArray(Allocator.Temp))
                foreach (var e in list)
                    foreach (var p in EdgePoints(e, 8f))
                    {
                        float d = (p - Position).sqrMagnitude;
                        if (d < best) { best = d; bestE = e; }
                    }
            return bestE == Entity.Null ? null : MapReader.Instance?.StreetOf(bestE);
        }

        /// <summary>Every zone of a kind the build menu has, unlocked ones first.</summary>
        public List<BuildMenu.Asset> ZoneTypes(ZoneClass kind)
        {
            var list = menu.Assets(p => em.HasComponent<ZoneData>(p) && ClassOfZonePrefab(p) == kind);
            list.Sort((a, b) => a.locked.CompareTo(b.locked));
            return list;
        }

        /// <summary>Zone a chosen zone: how many blocks, and where.</summary>
        public void ZoneChoice(Entity prefab, string title, ZoneClass kind, string name, int blocks, ZoneWhere where)
        {
            string street = null;
            if (where == ZoneWhere.Street)
            {
                street = StreetAtCursor();
                if (street == null) { Speech.Say("No street at the cursor; move the cursor onto or beside one", false); return; }
            }
            var need = new ZoneNeed { kind = kind, name = name, prefab = prefab, zoneTitle = title, blocks = blocks, where = where, onStreet = street };
            // A new street only for "where it fits best"; you chose the other places yourself.
            StartZoning(new List<ZoneNeed> { need }, where != ZoneWhere.Best);
        }

        /// <summary>Take the zoning off the block at the cursor, or all along the street at the cursor.</summary>
        public void StartDezone(bool wholeStreet) => StartDezone(wholeStreet, null);

        /// <summary>With a kind: that kind's zoning everywhere in the city (or along the street).</summary>
        public void StartDezone(bool wholeStreet, ZoneClass? kind, bool everywhere = false)
        {
            if (JobRunning) { EnqueueSkill(() => StartDezone(wholeStreet, kind, everywhere)); return; }
            if (everywhere) wholeStreet = false;
            string street = everywhere ? null : StreetAtCursor();
            if (wholeStreet && street == null) { Speech.Say("No street at the cursor", false); NextSkillSoon(); return; }
            var zs0 = world.GetExistingSystemManaged<Game.Prefabs.ZoneSystem>();
            var kindOf = new Dictionary<ushort, bool>();
            bool Wanted(ushort zi)
            {
                if (kind == null) return true;
                if (kindOf.TryGetValue(zi, out var w)) return w;
                Entity zp0 = Entity.Null;
                try { zp0 = zs0.GetPrefab(new Game.Zones.ZoneType { m_Index = zi }); } catch { }
                w = zp0 != Entity.Null && ClassOfZonePrefab(zp0) == kind.Value;
                kindOf[zi] = w;
                return w;
            }
            var zs = world.GetExistingSystemManaged<Game.Prefabs.ZoneSystem>();
            var items = new List<(ZoneItem it, float d)>();
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Zones.Block>(), ComponentType.ReadOnly<Game.Zones.Cell>(), ComponentType.ReadOnly<Owner>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using (var blocks = q.ToEntityArray(Allocator.Temp))
                foreach (var be in blocks)
                {
                    var road = em.GetComponentData<Owner>(be).m_Owner;
                    if (wholeStreet && MapReader.Instance?.StreetOf(road) != street) continue;
                    var block = em.GetComponentData<Game.Zones.Block>(be);
                    var cells = em.GetBuffer<Game.Zones.Cell>(be, true);
                    int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1; ushort zi = 0;
                    for (int i = 0; i < cells.Length; i++)
                    {
                        var c = cells[i];
                        if ((c.m_State & Game.Zones.CellFlags.Visible) == 0 || c.m_Zone.m_Index == 0) continue;
                        if (!Wanted(c.m_Zone.m_Index)) continue;
                        zi = c.m_Zone.m_Index;
                        int cx = i % block.m_Size.x, cy = i / block.m_Size.x;
                        x0 = Math.Min(x0, cx); x1 = Math.Max(x1, cx); y0 = Math.Min(y0, cy); y1 = Math.Max(y1, cy);
                    }
                    if (x1 < 0) continue;
                    if (!wholeStreet && !everywhere)
                    {
                        // The block the cursor is in.
                        var ci = Game.Zones.ZoneUtils.GetCellIndex(block, new Unity.Mathematics.float2(x, z));
                        if (ci.x < 0 || ci.y < 0 || ci.x >= block.m_Size.x || ci.y >= block.m_Size.y) continue;
                    }
                    var pa = Game.Zones.ZoneUtils.GetCellPosition(block, new Unity.Mathematics.int2(x0, y0));
                    var pb = Game.Zones.ZoneUtils.GetCellPosition(block, new Unity.Mathematics.int2(x1, y1));
                    Entity zp = Entity.Null;
                    try { zp = zs.GetPrefab(new Game.Zones.ZoneType { m_Index = zi }); } catch { }
                    if (zp == Entity.Null) continue;
                    var centre = new Vector2(block.m_Position.x, block.m_Position.z);
                    items.Add((new ZoneItem { prefab = zp, zoneTitle = "zone", name = "zoning", zoneIndex = zi, block = be, a = new Vector2(pa.x, pa.z), b = new Vector2(pb.x, pb.z), street = MapReader.Instance?.StreetOf(road), remove = true }, Vector2.Distance(centre, Position)));
                }
            string kindWords = kind == null ? "" : ZoneClassWords(kind.Value) + " ";
            if (items.Count == 0)
            {
                Speech.Say(everywhere ? "No " + kindWords + "zoning in the city" : wholeStreet ? "No " + kindWords + "zoning along " + street : "No " + kindWords + "zoning at the cursor", false);
                NextSkillSoon();
                return;
            }
            items.Sort((p, r) => p.d.CompareTo(r.d));
            var job = new ZoneJob { origin = Position, streetTried = true };
            foreach (var i in items) { job.items.Add(i.it); if (!wholeStreet && !everywhere) break; }
            zoneJob = job;
            Speech.Say("Taking the " + kindWords + "zoning off " + (everywhere ? job.items.Count + " blocks in the city" : wholeStreet ? job.items.Count + " blocks along " + street : "the block at the cursor") + ". Buildings standing on it will leave. Any key stops", false);
            NextZoneItem();
        }
        private static bool Clash(ZoneClass a, ZoneClass b) =>
            a == ZoneClass.Homes && b == ZoneClass.Industry || a == ZoneClass.Industry && b == ZoneClass.Homes;

        /// <summary>Zone what these needs ask for. With no room left, a new street is built first.</summary>
        public void StartZoning(List<ZoneNeed> needs) => StartZoning(needs, false);

        private void StartZoning(List<ZoneNeed> needs, bool streetTried)
        {
            if (JobRunning) { EnqueueSkill(() => StartZoning(needs, streetTried)); return; }
            var main = MainNetwork(RoadQuery());
            var L = MakeLayout(main);
            var used = new HashSet<Entity>();
            var job = new ZoneJob { origin = Position, needs = needs, streetTried = streetTried };
            int short_ = 0;
            ZoneNeed shortOf = null;
            foreach (var n in needs)
            {
                if (n.prefab == Entity.Null || n.blocks <= 0) continue;
                var items = PlanZoning(n, n.blocks, L, main, used);
                job.items.AddRange(items);
                int got = Units(items);
                if (got < n.blocks) { short_ += n.blocks - got; if (shortOf == null) shortOf = n; }
            }
            if (short_ > 0 && !streetTried)
            {
                // No room: a new street for the first kind that ran short, then zoning again.
                Speech.Say("Not enough free land beside the roads for " + shortOf.name + ". Building a new street first", false);
                var kind = shortOf.kind;
                StartStreet(kind, ok => StartZoning(needs, true));
                return;
            }
            if (job.items.Count == 0)
            {
                Speech.Say(short_ > 0 ? "No free land beside the roads to zone. Build more streets: Tab, Roads" : "Nothing needs zoning now", false);
                NextSkillSoon();
                return;
            }
            zoneJob = job;
            Speech.Say("Zoning " + string.Join(", ", NeedWords(job.items)) + ". Any key stops", false);
            NextZoneItem();
        }

        private static int Units(List<ZoneItem> items)
        {
            var u = new HashSet<string>();
            foreach (var it in items) u.Add(it.unit ?? it.block.Index.ToString());
            return u.Count;
        }

        private static List<string> NeedWords(List<ZoneItem> items)
        {
            var counts = new Dictionary<string, int>();
            var order = new List<string>();
            var seen = new HashSet<string>();
            foreach (var it in items)
            {
                if (!counts.ContainsKey(it.name)) { counts[it.name] = 0; order.Add(it.name); }
                if (seen.Add(it.name + "|" + (it.unit ?? it.block.Index.ToString()))) counts[it.name]++;
            }
            return order.ConvertAll(n => n + ", " + counts[n] + (counts[n] == 1 ? " block" : " blocks"));
        }

        private void NextZoneItem()
        {
            var job = zoneJob;
            job.i++;
            if (job.i >= job.items.Count) { FinishZoning(); return; }
            var it = job.items[job.i];
            if (!(toolSystem.activeTool is ZoneToolSystem) || toolSystem.activePrefab == null || prefabs.GetEntity(toolSystem.activePrefab) != it.prefab)
            {
                if (!UseTool(it.prefab)) { Speech.Say("Can't use the " + it.zoneTitle + " zone", false); FinishZoning(); return; }
            }
            if (toolSystem.activeTool is ZoneToolSystem zt) zt.mode = ZoneToolSystem.Mode.Marquee;
            it.before = it.remove ? ZonedAny(it.block) : ZonedIn(it.block, it.zoneIndex);
            x = it.a.x; z = it.a.y;
            job.step = 0; job.wait = 4; job.stable = 0; job.tries = 0;
        }

        private int ZonedIn(Entity block, ushort zoneIndex)
        {
            if (!em.Exists(block) || !em.HasBuffer<Game.Zones.Cell>(block)) return 0;
            var cells = em.GetBuffer<Game.Zones.Cell>(block, true);
            int n = 0;
            for (int i = 0; i < cells.Length; i++) if (cells[i].m_Zone.m_Index == zoneIndex && (cells[i].m_State & Game.Zones.CellFlags.Visible) != 0) n++;
            return n;
        }

        private void ZoneStep(Keyboard kb)
        {
            var job = zoneJob;
            if (kb.anyKey.wasPressedThisFrame)
            {
                if (buttonDown) QueueMouse(false);
                SetRightButton(false);
                StopAllJobs();
                job.items.RemoveRange(job.i, job.items.Count - job.i);
                FinishZoning("Stopped. ");
                return;
            }
            if (!(toolSystem.activeTool is ZoneToolSystem)) { FinishZoning("The zone tool was switched off. "); return; }
            var it = job.items[job.i];
            switch (job.step)
            {
                case 0:   // at the first corner: press
                    if (!Settled(ref job.wait, ref job.stable, 3)) return;
                    if (it.remove) SetRightButton(true); else QueueMouse(true);
                    x = it.b.x; z = it.b.y;
                    job.step = 1; job.wait = 5; job.stable = 0;
                    return;
                case 1:   // at the other corner: let go
                    if (!Settled(ref job.wait, ref job.stable, 3)) return;
                    if (it.remove) SetRightButton(false); else QueueMouse(false);
                    job.step = 2; job.checkAt = Time.frameCount + 20;
                    return;
                default:  // what it zoned
                    if (Time.frameCount < job.checkAt) return;
                    int d = it.remove ? it.before - ZonedAny(it.block) : ZonedIn(it.block, it.zoneIndex) - it.before;
                    if (!it.remove) Log.Write("ZONE block " + it.a + " to " + it.b + ": zoned " + d + " of " + it.free + " free cells" + (job.tries > 0 ? " (again)" : ""));
                    // Less than half of it: the drag may have ended early. Once more, from the start.
                    if (!it.remove && it.free > 0 && d < it.free / 2 && job.tries < 1)
                    {
                        job.tries++;
                        x = it.a.x; z = it.a.y;
                        job.step = 0; job.wait = 6; job.stable = 0;
                        return;
                    }
                    if (d > 0 && it.remove)
                    {
                        job.zonedBy["removed"] = (job.zonedBy.TryGetValue("removed", out var rn) ? rn : 0) + d;
                        if (it.street != null && !job.streets.Contains(it.street)) job.streets.Add(it.street);
                    }
                    else if (d > 0)
                    {
                        recentlyZoned[ClassOfZonePrefab(it.prefab)] = Time.realtimeSinceStartup;
                        job.zonedBy[it.name] = (job.zonedBy.TryGetValue(it.name, out var n) ? n : 0) + d;
                        var mid = (it.a + it.b) / 2f;
                        string where = (it.street != null ? it.street + " " : "") + Mathf.RoundToInt(Vector2.Distance(job.origin, mid)) + " meters " + Text.Compass(mid.x - job.origin.x, mid.y - job.origin.y);
                        // One line per street side, not per piece of it.
                        if (it.unit == null || job.saidUnits.Add(it.unit)) job.streets.Add(it.name + " on " + where);
                    }
                    else Log.Write("ZONE nothing zoned in block at " + it.a + " to " + it.b);
                    NextZoneItem();
                    return;
            }
        }

        private void FinishZoning(string prefix = "")
        {
            var job = zoneJob;
            zoneJob = null;
            ToolOff();
            var parts = new List<string>();
            foreach (var kv in job.zonedBy) parts.Add(kv.Key == "removed" ? "took the zoning off " + kv.Value + " cells" : kv.Value + " cells of " + kv.Key);
            bool removing = job.items.Count > 0 && job.items[0].remove;
            string msg = parts.Count == 0 ? prefix + (removing ? "No zoning was taken off" : "Nothing was zoned") : prefix + (removing ? Cap1(string.Join(", ", parts)) : "Zoned " + string.Join(", ", parts))
                + (job.streets.Count > 0 ? ": " + string.Join("; ", job.streets.GetRange(0, Math.Min(6, job.streets.Count))) : "");
            x = job.origin.x; z = job.origin.y;
            Speech.Say(msg + ". The cursor is back where you were", false);
            NextSkillSoon();
        }

        // ------------------------------------------------------------------ lines: power lines, pipes, roads

        public class Seg
        {
            public Entity prefab;
            public string what;            // "power line", "water pipe", "road"
            public Vector2 a, b;
            public bool retried;
        }

        private class LineJob
        {
            public List<Seg> segs;
            public string title;
            public int i = -1, step, wait, stable, tries, checkFrom, checkUntil, before;
            public Vector2 origin;
            public readonly List<string> built = new List<string>();
            public readonly List<string> failed = new List<string>();
            public Action<bool> done;
            public bool stayAtEnd;
            public int moneyStart = -1;
            public bool quietFailure;
        }
        private LineJob lineJob;

        /// <summary>Draws each piece with the game's tool: start, end, and a check that it is there.</summary>
        public void StartLines(string title, List<Seg> segs, Action<bool> done = null, bool stayAtEnd = false, bool ok = false, bool quietFailure = false)
        {
            if (JobRunning) { EnqueueSkill(() => StartLines(title, segs, done, stayAtEnd, ok, quietFailure)); return; }
            lineJob = new LineJob { segs = segs, title = title, origin = Position, done = done, stayAtEnd = stayAtEnd, moneyStart = Money(), quietFailure = quietFailure };
            Speech.Say(title + ". Any key stops", false);
            NextSeg();
        }

        private void NextSeg()
        {
            var job = lineJob;
            job.i++;
            if (job.i >= job.segs.Count) { FinishLines(); return; }
            var s = job.segs[job.i];
            if (!UseTool(s.prefab)) { job.failed.Add(s.what + ": can't use that tool"); NextSeg(); return; }
            x = s.a.x; z = s.a.y;
            job.step = 0; job.wait = 4; job.stable = 0; job.tries = 0;
        }

        private void LineStep(Keyboard kb)
        {
            var job = lineJob;
            if (kb.anyKey.wasPressedThisFrame) { StopAllJobs(); job.segs.RemoveRange(job.i, job.segs.Count - job.i); FinishLines("Stopped. "); return; }
            if (!(toolSystem.activeTool is NetToolSystem)) { FinishLines("The tool was switched off. "); return; }
            var s = job.segs[job.i];
            if (job.step < 2)
            {
                if (!Settled(ref job.wait, ref job.stable, 3)) return;
                if (!ToolAimsAtCursor()) { if (++job.tries > 120) { job.failed.Add(s.what + ": the tool did not aim there"); NextSeg(); } return; }
            }
            switch (job.step)
            {
                case 0:   // the start
                    Click();
                    x = s.b.x; z = s.b.y;
                    job.step = 1; job.wait = 5; job.stable = 0; job.tries = 0;
                    return;
                case 1:   // the end, if the game takes it
                    string why = ErrorReasons();
                    if (!tempErrorQuery.IsEmptyIgnoreFilter || why != null)
                    {
                        job.failed.Add(s.what + ": " + (why ?? "the game would not take it"));
                        NextSeg();
                        return;
                    }
                    job.before = CountEdgesOf(s.prefab);
                    Click();
                    job.step = 2; job.checkFrom = Time.frameCount + 15; job.checkUntil = Time.frameCount + 60;
                    return;
                default:  // really built?
                    if (Time.frameCount < job.checkFrom) return;
                    if (CountEdgesOf(s.prefab) > job.before || NetAt((s.a + s.b) / 2f, s.prefab))
                    {
                        job.built.Add(s.what + " " + Mathf.RoundToInt(Vector2.Distance(s.a, s.b)) + " meters");
                        NextSeg();
                    }
                    else if (Time.frameCount > job.checkUntil)
                    {
                        // Once more from the start: a click can miss.
                        if (!s.retried) { s.retried = true; job.i--; NextSeg(); }
                        else { job.failed.Add(s.what + ": nothing was built"); Log.Write("LINES piece not built: " + s.a + " to " + s.b); NextSeg(); }
                    }
                    return;
            }
        }

        private void FinishLines(string prefix = "")
        {
            var job = lineJob;
            lineJob = null;
            releaseFrame = Math.Max(releaseFrame, Time.frameCount + 2);
            ToolOff();
            bool ok = job.built.Count > 0 && job.failed.Count == 0;
            string msg = prefix + (job.built.Count > 0 ? "Built " + string.Join(", ", job.built) : "Nothing was built")
                + (job.failed.Count > 0 ? ". Could not build " + string.Join("; ", job.failed) : "");
            int now = Money();
            if (job.moneyStart >= 0 && now >= 0 && job.moneyStart > now) msg += ". Cost " + (job.moneyStart - now).ToString("N0", CultureInfo.InvariantCulture) + "; " + now.ToString("N0", CultureInfo.InvariantCulture) + " left";
            if (!(job.stayAtEnd && job.built.Count > 0)) { x = job.origin.x; z = job.origin.y; }
            if (ok || !job.quietFailure) Speech.Say(msg, false);
            else Log.Write("LINES " + msg);
            MapReader.Instance?.QuietAt(Position);
            job.done?.Invoke(ok);
            NextSkillSoon();
        }

        // ------------------------------------------------------------------ connections

        public class ConnectNeed
        {
            public string utility;          // "power", "water", "sewage"
            public int buildings;
            public string street;           // where the cut-off roads are
            public Vector2 from, to;        // nearest points: connected road, cut-off road
            public float meters;
        }

        // Road pieces joined to each other (not through highways): edge -> its group.
        private Dictionary<Entity, Entity> RoadGroups()
        {
            var parent = new Dictionary<Entity, Entity>();
            Entity Find(Entity n)
            {
                while (parent.TryGetValue(n, out var p) && p != n) { if (parent.TryGetValue(p, out var gp)) parent[n] = gp; n = p; }
                return n;
            }
            var edges = new List<Entity>();
            using (var list = RoadQuery().ToEntityArray(Allocator.Temp))
                foreach (var e in list)
                {
                    string desc = MapReader.Instance?.DescribeEntity(e) ?? "";
                    if (desc.IndexOf("Highway", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var ed = em.GetComponentData<Edge>(e);
                    if (!parent.ContainsKey(ed.m_Start)) parent[ed.m_Start] = ed.m_Start;
                    if (!parent.ContainsKey(ed.m_End)) parent[ed.m_End] = ed.m_End;
                    var ra = Find(ed.m_Start); var rb = Find(ed.m_End);
                    if (ra != rb) parent[ra] = rb;
                    edges.Add(e);
                }
            var group = new Dictionary<Entity, Entity>();
            foreach (var e in edges) group[e] = Find(em.GetComponentData<Edge>(e).m_Start);
            return group;
        }

        private EntityQuery RoadQuery() => em.CreateEntityQuery(new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Curve>() },
            None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
        });

        private List<Vector2> EdgePoints(Entity e, float step)
        {
            var pts = new List<Vector2>();
            var c = em.GetComponentData<Curve>(e);
            int n = Mathf.Clamp(Mathf.CeilToInt(c.m_Length / step), 1, 60);
            for (int i = 0; i <= n; i++)
            {
                var p = Colossal.Mathematics.MathUtils.Position(c.m_Bezier, i / (float)n);
                pts.Add(new Vector2(p.x, p.z));
            }
            return pts;
        }

        /// <summary>
        /// Buildings cut off from power, water or sewage because their roads are not joined to roads
        /// that have it (while other buildings do): one entry per utility and group of roads.
        /// </summary>
        public List<ConnectNeed> ConnectNeeds()
        {
            var result = new List<ConnectNeed>();
            var group = RoadGroups();
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            var good = new[] { new HashSet<Entity>(), new HashSet<Entity>(), new HashSet<Entity>() };      // groups that have it
            var bad = new[] { new Dictionary<Entity, int>(), new Dictionary<Entity, int>(), new Dictionary<Entity, int>() };   // group -> buildings without
            var badEdge = new[] { new Dictionary<Entity, Entity>(), new Dictionary<Entity, Entity>(), new Dictionary<Entity, Entity>() };
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var b in list)
                {
                    var road = em.GetComponentData<Building>(b).m_RoadEdge;
                    if (road == Entity.Null || !group.TryGetValue(road, out var g)) continue;
                    void Note(int u, bool wanted, bool connected)
                    {
                        if (!wanted) return;
                        if (connected) good[u].Add(g);
                        else { bad[u][g] = (bad[u].TryGetValue(g, out var n) ? n : 0) + 1; badEdge[u][g] = road; }
                    }
                    if (em.HasComponent<ElectricityConsumer>(b))
                    {
                        var ec = em.GetComponentData<ElectricityConsumer>(b);
                        Note(0, ec.m_WantedConsumption > 0, ec.electricityConnected);
                    }
                    if (em.HasComponent<ElectricityProducer>(b)) good[0].Add(g);
                    if (em.HasComponent<WaterConsumer>(b))
                    {
                        var wc = em.GetComponentData<WaterConsumer>(b);
                        Note(1, wc.m_WantedConsumption > 0, wc.waterConnected);
                        Note(2, wc.m_WantedConsumption > 0, wc.sewageConnected);
                    }
                    if (em.HasComponent<Game.Buildings.WaterPumpingStation>(b)) good[1].Add(g);
                    if (em.HasComponent<Game.Buildings.SewageOutlet>(b)) good[2].Add(g);
                }
            string[] names = { "power", "water", "sewage" };
            // Points along each group's roads, for the nearest pair.
            var points = new Dictionary<Entity, List<Vector2>>();
            List<Vector2> PointsOf(Entity g)
            {
                if (points.TryGetValue(g, out var l)) return l;
                l = new List<Vector2>();
                foreach (var kv in group) if (kv.Value == g) l.AddRange(EdgePoints(kv.Key, 16f));
                points[g] = l;
                return l;
            }
            for (int u = 0; u < 3; u++)
            {
                if (good[u].Count == 0) continue;         // nothing makes it yet: a building is needed, not a line
                foreach (var kv in bad[u])
                {
                    if (good[u].Contains(kv.Key)) continue;   // the group has it: not a question of joining roads
                    float best = float.MaxValue; Vector2 from = default, to = default;
                    var mine = PointsOf(kv.Key);
                    foreach (var gg in good[u])
                        foreach (var gp in PointsOf(gg))
                            foreach (var bp in mine)
                            {
                                float d = (gp - bp).sqrMagnitude;
                                if (d < best) { best = d; from = gp; to = bp; }
                            }
                    if (best == float.MaxValue) continue;
                    result.Add(new ConnectNeed
                    {
                        utility = names[u], buildings = kv.Value, from = from, to = to, meters = Mathf.Sqrt(best),
                        street = MapReader.Instance?.StreetOf(badEdge[u][kv.Key]),
                    });
                }
            }
            return result;
        }

        // The cheapest unlocked net of a kind: low-voltage power line, water pipe, sewage pipe, road.
        public Entity LinePrefab(string what)
        {
            List<BuildMenu.Asset> list;
            switch (what)
            {
                case "power":
                    list = menu.Assets(p => em.HasComponent<PowerLineData>(p) && (!em.HasComponent<ElectricityConnectionData>(p) || em.GetComponentData<ElectricityConnectionData>(p).m_Voltage == Game.Prefabs.ElectricityConnection.Voltage.Low));
                    list.RemoveAll(a => a.title.IndexOf("High", StringComparison.OrdinalIgnoreCase) >= 0);
                    break;
                case "water":
                    list = menu.Assets(p => em.HasComponent<PipelineData>(p) && em.HasComponent<WaterPipeConnectionData>(p) && em.GetComponentData<WaterPipeConnectionData>(p).m_FreshCapacity > 0 && em.GetComponentData<WaterPipeConnectionData>(p).m_SewageCapacity == 0);
                    break;
                case "sewage":
                    list = menu.Assets(p => em.HasComponent<PipelineData>(p) && em.HasComponent<WaterPipeConnectionData>(p) && em.GetComponentData<WaterPipeConnectionData>(p).m_SewageCapacity > 0 && em.GetComponentData<WaterPipeConnectionData>(p).m_FreshCapacity == 0);
                    break;
                default:
                    var road = RoadPrefab();
                    return road != null ? prefabs.GetEntity(road) : Entity.Null;
            }
            list.RemoveAll(a => a.locked);
            list.Sort((a, b) => NetCost(a.entity).CompareTo(NetCost(b.entity)));
            return list.Count > 0 ? list[0].entity : Entity.Null;
        }

        private int NetCost(Entity p) => em.HasComponent<PlaceableNetData>(p) ? (int)em.GetComponentData<PlaceableNetData>(p).m_DefaultConstructionCost : 0;

        /// <summary>From the fix list: join every cut-off road for one utility.</summary>
        public void ConnectFor(string utility)
        {
            var needs = ConnectNeeds().FindAll(c => c.utility == utility);
            if (needs.Count == 0) { Speech.Say("Found no road to join it from: no road with " + utility + " is near, or the building has no road", false); return; }
            var p = LinePrefab(utility);
            if (p == Entity.Null) { Speech.Say("No " + (utility == "power" ? "power line" : utility + " pipe") + " is unlocked yet", false); return; }
            var segs = needs.ConvertAll(c => new Seg { prefab = p, what = utility == "power" ? "power line" : utility + " pipe", a = c.from, b = c.to });
            StartLines("Joining " + needs.Count + (needs.Count == 1 ? " road" : " roads") + " to " + utility, segs);
        }

        /// <summary>From the fix list: zone what the city asks for.</summary>
        public void ZoneForMe()
        {
            var now = ZoneNeeds(out _).FindAll(n => n.blocks > 0 && !n.locked);
            if (now.Count == 0) { Speech.Say("The city asks for no zones now", false); return; }
            StartZoning(now);
        }

        // ------------------------------------------------------------------ new streets

        /// <summary>A new straight street where there is room, for this kind of zone, and then whatever comes next.</summary>
        public void StartStreet(ZoneClass kind, Action<bool> done = null)
        {
            if (JobRunning) { EnqueueSkill(() => StartStreet(kind, done)); return; }
            var road = LinePrefab("road");
            if (road == Entity.Null) { Speech.Say("No road to build with", false); done?.Invoke(false); return; }
            var cands = PlanStreets(kind);
            if (cands.Count == 0)
            {
                Speech.Say("Found no room for a new street beside your roads", false);
                done?.Invoke(false);
                NextSkillSoon();
                return;
            }
            TryStreet(kind, road, cands, 0, done);
        }

        // The game may still refuse a street (trees, props, a slope): then the next best place.
        private void TryStreet(ZoneClass kind, Entity road, List<(Vector2 a, Vector2 b)> cands, int n, Action<bool> done)
        {
            var c = cands[n];
            string dir = Text.Compass(c.b.x - c.a.x, c.b.y - c.a.y);
            bool last = n + 1 >= Math.Min(5, cands.Count);
            StartLines((n == 0 ? "Building a new street " : "Trying another place: a street ") + Mathf.RoundToInt(Vector2.Distance(c.a, c.b)) + " meters " + dir + (n > 0 ? "" : kind == ZoneClass.Industry ? ", by the industry" : kind == ZoneClass.None ? "" : ", near the homes"),
                new List<Seg> { new Seg { prefab = road, what = "street", a = c.a, b = c.b } },
                ok =>
                {
                    if (ok || last) { done?.Invoke(ok); return; }
                    EnqueueSkill(() => TryStreet(kind, road, cands, n + 1, done));
                }, ok: false, quietFailure: !last);
        }

        private List<(Vector2 a, Vector2 b)> PlanStreets(ZoneClass kind)
        {
            var list = new List<(Vector2 a, Vector2 b)>();
            PlanStreet(kind, out _, out _, list);
            return list;
        }
        // From an open road end straight on, or from the side of a street at a right angle: on dry
        // land of your own, clear of buildings, and at least 44 meters from other roads, so the blocks
        // on both sides are a full zoning depth (and it lines up with the grid).
        private bool PlanStreet(ZoneClass kind, out Vector2 a, out Vector2 b, List<(Vector2 a, Vector2 b)> all = null)
        {
            a = b = default;
            var q = RoadQuery();
            var main = MainNetwork(q);
            var L = MakeLayout(main);
            var allPts = new List<Vector2>();
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var e in list) allPts.AddRange(EdgePoints(e, 8f));
            var taken = new HashSet<long>();
            var tq = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>() } });
            using (var ts = tq.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
                foreach (var t in ts) taken.Add(Key16(t.m_Position.x, t.m_Position.z));
            var water = world.GetExistingSystemManaged<WaterSystem>();
            var data = water.GetSurfaceData(out var deps);
            deps.Complete();
            var reader = MapReader.Instance;
            int wet = 0, built = 0, notOurs = 0, near = 0;
            bool Clear(Vector2 from, Vector2 dir, float len)
            {
                var side = new Vector2(-dir.y, dir.x);
                for (float t = 8f; t <= len; t += 8f)
                {
                    var p = from + dir * t;
                    foreach (float o in new[] { 0f, 12f, -12f })
                    {
                        var qp = p + side * o;
                        if (WaterUtils.SampleDepth(ref data, new Unity.Mathematics.float3(qp.x, 0f, qp.y)) > 0.02f) { wet++; return false; }
                        if (taken.Contains(Key16(qp.x, qp.y))) { built++; return false; }
                    }
                    if (reader != null && reader.OwnsLand(p) == false) { notOurs++; return false; }
                    // Away from other roads (not the one it starts from: those points are behind it).
                    foreach (var rp in allPts)
                        if ((rp - p).sqrMagnitude < 44f * 44f && Vector2.Dot(rp - from, dir) > 4f) { near++; return false; }
                }
                return true;
            }
            var cands = new List<(Vector2 a, Vector2 b, float score)>();
            void Try(Vector2 from, Vector2 dir)
            {
                foreach (float len in new[] { 160f, 120f, 80f })
                {
                    if (!Clear(from, dir, len)) continue;
                    var end = from + dir * len;
                    var mid = (from + end) / 2f;
                    float dHomes = L.homes.Count > 0 ? NearestOf(L.homes, mid) : Vector2.Distance(mid, L.centre);
                    float dInd = L.industry.Count > 0 ? NearestOf(L.industry, mid) : float.MaxValue;
                    float score = kind == ZoneClass.Industry
                        ? (L.industry.Count > 0 ? dInd : Mathf.Abs(dHomes - 300f)) + (L.homes.Count > 0 ? Mathf.Max(0f, 200f - dHomes) * 4f : 0f)
                        : dHomes + Mathf.Max(0f, 220f - dInd) * 4f;
                    score += (160f - len) * 0.5f;        // longer streets give more room
                    cands.Add((from, end, score));
                    return;
                }
            }
            // Open road ends: straight on.
            using (var nodes = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            }).ToEntityArray(Allocator.Temp))
                foreach (var n in nodes)
                {
                    var ce = em.GetBuffer<ConnectedEdge>(n, true);
                    if (ce.Length != 1) continue;
                    var e = ce[0].m_Edge;
                    if (main != null && !main.Contains(e)) continue;
                    var ed = em.GetComponentData<Edge>(e);
                    var bz = em.GetComponentData<Curve>(e).m_Bezier;
                    Vector2 p, dir;
                    if (ed.m_End == n) { p = new Vector2(bz.d.x, bz.d.z); dir = new Vector2(bz.d.x - bz.c.x, bz.d.z - bz.c.z); }
                    else { p = new Vector2(bz.a.x, bz.a.z); dir = new Vector2(bz.a.x - bz.b.x, bz.a.z - bz.b.z); }
                    if (dir.sqrMagnitude < 0.01f) continue;
                    Try(p, dir.normalized);
                }
            // Side streets at right angles, every 48 meters along the city's streets.
            if (main != null)
                foreach (var e in main)
                {
                    var c = em.GetComponentData<Curve>(e);
                    if (c.m_Length < 60f) continue;
                    int n = Mathf.Max(1, Mathf.FloorToInt(c.m_Length / 48f));
                    for (int i = 1; i < n; i++)
                    {
                        float t = i / (float)n;
                        var p3 = Colossal.Mathematics.MathUtils.Position(c.m_Bezier, t);
                        var d3 = Colossal.Mathematics.MathUtils.Tangent(c.m_Bezier, t);
                        var dir = new Vector2(d3.x, d3.z);
                        if (dir.sqrMagnitude < 0.01f) continue;
                        dir.Normalize();
                        var side = new Vector2(-dir.y, dir.x);
                        var p = new Vector2(p3.x, p3.z);
                        Try(p, side);
                        Try(p, -side);
                    }
                }
            Log.Write("STREET candidates " + cands.Count + "; refused for water " + wet + ", buildings " + built + ", not your land " + notOurs + ", near other roads " + near);
            if (cands.Count == 0) return false;
            cands.Sort((x1, y1) => x1.score.CompareTo(y1.score));
            a = cands[0].a; b = cands[0].b;
            if (all != null)
                foreach (var c in cands)
                {
                    // Not five tries at almost the same place.
                    bool same = all.Exists(o => (o.a - c.a).sqrMagnitude < 30f * 30f);
                    if (!same) all.Add((c.a, c.b));
                }
            return true;
        }

        // ------------------------------------------------------------------ clearing

        private class ClearJob
        {
            public List<Entity> targets;
            public HashSet<Entity> targetSet;
            public Queue<Entity> buildings;       // bulldozed in batches, by holding the button and moving over them
            public List<Entity> singles = new List<Entity>();   // one click each (roads, and any a batch missed)
            public List<Entity> batch;
            public int bi, i = -1, step, wait, stable, checkAt, cleared, tries, aimTries;
            public int phase;                     // 0 batches, 1 singles
            public Vector2 origin;
            public Entity bulldozer;
            public bool ruins;                    // clearing ruins (says "new ones can grow there")
            public bool bypassWas;
            public int buildingCount;
        }
        private ClearJob clearJob;

        /// <summary>Abandoned, condemned, collapsed or burned-down buildings (not burning now).</summary>
        public List<Entity> ClearTargets()
        {
            var list = new List<Entity>();
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                Any = new[] { ComponentType.ReadOnly<Abandoned>(), ComponentType.ReadOnly<Destroyed>(), ComponentType.ReadOnly<Condemned>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Game.Events.OnFire>() },
            });
            using (var ents = q.ToEntityArray(Allocator.Temp)) foreach (var e in ents) list.Add(e);
            return list;
        }

        public void StartClear(List<Entity> targets) => StartBulldoze(targets, true);

        /// <summary>
        /// Bulldoze these buildings and road pieces with the game's bulldozer. Buildings go in batches:
        /// the button is held while the cursor moves from one to the next, and the game removes them all
        /// when it is let go. Road pieces go one click each. The game's own "are you sure" question is
        /// skipped: the player has said yes already (to the helper).
        /// </summary>
        public void StartBulldoze(List<Entity> targets, bool ruins)
        {
            if (JobRunning) { EnqueueSkill(() => StartBulldoze(targets, ruins)); return; }
            var bd = menu.BulldozerEntity();
            if (bd == Entity.Null || targets.Count == 0) { Notify(targets.Count == 0 ? "Nothing to bulldoze" : "No bulldozer"); NextSkillSoon(); return; }
            clearJob = new ClearJob { targets = targets, targetSet = new HashSet<Entity>(targets), origin = Position, bulldozer = bd, ruins = ruins, buildings = new Queue<Entity>() };
            // Buildings in an order that walks across the city (nearest next), then the roads.
            var bl = targets.FindAll(e => em.Exists(e) && em.HasComponent<Building>(e));
            clearJob.buildingCount = bl.Count;
            var cur = Position;
            while (bl.Count > 0)
            {
                int bestI = 0; float bestD = float.MaxValue;
                for (int k = 0; k < bl.Count; k++) { var a = AimOf(bl[k]); if (a == null) continue; float d = (a.Value - cur).sqrMagnitude; if (d < bestD) { bestD = d; bestI = k; } }
                var a2 = AimOf(bl[bestI]);
                if (a2 != null) { clearJob.buildings.Enqueue(bl[bestI]); cur = a2.Value; }
                bl.RemoveAt(bestI);
            }
            clearJob.singles.AddRange(targets.FindAll(e => em.Exists(e) && !em.HasComponent<Building>(e)));
            if (!UseTool(bd)) { clearJob = null; Notify("Can't use the bulldozer"); return; }
            if (toolSystem.activeTool is BulldozeToolSystem bts) { clearJob.bypassWas = bts.debugBypassBulldozeConfirmation; bts.debugBypassBulldozeConfirmation = true; }
            int nb = clearJob.buildingCount, nr = targets.Count - nb;
            string things = (nb > 0 ? nb + (nb == 1 ? " building" : " buildings") : "") + (nb > 0 && nr > 0 ? " and " : "") + (nr > 0 ? nr + (nr == 1 ? " road piece" : " road pieces") : "");
            Speech.Say((ruins ? "Clearing " : "Bulldozing ") + things + ". Any key stops", false);
            NextBatch();
        }

        // Where to aim the bulldozer: a building's middle, or the middle of a road piece.
        private Vector2? AimOf(Entity e)
        {
            if (!em.Exists(e)) return null;
            if (em.HasComponent<Curve>(e)) { var p = Colossal.Mathematics.MathUtils.Position(em.GetComponentData<Curve>(e).m_Bezier, 0.5f); return new Vector2(p.x, p.z); }
            if (em.HasComponent<Game.Objects.Transform>(e)) { var t = em.GetComponentData<Game.Objects.Transform>(e).m_Position; return new Vector2(t.x, t.z); }
            return null;
        }

        private bool Gone(Entity e) => !em.Exists(e) || em.HasComponent<Deleted>(e);

        // The building the bulldozer is pointing at now (a part of one counts as the building).
        private Entity BulldozerHit()
        {
            if (toolRaycast == null) toolRaycast = world.GetExistingSystemManaged<ToolRaycastSystem>();
            if (toolRaycast == null || !toolRaycast.GetRaycastResult(out var r)) return Entity.Null;
            var e = r.m_Owner;
            for (int k = 0; k < 6 && e != Entity.Null && em.Exists(e); k++)
            {
                if (em.HasComponent<Building>(e)) return e;
                if (!em.HasComponent<Owner>(e)) break;
                e = em.GetComponentData<Owner>(e).m_Owner;
            }
            return Entity.Null;
        }

        private void NextBatch()
        {
            var job = clearJob;
            job.batch = new List<Entity>();
            while (job.buildings.Count > 0 && job.batch.Count < 40)
            {
                var e = job.buildings.Dequeue();
                if (!Gone(e)) job.batch.Add(e);
            }
            if (job.batch.Count == 0) { job.phase = 1; job.i = -1; NextClear(); return; }
            job.bi = 0; job.step = 0; job.aimTries = 0;
            var p = AimOf(job.batch[0]).Value;
            x = p.x; z = p.y;
            job.wait = 3; job.stable = 0;
        }

        private void BatchStep()
        {
            var job = clearJob;
            switch (job.step)
            {
                case 0:   // on the first building: press, once the bulldozer points at it
                    if (!Settled(ref job.wait, ref job.stable, 2)) return;
                    if (BulldozerHit() != job.batch[0])
                    {
                        if (++job.aimTries < 30) return;
                        job.singles.Add(job.batch[0]); job.batch.RemoveAt(0);
                        if (job.batch.Count == 0) { NextBatch(); return; }
                        var p0 = AimOf(job.batch[0]).Value; x = p0.x; z = p0.y; job.wait = 3; job.stable = 0; job.aimTries = 0;
                        return;
                    }
                    QueueMouse(true);
                    job.step = 1; job.bi = 0; job.wait = 2; job.stable = 0;
                    return;
                case 1:   // holding: on to the next building, as long as nothing else is pointed at
                    var hit = BulldozerHit();
                    if (hit != Entity.Null && !job.targetSet.Contains(hit))
                    {
                        // Something not to be removed: cancel this drag (the right button) and do these one by one.
                        Log.Write("CLEAR batch cancelled over " + hit);
                        SetRightButton(true);
                        job.step = 3; job.checkAt = Time.frameCount + 3;
                        return;
                    }
                    if (!Settled(ref job.wait, ref job.stable, 2)) return;
                    job.bi++;
                    if (job.bi < job.batch.Count)
                    {
                        var p = AimOf(job.batch[job.bi]);
                        if (p != null) { x = p.Value.x; z = p.Value.y; }
                        job.wait = 1; job.stable = 0;
                        return;
                    }
                    QueueMouse(false);
                    job.step = 2; job.checkAt = Time.frameCount + 20;
                    return;
                case 2:   // let go: what went
                    if (Time.frameCount < job.checkAt) return;
                    foreach (var e in job.batch) { if (Gone(e)) job.cleared++; else job.singles.Add(e); }
                    NextBatch();
                    return;
                default:  // cancelling a drag
                    if (Time.frameCount < job.checkAt) return;
                    SetRightButton(false);
                    QueueMouse(false);
                    foreach (var e in job.batch) if (!Gone(e)) job.singles.Add(e); else job.cleared++;
                    // Only one at a time from now on: the drag passed over other things.
                    while (job.buildings.Count > 0) job.singles.Add(job.buildings.Dequeue());
                    job.phase = 1; job.i = -1;
                    NextClear();
                    return;
            }
        }

        private void NextClear()
        {
            var job = clearJob;
            job.i++;
            job.tries = 0;
            while (job.i < job.singles.Count && (Gone(job.singles[job.i]) || AimOf(job.singles[job.i]) == null)) job.i++;
            if (job.i >= job.singles.Count) { FinishClear(); return; }
            var p = AimOf(job.singles[job.i]).Value;
            x = p.x; z = p.y;
            job.step = 0; job.wait = 2; job.stable = 0;
        }

        private void ClearStep(Keyboard kb)
        {
            var job = clearJob;
            if (kb.anyKey.wasPressedThisFrame)
            {
                if (buttonDown) QueueMouse(false);
                SetRightButton(false);
                StopAllJobs(); FinishClear("Stopped. "); return;
            }
            if (!(toolSystem.activeTool is BulldozeToolSystem)) { FinishClear("The bulldozer was switched off. "); return; }
            if (job.phase == 0) { BatchStep(); return; }
            var e = job.singles[job.i];
            if (job.step == 0)
            {
                if (!Settled(ref job.wait, ref job.stable, 2)) return;
                Click();
                job.step = 1; job.checkAt = Time.frameCount + 12;
                return;
            }
            if (Time.frameCount < job.checkAt) return;
            if (Gone(e)) { job.cleared++; NextClear(); return; }
            // Once more (a click can miss), then on to the next.
            if (++job.tries < 3) { job.step = 0; job.wait = 3; job.stable = 0; job.checkAt = 0; return; }
            Log.Write("CLEAR not removed: " + e);
            NextClear();
        }

        private void FinishClear(string prefix = "")
        {
            var job = clearJob;
            clearJob = null;
            releaseFrame = Math.Max(releaseFrame, Time.frameCount + 2);
            if (toolSystem.activeTool is BulldozeToolSystem bts) bts.debugBypassBulldozeConfirmation = job.bypassWas;
            else { var b2 = world.GetExistingSystemManaged<BulldozeToolSystem>(); if (b2 != null) b2.debugBypassBulldozeConfirmation = job.bypassWas; }
            ToolOff();
            x = job.origin.x; z = job.origin.y;
            int failed = 0; foreach (var t in job.targets) if (!Gone(t)) failed++;
            int done = job.targets.Count - failed;
            if (job.ruins)
            {
                int left = ClearTargets().Count;
                Notify(prefix + "Cleared " + done + (done == 1 ? " building" : " buildings") + (left > 0 ? ", " + left + " left" : "") + ". New ones can grow there now");
            }
            else
            {
                // What was asked for, by kind (gone entities can't be asked what they were).
                int bFailed = 0; foreach (var t in job.targets) if (!Gone(t) && em.Exists(t) && em.HasComponent<Building>(t)) bFailed++;
                int bGone = Math.Max(0, job.buildingCount - bFailed), rGone = Math.Max(0, done - bGone);
                var what = new List<string>();
                if (bGone > 0) what.Add(bGone + (bGone == 1 ? " building" : " buildings"));
                if (rGone > 0) what.Add(rGone + (rGone == 1 ? " road piece" : " road pieces"));
                if (what.Count == 0) what.Add("nothing");
                Notify(prefix + "Bulldozed " + string.Join(" and ", what) + (failed > 0 ? ", " + failed + " could not be removed" : "") + ". The cursor is back where you were");
            }
            NextSkillSoon();
        }
    }

    internal static class VectorExt
    {
        public static Vector2 ToV2(this Unity.Mathematics.float2 f) => new Vector2(f.x, f.y);
    }
}
