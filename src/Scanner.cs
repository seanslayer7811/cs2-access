using System;
using System.Collections.Generic;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace CS2Access
{
    /// <summary>
    /// The scanner, like RimWorld Access's: the things in the city by category, nearest to the cursor
    /// first. Page Down / Page Up move the cursor to the next or previous one and say what it is and how
    /// far it was; Control+Page Down / Page Up change the category. The list is made again from where
    /// the cursor is whenever the cursor has moved by other means since.
    /// </summary>
    internal class Scanner
    {
        private struct Item
        {
            public Entity entity;
            public Vector2 pos;
            public float dist;
            public bool shore;
            public string text;     // said instead of describing the entity
        }

        // Road ends: the open ends of roads (a node with only one road piece), where streets can be
        // carried on: "Valley Street, open end, Two-Lane Road".
        private void BuildRoadEnds(Vector2 origin)
        {
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Net.Node>(), ComponentType.ReadOnly<ConnectedEdge>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using (var nodes = q.ToEntityArray(Allocator.Temp))
            {
                foreach (var n in nodes)
                {
                    var edges = em.GetBuffer<ConnectedEdge>(n, true);
                    int roads = 0; Entity road = Entity.Null;
                    for (int i = 0; i < edges.Length; i++)
                    {
                        var e = edges[i].m_Edge;
                        if (!em.HasComponent<Road>(e)) continue;
                        // Only pieces that start or end here, not ones passing by.
                        var ed = em.GetComponentData<Edge>(e);
                        if (ed.m_Start != n && ed.m_End != n) continue;
                        roads++; road = e;
                    }
                    if (roads != 1) continue;
                    var p3 = em.GetComponentData<Game.Net.Node>(n).m_Position;
                    var p = new Vector2(p3.x, p3.z);
                    string street = MapReader.Instance?.StreetOf(road) ?? "Road";
                    string type = MapReader.Instance?.DescribeEntity(road);
                    string kind = type != null && type.StartsWith(street + ", ") ? type.Substring(street.Length + 2) : null;
                    items.Add(new Item { entity = n, pos = p, dist = Vector2.Distance(origin, p), text = street + ", open end" + (kind != null && kind != street ? ", " + kind : "") });
                }
            }
        }

        // Zones: one entry for each side of a street with zoning cells, per kind of zone, at its cell
        // nearest the start: "EU Low Density Housing, 24 cells, 6 empty, beside Ashbourne Street".
        // Cells beside roads that are not zoned yet are "Not zoned", so places to zone can be found.
        private void BuildZones(Vector2 origin)
        {
            var zoneSystem = em.World.GetExistingSystemManaged<Game.Prefabs.ZoneSystem>();
            var prefabs = em.World.GetExistingSystemManaged<PrefabSystem>();
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Zones.Block>(), ComponentType.ReadOnly<Game.Zones.Cell>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            var names = new Dictionary<int, string>();
            // One entry per street and kind of zone, all its blocks together.
            var groups = new Dictionary<string, (int zone, string street, int total, int empty, Vector2 pos, float dist, Entity block)>();
            using (var blocks = q.ToEntityArray(Allocator.Temp))
            {
                foreach (var be in blocks)
                {
                    var block = em.GetComponentData<Game.Zones.Block>(be);
                    var cells = em.GetBuffer<Game.Zones.Cell>(be, true);
                    var counts = new Dictionary<int, int[]>();       // zone -> total, empty
                    var nearest = new Dictionary<int, Vector2>();
                    var nearestD = new Dictionary<int, float>();
                    for (int i = 0; i < cells.Length; i++)
                    {
                        var cell = cells[i];
                        if ((cell.m_State & Game.Zones.CellFlags.Visible) == 0) continue;
                        int key = cell.m_Zone.m_Index;
                        if (!counts.TryGetValue(key, out var c)) { c = new int[2]; counts[key] = c; }
                        c[0]++;
                        if ((cell.m_State & (Game.Zones.CellFlags.Occupied | Game.Zones.CellFlags.Blocked)) == 0) c[1]++;
                        var p3 = Game.Zones.ZoneUtils.GetCellPosition(block, new Unity.Mathematics.int2(i % block.m_Size.x, i / block.m_Size.x));
                        var p = new Vector2(p3.x, p3.z);
                        float d = Vector2.Distance(origin, p);
                        if (!nearestD.TryGetValue(key, out var nd) || d < nd) { nearestD[key] = d; nearest[key] = p; }
                    }
                    string street = null;
                    if (em.HasComponent<Owner>(be)) street = MapReader.Instance?.StreetOf(em.GetComponentData<Owner>(be).m_Owner);
                    foreach (var kv in counts)
                    {
                        string gk = kv.Key + "|" + (street ?? "");
                        if (groups.TryGetValue(gk, out var g))
                        {
                            g.total += kv.Value[0]; g.empty += kv.Value[1];
                            if (nearestD[kv.Key] < g.dist) { g.dist = nearestD[kv.Key]; g.pos = nearest[kv.Key]; g.block = be; }
                            groups[gk] = g;
                        }
                        else groups[gk] = (kv.Key, street, kv.Value[0], kv.Value[1], nearest[kv.Key], nearestD[kv.Key], be);
                    }
                }
            }
            foreach (var g in groups.Values)
            {
                if (!names.TryGetValue(g.zone, out var zname))
                {
                    zname = "Not zoned";
                    if (g.zone != 0 && zoneSystem != null)
                    {
                        var zp = zoneSystem.GetPrefab(new Game.Zones.ZoneType { m_Index = (ushort)g.zone });
                        string pn = null;
                        try { pn = prefabs.GetPrefabName(zp); } catch { }
                        zname = pn == null ? "Zoned" : (Text.Translate("Assets.NAME[" + pn + "]") ?? Text.Translate("Zones.NAME[" + pn + "]") ?? Text.Humanize(pn));
                    }
                    names[g.zone] = zname;
                }
                string text = zname + ", " + g.total + (g.total == 1 ? " cell" : " cells")
                    + (g.zone == 0 ? "" : g.empty == g.total ? ", all empty" : g.empty == 0 ? ", all built" : ", " + g.empty + " empty")
                    + (g.street != null ? ", along " + g.street : "");
                items.Add(new Item { entity = g.block, pos = g.pos, dist = g.dist, text = text });
            }
        }

        // Water: the nearest shore in each of eight directions, up to 5 km away, from the game's water
        // simulation. The point is the last dry ground before the water, where a pump or outlet goes.
        private void BuildShores(Vector2 origin)
        {
            var water = em.World.GetExistingSystemManaged<Game.Simulation.WaterSystem>();
            if (water == null) return;
            var data = water.GetSurfaceData(out var deps);
            deps.Complete();
            float Depth(Vector2 p) => Game.Simulation.WaterUtils.SampleDepth(ref data, new Unity.Mathematics.float3(p.x, 0f, p.y));
            var found = new Vector2?[8];
            const float step = 24f;
            for (float r = step; r <= 5000f; r += step)
            {
                int n = Mathf.Max(8, Mathf.CeilToInt(2 * Mathf.PI * r / step));
                for (int i = 0; i < n; i++)
                {
                    float a = i * 2 * Mathf.PI / n;
                    int sector = (int)((a / (2 * Mathf.PI) * 8f) + 0.5f) % 8;
                    if (found[sector] != null) continue;
                    var p = origin + new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * r;
                    if (Depth(p) < 1f) continue;
                    // Walk back toward the start to the shore.
                    var dir = (origin - p).normalized;
                    var q = p;
                    for (int k = 0; k < 200 && Depth(q) > 0.1f; k++) q += dir * 4f;
                    found[sector] = q;
                }
                bool all = true;
                foreach (var f in found) if (f == null) { all = false; break; }
                if (all) break;
            }
            foreach (var f in found)
                if (f != null) items.Add(new Item { entity = Entity.Null, pos = f.Value, dist = Vector2.Distance(origin, f.Value), shore = true });
        }

        private static readonly string[] Categories = { "Roads", "Road ends", "Zones", "Homes", "Shops and offices", "Industry", "Services", "Problems", "Water" };
        private int category;
        private List<Item> items;
        private int index = -1;
        private Vector2 landing = new Vector2(float.NaN, float.NaN);
        private Vector2 origin;
        private EntityManager em;
        private bool bound;

        public void Bind(World world) { em = world.EntityManager; bound = true; }

        /// <summary>
        /// The nearest thing of a category ("Roads", "Zones", "Services", "Water"...) that passes the
        /// filter, without changing the scanner's own list. False if there is none.
        /// </summary>
        public bool Nearest(string categoryName, Vector2 origin, Func<Entity, string, bool> filter, out Vector2 pos, out string title)
        {
            pos = default; title = null;
            if (!bound) return false;
            int saveCat = category, saveIndex = index;
            var saveItems = items; var saveLanding = landing; var saveOrigin = this.origin;
            try
            {
                category = Array.IndexOf(Categories, categoryName);
                if (category < 0) return false;
                Build(origin);
                foreach (var it in items)
                {
                    string t = Title(it);
                    if (filter != null && !filter(it.entity, t)) continue;
                    pos = it.pos; title = t;
                    return true;
                }
                return false;
            }
            finally { category = saveCat; index = saveIndex; items = saveItems; landing = saveLanding; this.origin = saveOrigin; }
        }

        /// <summary>The city service a building belongs to ("Garbage Management"), or null.</summary>
        public string ServiceOf(Entity building)
        {
            if (!em.Exists(building) || !em.HasComponent<PrefabRef>(building)) return null;
            var prefab = em.GetComponentData<PrefabRef>(building).m_Prefab;
            if (!em.HasComponent<ServiceObjectData>(prefab)) return null;
            var service = em.GetComponentData<ServiceObjectData>(prefab).m_Service;
            try
            {
                string n = em.World.GetExistingSystemManaged<PrefabSystem>().GetPrefabName(service);
                return Text.Translate("Services.NAME[" + n + "]") ?? n;
            }
            catch { return null; }
        }

        public void Next(MapCursor cursor, int dir)
        {
            if (!bound) return;
            if (items == null || cursor.Position != landing) Build(cursor.Position);
            if (items.Count == 0) { Speech.Say("No " + Categories[category].ToLowerInvariant() + " yet"); return; }
            int to = index + dir;
            if (to < 0 || to >= items.Count)
            {
                // At either end: stay, and say the entry again (no wrapping round).
                int at = Math.Max(0, Math.Min(items.Count - 1, index));
                Speech.Say(Title(items[at]) + ". " + (at + 1) + " of " + items.Count);
                return;
            }
            Go(cursor, to, null);
        }

        public void ChangeCategory(MapCursor cursor, int dir)
        {
            if (!bound) return;
            category = (category + dir + Categories.Length) % Categories.Length;
            Build(cursor.Position);
            string head = Categories[category] + ", " + items.Count;
            if (items.Count == 0) { Speech.Say(head); return; }
            Go(cursor, 0, head + ". ");
        }

        private void Go(MapCursor cursor, int to, string head)
        {
            index = to;
            var it = items[to];
            // From where the scan started, so the list reads as "what is around me", nearest first.
            Vector2 from = origin;
            float d = Vector2.Distance(from, it.pos);
            string where = d < 4f ? "here" : Mathf.RoundToInt(d) + " meters " + Text.Compass(it.pos.x - from.x, it.pos.y - from.y);
            cursor.JumpTo(it.pos);
            landing = cursor.Position;
            MapReader.Instance?.QuietAt(landing);
            Speech.Say((head ?? "") + Title(it) + ". " + where + ". " + (to + 1) + " of " + items.Count);
        }

        private string Title(Item it)
        {
            if (it.text != null) return it.text;
            if (it.entity == Entity.Null) return it.shore ? "Shore, water beyond" : "Water";
            string t = MapReader.Instance?.DescribeEntity(it.entity);
            return string.IsNullOrEmpty(t) ? "Unknown" : t;
        }

        private void Build(Vector2 origin)
        {
            items = new List<Item>();
            index = -1;
            landing = origin;
            this.origin = origin;
            try
            {
                switch (category)
                {
                    case 0: BuildRoads(origin); break;
                    case 1: BuildRoadEnds(origin); break;
                    case 2: BuildZones(origin); break;
                    case 3: BuildBuildings(origin, Kind.Homes, false); break;
                    case 4: BuildBuildings(origin, Kind.Shops, false); break;
                    case 5: BuildBuildings(origin, Kind.Industry, false); break;
                    case 6: BuildBuildings(origin, Kind.Services, false); break;
                    case 7: BuildBuildings(origin, Kind.Any, true); break;
                    case 8: BuildShores(origin); break;
                }
            }
            catch (Exception e) { Log.Write("ERROR scanner: " + e); }
            items.Sort((a, b) => a.dist.CompareTo(b.dist));
        }

        // One entry per street (the game groups road pieces into named streets), at its nearest point.
        private void BuildRoads(Vector2 origin)
        {
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Curve>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            var best = new Dictionary<Entity, Item>();
            using (var edges = q.ToEntityArray(Allocator.Temp))
            {
                foreach (var e in edges)
                {
                    Entity key = em.HasComponent<Aggregated>(e) ? em.GetComponentData<Aggregated>(e).m_Aggregate : e;
                    if (key == Entity.Null) key = e;
                    var b = em.GetComponentData<Curve>(e).m_Bezier;
                    for (int i = 0; i <= 4; i++)
                    {
                        float t = i / 4f, u = 1f - t;
                        float px = u * u * u * b.a.x + 3 * u * u * t * b.b.x + 3 * u * t * t * b.c.x + t * t * t * b.d.x;
                        float pz = u * u * u * b.a.z + 3 * u * u * t * b.b.z + 3 * u * t * t * b.c.z + t * t * t * b.d.z;
                        var p = new Vector2(px, pz);
                        float d = Vector2.Distance(origin, p);
                        if (!best.TryGetValue(key, out var cur) || d < cur.dist) best[key] = new Item { entity = e, pos = p, dist = d };
                    }
                }
            }
            items.AddRange(best.Values);
        }

        private enum Kind { Any, Homes, Shops, Industry, Services }

        // What kind a building is: the zone it grew in, or a city service.
        private Kind KindOf(Entity prefab)
        {
            if (em.HasComponent<SpawnableBuildingData>(prefab))
            {
                var zone = em.GetComponentData<SpawnableBuildingData>(prefab).m_ZonePrefab;
                if (zone != Entity.Null && em.HasComponent<ZoneData>(zone))
                {
                    var zd = em.GetComponentData<ZoneData>(zone);
                    if ((zd.m_ZoneFlags & ZoneFlags.Office) != 0) return Kind.Shops;
                    switch (zd.m_AreaType)
                    {
                        case Game.Zones.AreaType.Residential: return Kind.Homes;
                        case Game.Zones.AreaType.Commercial: return Kind.Shops;
                        case Game.Zones.AreaType.Industrial: return Kind.Industry;
                    }
                }
                return Kind.Any;
            }
            return em.HasComponent<ServiceObjectData>(prefab) ? Kind.Services : Kind.Any;
        }

        private void BuildBuildings(Vector2 origin, Kind kind, bool problemsOnly)
        {
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() },
            });
            using (var list = q.ToEntityArray(Allocator.Temp))
            {
                foreach (var e in list)
                {
                    var prefab = em.GetComponentData<PrefabRef>(e).m_Prefab;
                    // Services are city services (power, water, schools...), not the map's landmarks.
                    var k = KindOf(prefab);
                    if (kind != Kind.Any && k != kind) continue;
                    if (problemsOnly && (k == Kind.Any || !HasProblem(e))) continue;
                    var p3 = em.GetComponentData<Game.Objects.Transform>(e).m_Position;
                    var p = new Vector2(p3.x, p3.z);
                    items.Add(new Item { entity = e, pos = p, dist = Vector2.Distance(origin, p) });
                }
            }
        }

        private bool HasProblem(Entity e)
        {
            if (MapReader.Instance != null && MapReader.Instance.ProblemIcons(e, false).Count > 0) return true;
            if (em.HasComponent<Abandoned>(e) || em.HasComponent<Destroyed>(e) || em.HasComponent<Game.Events.OnFire>(e) || em.HasComponent<Condemned>(e)) return true;
            if (em.HasComponent<ElectricityConsumer>(e))
            {
                var ec = em.GetComponentData<ElectricityConsumer>(e);
                if (ec.m_WantedConsumption > 0 && (!ec.electricityConnected || ec.m_FulfilledConsumption < ec.m_WantedConsumption)) return true;
            }
            if (em.HasComponent<WaterConsumer>(e))
            {
                var wc = em.GetComponentData<WaterConsumer>(e);
                if (wc.m_WantedConsumption > 0 && (!wc.waterConnected || !wc.sewageConnected || wc.m_FulfilledFresh < wc.m_WantedConsumption || wc.m_FulfilledSewage < wc.m_WantedConsumption)) return true;
            }
            return false;
        }
    }
}

