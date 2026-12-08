using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CS2Access
{
    /// <summary>
    /// Building things for you (the City helper): finds a spot beside the city's roads where the game
    /// accepts a building without warnings, and builds it there. Where to look depends on the building:
    /// near the homes (clinics, schools, fire, police), away from them (landfills, power plants,
    /// sewage), or at a shore (surface water pumps, sewage outlets). If no road comes near the water,
    /// a road is built to the nearest shore first.
    /// The cursor moves from spot to spot while looking (the camera follows, so the game can try the
    /// building there); any key stops it.
    /// </summary>
    internal partial class MapCursor
    {
        // NearHomes: services, where homes are not covered yet; AwayFromHomes: quiet (deathcare);
        // Industrial: polluting utilities, by the industry and away from homes; Clean: groundwater
        // pumps, away from industry and pollution; Shore: at the water.
        public enum PlaceWhere { NearHomes, AwayFromHomes, Shore, Industrial, Clean, NearCursor }

        private class AutoJob
        {
            public Entity prefab;
            public string title;
            public PlaceWhere where;
            public List<Vector2> spots;
            public int index;
            public int wait, stable;
            public float startedAt, lastNews;
            public Vector2 origin;
            public string lastWhy;
            public Action<bool> done;
            public Func<Entity, bool> sameKind;      // buildings of the same service, for coverage
            public int verifyUntil = -1, countBefore, clicks;
            // A road to the shore first: its two ends, and how far along it is (0 start, 1 end, 2 done).
            public Vector2 roadA, roadB;
            public Vector2? roadC;           // a short piece along the shore, from roadB
            public int roadStep = -1, roadEdges, roadTries, verifyFrom;
            public bool roadTried;
        }

        private AutoJob auto;
        private readonly Queue<AutoJob> autoQueue = new Queue<AutoJob>();

        public bool AutoBusy => auto != null || autoQueue.Count > 0;

        /// <summary>Find a place for this building near the roads and build it there.</summary>
        public void AutoPlace(Entity prefab, string title, PlaceWhere where, Action<bool> done = null, Func<Entity, bool> sameKind = null)
        {
            autoQueue.Enqueue(new AutoJob { prefab = prefab, title = title, where = where, done = done, sameKind = sameKind });
            if (!JobRunning && autoNextFrame < 0) StartNextAuto();
        }

        private void StartNextAuto()
        {
            auto = null;
            while (autoQueue.Count > 0)
            {
                var job = autoQueue.Dequeue();
                if (!prefabs.TryGetPrefab<PrefabBase>(job.prefab, out var prefab)) continue;
                int money = Money();
                if (money >= 0 && em.HasComponent<PlaceableObjectData>(job.prefab) && em.GetComponentData<PlaceableObjectData>(job.prefab).m_ConstructionCost > money)
                {
                    Speech.Say("Not enough money for " + job.title, false);
                    job.done?.Invoke(false);
                    continue;
                }
                job.origin = Position;
                job.spots = AutoSpots(job.where, job.prefab, job.sameKind);
                if (job.where == PlaceWhere.Shore && job.spots.Count == 0)
                {
                    // No road comes near water: build one to the nearest shore, then the building.
                    string fail = StartShoreRoad(job, "no road comes near it");
                    if (fail == null) return;
                    Speech.Say(fail, false);
                    job.done?.Invoke(false);
                    continue;
                }
                if (job.spots.Count == 0) { Speech.Say("No roads to build beside yet", false); job.done?.Invoke(false); continue; }
                if (!toolSystem.ActivatePrefabTool(prefab)) { Speech.Say("Can't use " + job.title, false); job.done?.Invoke(false); continue; }
                lastTool = toolSystem.activeTool; lastPrefab = toolSystem.activePrefab;
                hinted.Add(toolSystem.activeTool?.toolID ?? "");
                job.startedAt = job.lastNews = Time.realtimeSinceStartup;
                job.index = -1;
                auto = job;
                Speech.Say("Finding a place for " + job.title + WhereWords(job.where) + ". Any key stops", false);
                NextAutoSpot();
                return;
            }
        }

        private void NextAutoSpot()
        {
            var job = auto;
            job.index++;
            if (job.index >= job.spots.Count)
            {
                // At the water, a road along the shore gives the building a place between road and water.
                if (job.where == PlaceWhere.Shore && !job.roadTried)
                {
                    auto = null;
                    string fail = StartShoreRoad(job, "no place by the water is beside a road");
                    if (fail == null) return;
                    auto = job;
                }
                FinishAuto(false, "Found no place for " + job.title + " beside the roads" + (job.lastWhy != null ? ". The game said: " + job.lastWhy : ""));
                return;
            }
            x = job.spots[job.index].x;
            z = job.spots[job.index].y;
            job.wait = 3;
            job.stable = 0;
        }

        private void AutoStep(Keyboard kb)
        {
            var job = auto;
            if (kb.anyKey.wasPressedThisFrame)
            {
                StopAllJobs();
                FinishAuto(false, "Stopped");
                return;
            }
            if (job.roadStep >= 0 && job.roadStep < 3) { RoadStep(job); return; }
            // Some buildings (landfills) switch the game to a tool for their lot once placed: count first.
            if (!(toolSystem.activeTool is ObjectToolSystem) && !(job.verifyUntil >= 0 && CountOf(job.prefab) > job.countBefore)) { FinishAuto(false, "The tool was switched off"); return; }
            float now = Time.realtimeSinceStartup;
            if (now - job.lastNews > 8f) { job.lastNews = now; Speech.Say("Still looking, " + job.index + " of " + job.spots.Count + " spots tried", false); }
            if (job.verifyUntil >= 0)
            {
                // Built only when the building is really there (the click can miss).
                if (CountOf(job.prefab) > job.countBefore)
                {
                    string street = NearestStreet(Position);
                    float d = Vector2.Distance(job.origin, Position);
                    FinishAuto(true, "Built " + job.title + (street != null ? " beside " + street : "") + ", " + (d < 8f ? "where you are" : Mathf.RoundToInt(d) + " meters " + Text.Compass(x - job.origin.x, z - job.origin.y) + " of where you were") + ". The cursor is on it");
                }
                else if (Time.frameCount > job.verifyUntil)
                {
                    Log.Write("AUTO click at " + Position + " built nothing");
                    job.verifyUntil = -1;
                    if (job.clicks >= 4) FinishAuto(false, "The game did not take " + job.title + " at the places tried" + (job.lastWhy != null ? ". It said: " + job.lastWhy : ""));
                    else NextAutoSpot();
                }
                return;
            }
            if (job.wait > 0) { job.wait--; return; }
            if (!centered) { job.stable = 0; return; }
            if (++job.stable < 3) return;
            bool allowed = tempErrorQuery.IsEmptyIgnoreFilter && !tempObjectQuery.IsEmptyIgnoreFilter && ToolAimsAtCursor();
            string why = ErrorReasons();
            // Joined to a road, or it gets no water, sewage or power (a shore building can face the water).
            if (allowed && why == null && !PreviewOnRoad()) why = "not beside a road";
            if (allowed && why == null && tempWarningQuery.IsEmptyIgnoreFilter)
            {
                // Build it here.
                moneyBefore = Money();
                if (moneyBefore >= 0) moneyCheckFrame = Time.frameCount + 25;
                job.countBefore = CountOf(job.prefab);
                job.clicks++;
                job.verifyUntil = Time.frameCount + 45;
                Click();
                return;
            }
            if (why != null) job.lastWhy = why;
            NextAutoSpot();
        }

        private void FinishAuto(bool ok, string message)
        {
            var job = auto;
            auto = null;
            // Leave the tool once the click has gone through.
            releaseFrame = Math.Max(releaseFrame, Time.frameCount + 2);
            // After a build, give the click time to go through; otherwise the tool goes off at once.
            autoToolOffFrame = Time.frameCount + (ok ? 6 : 0);
            if (!ok && job != null) { x = job.origin.x; z = job.origin.y; }
            Speech.Say(message, false);
            MapReader.Instance?.QuietAt(Position);
            job?.done?.Invoke(ok);
            NextSkillSoon();
        }
        private int autoToolOffFrame = -1, autoNextFrame = -1;

        private static string WhereWords(PlaceWhere w)
        {
            switch (w)
            {
                case PlaceWhere.NearHomes: return ", near the homes that need it most";
                case PlaceWhere.AwayFromHomes: return ", a little away from the homes";
                case PlaceWhere.Industrial: return ", by the industry, away from the homes";
                case PlaceWhere.Clean: return ", away from industry and pollution";
                case PlaceWhere.NearCursor: return ", near the cursor";
                default: return ", at the water";
            }
        }

        private void AutoTick(Keyboard kb)
        {
            PlannerTick();
            if (ConfirmTick(kb)) return;
            if (auto != null) { AutoStep(kb); return; }
            if (zoneJob != null) { ZoneStep(kb); return; }
            if (lineJob != null) { LineStep(kb); return; }
            if (clearJob != null) { ClearStep(kb); return; }
            if (tileJob != null) { TileStep(kb); return; }
            int f = Time.frameCount;
            if (autoToolOffFrame >= 0 && f >= autoToolOffFrame)
            {
                autoToolOffFrame = -1;
                if (toolSystem.activeTool != defaultTool) { toolSystem.activeTool = defaultTool; lastTool = defaultTool; lastPrefab = null; }
            }
            if (autoNextFrame >= 0 && f >= autoNextFrame)
            {
                autoNextFrame = -1;
                if (autoQueue.Count > 0) StartNextAuto();
                else if (skillQueue.Count > 0) { try { skillQueue.Dequeue()(); } catch (Exception e) { Log.Write("ERROR skill: " + e); } }
            }
        }

        // ------------------------------------------------------------------ where to look

        // Points along the city's streets (not highways), with spots to both sides of the road where a
        // building would stand, in the order to try them.
        private List<Vector2> AutoSpots(PlaceWhere where, Entity prefab = default, Func<Entity, bool> sameKind = null)
        {
            var roadPts = RoadPoints();
            var L = MakeLayout(MainNetwork(RoadQuery()));
            // Services: aim at the homes farthest from the buildings of the same service there are.
            Vector2 target = L.centre;
            if (where == PlaceWhere.NearHomes && sameKind != null && L.homes.Count > 0)
            {
                var same = new List<Vector2>();
                var sq = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Objects.Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>() } });
                using (var ents = sq.ToEntityArray(Allocator.Temp))
                    foreach (var b in ents)
                        if (sameKind(em.GetComponentData<PrefabRef>(b).m_Prefab)) { var t = em.GetComponentData<Game.Objects.Transform>(b).m_Position; same.Add(new Vector2(t.x, t.z)); }
                if (same.Count > 0)
                {
                    var sum = Vector2.zero; float wsum = 0f;
                    foreach (var h in L.homes)
                    {
                        float d = NearestOf(same, h);
                        if (d < 500f) continue;          // covered already
                        sum += h * d; wsum += d;
                    }
                    if (wsum > 0f) target = sum / wsum;
                    Log.Write("AUTO coverage: " + same.Count + " of the same, homes centre " + L.centre + ", aiming at " + target + ", " + Mathf.RoundToInt(NearestOf(same, target)) + " meters from the nearest one");
                }
            }
            float dNear(List<Vector2> list, Vector2 p, float none) => list.Count > 0 ? NearestOf(list, p) : none;
            // Zoned land is for growing buildings; road ends are for carrying streets on.
            bool OnZoned(Vector2 p)
            {
                for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++) if (L.zoned.Contains(Key8(p.x + i * 8f, p.y + j * 8f))) return true;
                return false;
            }
            float Layout(Vector2 p) => (OnZoned(p) ? 400f : 0f) + (dNear(L.roadEnds, p, 999f) < 32f ? 250f : 0f);
            // Water pumps away from sewage outlets, and outlets away from pumps (500 meters is better).
            var avoid = new List<Vector2>();
            bool pump = prefab != Entity.Null && em.HasComponent<WaterPumpingStationData>(prefab);
            bool outlet = prefab != Entity.Null && em.HasComponent<SewageOutletData>(prefab);
            if (pump || outlet)
            {
                var aq = em.CreateEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                    Any = pump ? new[] { ComponentType.ReadOnly<Game.Buildings.SewageOutlet>() } : new[] { ComponentType.ReadOnly<Game.Buildings.WaterPumpingStation>() },
                    None = new[] { ComponentType.ReadOnly<Temp>() },
                });
                using (var ts = aq.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
                    foreach (var t in ts) avoid.Add(new Vector2(t.m_Position.x, t.m_Position.z));
            }
            // Spots with a building on them are tried last (the cell grid of building centres, 16 meters).
            var taken = new HashSet<long>();
            long Cell16(float px, float pz) => ((long)Mathf.FloorToInt(px / 16f) << 32) ^ (uint)Mathf.FloorToInt(pz / 16f);
            var tq = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>() } });
            using (var ts = tq.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
                foreach (var t in ts) taken.Add(Cell16(t.m_Position.x, t.m_Position.z));
            bool Taken(Vector2 p)
            {
                for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++)
                    if (taken.Contains(Cell16(p.x + i * 12f, p.y + j * 12f))) return true;
                return false;
            }
            float Penalty(Vector2 p) { float pen = Taken(p) ? 2000f : 0f; if (!Owned(p)) pen += 100000f; foreach (var v in avoid) pen += Mathf.Max(0f, 500f - Vector2.Distance(p, v)); return pen + Layout(p); }
            var spots = new List<(Vector2 p, float score)>();
            if (roadPts.Count == 0) return new List<Vector2>();
            Vector2 homes = HomesCentre(roadPts);
            List<Vector2> shores = null;
            if (where == PlaceWhere.Shore)
            {
                // The waterline itself, near the roads: points with water on one side and dry ground
                // on the other, nearest a road first.
                shores = ShoreSamples(homes);
                var water = world.GetExistingSystemManaged<Game.Simulation.WaterSystem>();
                var data = water.GetSurfaceData(out var deps);
                deps.Complete();
                bool Wet(Vector2 q) => Game.Simulation.WaterUtils.SampleDepth(ref data, new Unity.Mathematics.float3(q.x, 0f, q.y)) > 0.05f;
                var seen = new HashSet<long>();
                foreach (var rp in roadPts)
                {
                    float near = float.MaxValue;
                    foreach (var s in shores) near = Mathf.Min(near, (rp.p - s).sqrMagnitude);
                    if (near > 160f * 160f) continue;
                    for (int gx = -10; gx <= 10; gx++)
                        for (int gz = -10; gz <= 10; gz++)
                        {
                            var q = new Vector2(Mathf.Round(rp.p.x / 8f + gx) * 8f, Mathf.Round(rp.p.y / 8f + gz) * 8f);
                            long key = ((long)Mathf.RoundToInt(q.x / 8f) << 32) ^ (uint)Mathf.RoundToInt(q.y / 8f);
                            if (!seen.Add(key)) continue;
                            bool w = Wet(q);
                            if (w == Wet(q + new Vector2(8f, 0f)) && w == Wet(q - new Vector2(8f, 0f)) && w == Wet(q + new Vector2(0f, 8f)) && w == Wet(q - new Vector2(0f, 8f))) continue;
                            float d = float.MaxValue;
                            foreach (var r2 in roadPts) d = Mathf.Min(d, (r2.p - q).sqrMagnitude);
                            spots.Add((q, Mathf.Sqrt(d) + (w ? 0f : 4f) + Penalty(q)));
                        }
                }
            }
            if (where != PlaceWhere.Shore)
            foreach (var rp in roadPts)
                foreach (float off in new[] { 28f, -28f, 40f, -40f })
                {
                    var p = rp.p + rp.side * off;
                    float score;
                    float dHomes = dNear(L.homes, p, Vector2.Distance(p, L.centre));
                    float dInd = dNear(L.industry, p, float.MaxValue);
                    float dDirty = Mathf.Min(dInd, dNear(L.polluters, p, float.MaxValue));
                    if (where == PlaceWhere.NearCursor) score = Vector2.Distance(p, Position);
                    else if (where == PlaceWhere.NearHomes) score = Vector2.Distance(p, target) + Mathf.Max(0f, 120f - dInd) * 2f;
                    else if (where == PlaceWhere.AwayFromHomes) score = Mathf.Abs(dHomes - 180f);
                    else if (where == PlaceWhere.Industrial)
                        score = (L.industry.Count > 0 ? dInd : Mathf.Abs(dHomes - 300f)) + Mathf.Max(0f, 250f - dHomes) * 4f;
                    else if (where == PlaceWhere.Clean)
                        score = Mathf.Abs(dHomes - 120f) + (dDirty < 300f ? (300f - dDirty) * 4f : 0f);
                    else
                    {
                        float best = float.MaxValue;
                        foreach (var s in shores) best = Mathf.Min(best, Vector2.Distance(p, s));
                        if (best > 120f) continue;
                        score = best;
                    }
                    spots.Add((p, score + Penalty(p)));
                }
            spots.RemoveAll(sp => sp.score >= 100000f);      // not your land: the game refuses ("Exceeds city limits")
            spots.Sort((a, b2) => a.score.CompareTo(b2.score));
            var result = new List<Vector2>();
            foreach (var s in spots)
            {
                // Not two tries in the same place.
                bool near = false;
                foreach (var r in result) if ((r - s.p).sqrMagnitude < 12f * 12f) { near = true; break; }
                if (!near) result.Add(s.p);
                if (result.Count >= 150) break;
            }
            return result;
        }

        private List<(Vector2 p, Vector2 side)> RoadPoints()
        {
            var roadPts = new List<(Vector2 p, Vector2 side)>();
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Curve>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            int total = 0, piped = 0;
            var main = MainNetwork(q);
            using (var edges = q.ToEntityArray(Allocator.Temp))
                foreach (var e in edges)
                {
                    string desc = MapReader.Instance?.DescribeEntity(e) ?? "";
                    if (desc.IndexOf("Highway", StringComparison.OrdinalIgnoreCase) >= 0 || desc.IndexOf("Bridge", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    total++;
                    // Only roads with water and sewage pipes in them (some of the map's own roads have none).
                    if (!CarriesPipes(e)) continue;
                    piped++;
                    if (main != null && !main.Contains(e)) continue;
                    var b = em.GetComponentData<Curve>(e).m_Bezier;
                    float len = em.GetComponentData<Curve>(e).m_Length;
                    int n = Mathf.Clamp(Mathf.CeilToInt(len / 24f), 1, 40);
                    for (int i = 0; i <= n; i++)
                    {
                        float t = i / (float)n, u = 1f - t;
                        float px = u * u * u * b.a.x + 3 * u * u * t * b.b.x + 3 * u * t * t * b.c.x + t * t * t * b.d.x;
                        float pz = u * u * u * b.a.z + 3 * u * u * t * b.b.z + 3 * u * t * t * b.c.z + t * t * t * b.d.z;
                        float dx = 3 * u * u * (b.b.x - b.a.x) + 6 * u * t * (b.c.x - b.b.x) + 3 * t * t * (b.d.x - b.c.x);
                        float dz = 3 * u * u * (b.b.z - b.a.z) + 6 * u * t * (b.c.z - b.b.z) + 3 * t * t * (b.d.z - b.c.z);
                        var dir = new Vector2(dx, dz);
                        if (dir.sqrMagnitude < 0.0001f) continue;
                        dir.Normalize();
                        roadPts.Add((new Vector2(px, pz), new Vector2(-dir.y, dir.x)));
                    }
                }
            if (total != lastRoadTotal || piped != lastRoadPiped) { lastRoadTotal = total; lastRoadPiped = piped; Log.Write("AUTO roads " + total + ", with pipes " + piped + ", city network " + (main != null ? main.Count : -1)); }
            return roadPts;
        }
        private int lastRoadTotal = -1, lastRoadPiped = -1;

        // The roads joined to each other (not through highways, which carry no pipes) that most
        // buildings stand on: the city's own network. A separate road from another highway exit
        // would get a pump or outlet nobody is joined to.
        private HashSet<Entity> MainNetwork(EntityQuery roadQuery)
        {
            var parent = new Dictionary<Entity, Entity>();
            Entity Find(Entity n)
            {
                while (parent.TryGetValue(n, out var p) && p != n) { if (parent.TryGetValue(p, out var gp)) parent[n] = gp; n = p; }
                return n;
            }
            void Union(Entity a, Entity b)
            {
                if (!parent.ContainsKey(a)) parent[a] = a;
                if (!parent.ContainsKey(b)) parent[b] = b;
                var ra = Find(a); var rb = Find(b);
                if (ra != rb) parent[ra] = rb;
            }
            var edges = new List<Entity>();
            using (var list = roadQuery.ToEntityArray(Allocator.Temp))
                foreach (var e in list)
                {
                    string desc = MapReader.Instance?.DescribeEntity(e) ?? "";
                    if (desc.IndexOf("Highway", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var ed = em.GetComponentData<Edge>(e);
                    Union(ed.m_Start, ed.m_End);
                    edges.Add(e);
                }
            if (edges.Count == 0) return null;
            var weight = new Dictionary<Entity, int>();
            var edgeSet = new HashSet<Entity>(edges);
            // Road on your own land counts; road outside it (the map's roads to the highway) hardly does.
            foreach (var e in edges)
            {
                var r = Find(em.GetComponentData<Edge>(e).m_Start);
                var mid = Colossal.Mathematics.MathUtils.Position(em.GetComponentData<Curve>(e).m_Bezier, 0.5f);
                int add = Owned(new Vector2(mid.x, mid.z)) ? 10 : 1;
                weight[r] = (weight.TryGetValue(r, out var w) ? w : 0) + add;
            }
            var bq = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>() }, None = new[] { ComponentType.ReadOnly<Temp>() } });
            using (var bs = bq.ToComponentDataArray<Building>(Allocator.Temp))
                foreach (var b in bs)
                    if (b.m_RoadEdge != Entity.Null && edgeSet.Contains(b.m_RoadEdge))
                    {
                        var r = Find(em.GetComponentData<Edge>(b.m_RoadEdge).m_Start);
                        weight[r] += 20;   // a building counts for more than a piece of road
                    }
            Entity best = Entity.Null; int bw = -1;
            foreach (var kv in weight) if (kv.Value > bw) { bw = kv.Value; best = kv.Key; }
            var main = new HashSet<Entity>();
            foreach (var e in edges) if (Find(em.GetComponentData<Edge>(e).m_Start) == best) main.Add(e);
            return main;
        }

        private bool CarriesPipes(Entity edge)
        {
            if (!em.HasBuffer<Game.Net.SubLane>(edge)) return false;
            var lanes = em.GetBuffer<Game.Net.SubLane>(edge, true);
            UtilityTypes have = UtilityTypes.None;
            for (int i = 0; i < lanes.Length; i++)
            {
                var l = lanes[i].m_SubLane;
                if (!em.HasComponent<Game.Net.UtilityLane>(l) || !em.HasComponent<PrefabRef>(l)) continue;
                var pf = em.GetComponentData<PrefabRef>(l).m_Prefab;
                if (em.HasComponent<UtilityLaneData>(pf)) have |= em.GetComponentData<UtilityLaneData>(pf).m_UtilityTypes;
            }
            return (have & (UtilityTypes.WaterPipe | UtilityTypes.SewagePipe)) == (UtilityTypes.WaterPipe | UtilityTypes.SewagePipe);
        }

        // The middle of the homes, or of the roads when there are no homes yet.
        private Vector2 HomesCentre(List<(Vector2 p, Vector2 side)> roadPts)
        {
            var sum = Vector2.zero; int n = 0;
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.ReadOnly<PrefabRef>());
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var b in list)
                {
                    var pf = em.GetComponentData<PrefabRef>(b).m_Prefab;
                    if (!em.HasComponent<SpawnableBuildingData>(pf)) continue;
                    var zone = em.GetComponentData<SpawnableBuildingData>(pf).m_ZonePrefab;
                    if (zone == Entity.Null || !em.HasComponent<ZoneData>(zone) || em.GetComponentData<ZoneData>(zone).m_AreaType != Game.Zones.AreaType.Residential) continue;
                    var t = em.GetComponentData<Game.Objects.Transform>(b).m_Position;
                    sum += new Vector2(t.x, t.z); n++;
                }
            if (n > 0) return sum / n;
            foreach (var rp in roadPts) { sum += rp.p; n++; }
            return n > 0 ? sum / n : Position;
        }

        // Points of water around the city (every 16 meters out to 3 km from the centre).
        private List<Vector2> ShoreSamples(Vector2 centre)
        {
            var list = new List<Vector2>();
            try
            {
                var water = world.GetExistingSystemManaged<Game.Simulation.WaterSystem>();
                var data = water.GetSurfaceData(out var deps);
                deps.Complete();
                for (float r = 16f; r <= 3000f; r += 16f)
                {
                    int n = Mathf.Max(8, Mathf.CeilToInt(2 * Mathf.PI * r / 16f));
                    for (int i = 0; i < n; i++)
                    {
                        float a = i * 2 * Mathf.PI / n;
                        var p = centre + new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * r;
                        if (Game.Simulation.WaterUtils.SampleDepth(ref data, new Unity.Mathematics.float3(p.x, 0f, p.y)) > 1f) list.Add(p);
                    }
                    if (list.Count > 4000) break;
                }
            }
            catch (Exception e) { Log.Write("ERROR shore samples: " + e.Message); }
            return list;
        }

        // Building the road to the shore: the tool's start on the street, a click at the shore end,
        // a short piece along the shore if there is room, then a check that the road is really there,
        // and on to the building.
        private string StartShoreRoad(AutoJob job, string reason)
        {
            job.roadTried = true;
            var road = RoadPrefab();
            if (road == null || !ShoreRoad(out job.roadA, out job.roadB, out job.roadC))
                return job.title + " needs water, but " + reason + ", and no shore on your land was found to build a road to. Control Page Down to Water finds the water";
            if (!toolSystem.ActivatePrefabTool(road)) return "Can't use the road tool";
            if (toolSystem.activeTool is NetToolSystem nts) nts.mode = NetToolSystem.Mode.Straight;
            lastTool = toolSystem.activeTool; lastPrefab = toolSystem.activePrefab;
            hinted.Add(toolSystem.activeTool?.toolID ?? "");
            job.startedAt = job.lastNews = Time.realtimeSinceStartup;
            job.roadStep = 0;
            job.roadTries = 0;
            job.verifyUntil = -1;
            job.roadEdges = EdgeCount();
            x = job.roadA.x; z = job.roadA.y;
            job.wait = 3; job.stable = 0;
            auto = job;
            Speech.Say(job.title + " needs water, and " + reason + ". Building a road " + Mathf.RoundToInt(Vector2.Distance(job.roadA, job.roadB)) + " meters " + Text.Compass(job.roadB.x - job.roadA.x, job.roadB.y - job.roadA.y) + " to the shore first" + (job.roadC != null ? ", and a short piece along it" : "") + ". Any key stops", false);
            return null;
        }

        private void RoadStep(AutoJob job)
        {
            if (!(toolSystem.activeTool is NetToolSystem)) { FinishAuto(false, "The tool was switched off"); return; }
            if (job.verifyUntil >= 0)
            {
                // Give the last click time to go through before the tool changes.
                if (Time.frameCount < job.verifyFrom) return;
                if (EdgeCount() > job.roadEdges)
                {
                    job.verifyUntil = -1;
                    job.roadStep = 3;
                    string news = "Road to the shore built";
                    // Now the building, along the new road.
                    job.spots = AutoSpots(PlaceWhere.Shore, job.prefab);
                    if (job.spots.Count == 0 || !prefabs.TryGetPrefab<PrefabBase>(job.prefab, out var pb) || !toolSystem.ActivatePrefabTool(pb))
                    { FinishAuto(false, news + ", but no place for " + job.title + " was found beside it"); return; }
                    lastTool = toolSystem.activeTool; lastPrefab = toolSystem.activePrefab;
                    Speech.Say(news + ". Finding a place for " + job.title + " at the water", false);
                    job.index = -1;
                    job.clicks = 0;
                    job.lastWhy = null;
                    NextAutoSpot();
                }
                else if (Time.frameCount > job.verifyUntil)
                {
                    job.verifyUntil = -1;
                    FinishAuto(false, "The road to the shore could not be built" + (job.lastWhy != null ? ": " + job.lastWhy : "") + ". Try building one yourself: Control Page Down to Water finds the shore");
                }
                return;
            }
            if (job.wait > 0) { job.wait--; return; }
            if (!centered) { job.stable = 0; return; }
            if (++job.stable < 4) return;
            if (!ToolAimsAtCursor())
            {
                if (++job.roadTries > 120) FinishAuto(false, "The road tool did not aim at the shore road");
                return;
            }
            if (job.roadStep == 0)
            {
                Click();
                job.roadStep = 1;
                x = job.roadB.x; z = job.roadB.y;
                job.wait = 6; job.stable = 0;
                return;
            }
            string why = ErrorReasons();
            bool bad = !tempErrorQuery.IsEmptyIgnoreFilter || why != null;
            if (job.roadStep == 1)
            {
                if (bad) { FinishAuto(false, "The road to the shore can't be built" + (why != null ? ": " + why : "") + ". Try building one yourself: Control Page Down to Water finds the shore"); return; }
                moneyBefore = Money();
                Click();
                if (job.roadC != null)
                {
                    // The tool carries on from the shore end: the piece along the shore.
                    job.roadStep = 2;
                    x = job.roadC.Value.x; z = job.roadC.Value.y;
                    job.wait = 8; job.stable = 0;
                    return;
                }
            }
            else if (!bad) Click();   // the piece along the shore, when the game takes it
            else Log.Write("AUTO shore piece refused at " + Position + ": " + (why ?? "an error"));
            if (moneyBefore >= 0) moneyCheckFrame = Time.frameCount + 25;
            job.verifyFrom = Time.frameCount + 15;
            job.verifyUntil = Time.frameCount + 60;
        }

        private int EdgeCount()
        {
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Road>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            return q.CalculateEntityCount();
        }

        // The road for reaching the shore: the Two-Lane Road, else the cheapest unlocked small road.
        private PrefabBase RoadPrefab()
        {
            var list = menu.Assets(p => em.HasComponent<RoadData>(p) && em.HasComponent<PlaceableNetData>(p));
            BuildMenu.Asset best = default;
            foreach (var a in list)
            {
                if (a.locked) continue;
                if (a.title == "Two-Lane Road") { best = a; break; }
                if (best.entity == Entity.Null) best = a;
            }
            return best.entity != Entity.Null && prefabs.TryGetPrefab<PrefabBase>(best.entity, out var p2) ? p2 : null;
        }

        // From a point of a street to water on the city's own land: the road stops about 10 meters
        // short of the water, with a short piece along the shore. Several places are tried, nearest
        // first; one that crosses water, leaves your land or climbs too steeply is skipped.
        private bool ShoreRoad(out Vector2 a, out Vector2 b, out Vector2? c)
        {
            a = b = Vector2.zero;
            c = null;
            var pts = RoadPoints();
            if (pts.Count == 0) return false;
            var shores = ShoreSamples(HomesCentre(pts));
            var pairs = new List<(Vector2 a, Vector2 s, float d)>();
            foreach (var s in shores)
            {
                if (!Owned(s)) continue;
                float best = float.MaxValue; Vector2 bp = default;
                foreach (var rp in pts) { float d = (rp.p - s).sqrMagnitude; if (d < best) { best = d; bp = rp.p; } }
                if (best < float.MaxValue) pairs.Add((bp, s, Mathf.Sqrt(best)));
            }
            pairs.Sort((p, q) => p.d.CompareTo(q.d));
            var water = world.GetExistingSystemManaged<Game.Simulation.WaterSystem>();
            var data = water.GetSurfaceData(out var deps);
            deps.Complete();
            var terrain = world.GetExistingSystemManaged<Game.Simulation.TerrainSystem>();
            var hdata = terrain.GetHeightData();
            float Height(Vector2 p) => Game.Simulation.TerrainUtils.SampleHeight(ref hdata, new Unity.Mathematics.float3(p.x, 0f, p.y));
            bool Wet(Vector2 q) => Game.Simulation.WaterUtils.SampleDepth(ref data, new Unity.Mathematics.float3(q.x, 0f, q.y)) > 0.02f;
            bool Gentle(Vector2 from, Vector2 to)
            {
                float l = Vector2.Distance(from, to);
                var d = (to - from) / Mathf.Max(l, 0.01f);
                for (float t = 0f; t + 8f <= l; t += 8f) if (Mathf.Abs(Height(from + d * (t + 8f)) - Height(from + d * t)) > 1.2f) return false;
                return true;
            }
            bool Dry(Vector2 from, Vector2 to)
            {
                var d = to - from; float l = d.magnitude; if (l < 1f) return false;
                var n = new Vector2(-d.y, d.x) / l;
                for (float t = 0f; t <= l; t += 4f)
                    foreach (float o in new[] { 0f, 8f, -8f })
                    {
                        var q = from + d / l * t + n * o;
                        if (Wet(q) || !Owned(q)) return false;
                    }
                return Gentle(from, to);
            }
            var tried = new List<Vector2>();
            int count = 0;
            foreach (var pr in pairs)
            {
                if (pr.d < 4f || pr.d > 1500f) continue;
                if (tried.Exists(t => (t - pr.a).sqrMagnitude < 24f * 24f)) continue;
                tried.Add(pr.a);
                if (++count > 25) break;
                var a0 = pr.a;
                var dir = (pr.s - a0) / pr.d;
                var side = new Vector2(-dir.y, dir.x);
                // Walk out from the street; stop before the first wet ground under the road or beside it.
                float wet = pr.d;
                for (float t = 0f; t <= pr.d; t += 4f)
                {
                    var q = a0 + dir * t;
                    if (Wet(q) || Wet(q + side * 8f) || Wet(q - side * 8f)) { wet = t; break; }
                }
                float end = Mathf.Floor((wet - 10f) / 4f) * 4f;
                Vector2? Along(Vector2 from)
                {
                    foreach (float l in new[] { 64f, 48f, 32f })
                        foreach (float sg in new[] { 1f, -1f })
                        {
                            var to = from + side * sg * l;
                            if (Dry(from, to)) return to;
                        }
                    return null;
                }
                Vector2 b0; Vector2? c0 = null;
                if (end >= 8f)
                {
                    b0 = a0 + dir * end;
                    if (!Gentle(a0, b0)) continue;
                    c0 = Along(b0);
                }
                else
                {
                    // The street is near the water already: only the piece along the shore, from it.
                    var along = Along(a0);
                    if (along == null) continue;
                    b0 = along.Value;
                }
                a = a0; b = b0; c = c0;
                Log.Write("AUTO shore road from " + a + " to " + b + (c != null ? " then " + c.Value : "") + ", water at " + wet + " of " + pr.d + " (place " + count + ")");
                return true;
            }
            return false;
        }

        // The tool's preview of the building has a road at its front (the game links it to one).
        private EntityQuery tempBuildingQuery;
        private bool tempBuildingQueryMade;
        private bool PreviewOnRoad()
        {
            if (!tempBuildingQueryMade) { tempBuildingQuery = em.CreateEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Building>()); tempBuildingQueryMade = true; }
            using (var list = tempBuildingQuery.ToComponentDataArray<Building>(Allocator.Temp))
            {
                if (list.Length == 0) return true;
                foreach (var b in list) if (b.m_RoadEdge != Entity.Null) return true;
                return false;
            }
        }

        // How many of this building stand in the city (not the tool's preview).
        private int CountOf(Entity prefab)
        {
            int n = 0;
            // Buildings, or any placed object (props, trees) for things that are not buildings.
            bool building = em.HasComponent<BuildingData>(prefab);
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = building ? new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() } : new[] { ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using (var list = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                foreach (var p in list) if (p.m_Prefab == prefab) n++;
            return n;
        }

        private string NearestStreet(Vector2 at)
        {
            Vector2 p; string t;
            if (scanner.Nearest("Roads", at, null, out p, out t))
            {
                int comma = t.IndexOf(',');
                return comma > 0 ? t.Substring(0, comma) : t;
            }
            return null;
        }
    }
}
