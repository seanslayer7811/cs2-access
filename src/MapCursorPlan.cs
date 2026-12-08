using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace CS2Access
{
    /// <summary>
    /// Typed requests for the City helper ("build me a small grid of streets with 3 blocks of homes
    /// near the water"). The planner program (planner\CS2AccessPlanner.exe beside the mod) turns the
    /// words into steps, with Claude when an API key is set up, else by reading the words itself; the
    /// steps then run one after another with the helper's skills. Also here: building a grid of streets.
    /// </summary>
    internal partial class MapCursor
    {
        // ------------------------------------------------------------------ asking the planner

        private volatile string plannerResult;
        private volatile bool plannerBusy;
        private bool throttled;
        private int savedVSync, savedFps;
        private float plannerStarted, plannerNews;
        public string LastRequest { get; private set; }

        private static string PlannerPath()
        {
            var tries = new List<string>();
            try
            {
                string loc = typeof(MapCursor).Assembly.Location;
                if (!string.IsNullOrEmpty(loc)) tries.Add(Path.Combine(Path.GetDirectoryName(loc), "planner", "CS2AccessPlanner.exe"));
            }
            catch { }
            tries.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Colossal Order", "Cities Skylines II", "Mods", "CS2Access", "planner", "CS2AccessPlanner.exe"));
            foreach (var t in tries) if (File.Exists(t)) return t;
            return null;
        }

        private float lastWarm = -9999f;

        /// <summary>Load the local AI model ahead of time (when the player starts typing), so the answer comes sooner.</summary>
        public void WarmPlanner()
        {
            if (Time.realtimeSinceStartup - lastWarm < 1200f) return;
            string exe = PlannerPath();
            if (exe == null) return;
            lastWarm = Time.realtimeSinceStartup;
            // Starting a process can take a second: never on the game's thread.
            new Thread(() =>
            {
                try { using (Process.Start(new ProcessStartInfo(exe, "--warmup") { UseShellExecute = false, CreateNoWindow = true })) { } }
                catch (Exception e) { Log.Write("WARMUP failed: " + e.Message); }
            }) { IsBackground = true }.Start();
        }

        /// <summary>Send a typed request to the planner; the plan runs when it answers.</summary>
        public void AskPlanner(string request)
        {
            if (plannerBusy) { Speech.Say("Still working on the last request"); return; }
            string exe = PlannerPath();
            if (exe == null) { Speech.Say("The planner program is missing. Install the mod again"); return; }
            LastRequest = request;
            string input = "{\"request\":" + Json(request) + ",\"city\":" + CityDescription() + ",\"assets\":" + AssetNamesJson() + "}";
            plannerBusy = true;
            plannerResult = null;
            // The AI on this computer shares the graphics card with the game: draw fewer frames while it thinks.
            try { savedVSync = QualitySettings.vSyncCount; savedFps = Application.targetFrameRate; QualitySettings.vSyncCount = 0; Application.targetFrameRate = 10; throttled = true; } catch { }
            plannerStarted = plannerNews = Time.realtimeSinceStartup;
            Speech.Say("Thinking about: " + request);
            var thread = new Thread(() =>
            {
                string result;
                try
                {
                    var psi = new ProcessStartInfo(exe)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                    };
                    using (var p = Process.Start(psi))
                    {
                        var bytes = new UTF8Encoding(false).GetBytes(input);
                        p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                        p.StandardInput.Close();
                        string err = null;
                        var errThread = new Thread(() => { try { err = p.StandardError.ReadToEnd(); } catch { } }) { IsBackground = true };
                        errThread.Start();
                        result = p.StandardOutput.ReadToEnd();
                        if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } result = "REPLY|The planner took too long"; }
                        errThread.Join(2000);
                        if (!string.IsNullOrEmpty(err)) Log.Write("PLANNER stderr: " + err.Replace("\r", " ").Replace("\n", " "));
                    }
                }
                catch (Exception e) { result = "REPLY|The planner could not start: " + e.Message; }
                plannerResult = result ?? "";
            }) { IsBackground = true };
            thread.Start();
        }

        // Called every frame: the planner's answer, when it comes, starts the plan.
        private void PlannerTick()
        {
            if (!plannerBusy) return;
            float now = Time.realtimeSinceStartup;
            string result = plannerResult;
            if (result == null)
            {
                if (now - plannerNews > 8f) { plannerNews = now; Speech.Say("Still thinking", false); }
                return;
            }
            plannerBusy = false;
            plannerResult = null;
            if (throttled) { try { QualitySettings.vSyncCount = savedVSync; Application.targetFrameRate = savedFps; } catch { } throttled = false; }
            Log.Write("PLANNER " + result.Replace("\r", "").Replace("\n", " || "));
            RunPlan(result);
        }

        private static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32) sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        // What the planner should know: money, size, demand, what each system has, what can be zoned.
        private string CityDescription()
        {
            var parts = new List<string>();
            void Add(string k, string v) => parts.Add(Json(k) + ":" + v);
            try
            {
                int money = Money();
                Add("money", Json(money < 0 ? "unlimited" : money.ToString("N0", CultureInfo.InvariantCulture)));
                var city = world.GetExistingSystemManaged<CitySystem>()?.City ?? Entity.Null;
                if (city != Entity.Null && em.HasComponent<Game.City.Population>(city)) Add("population", em.GetComponentData<Game.City.Population>(city).m_Population.ToString());
                Add("milestone", MilestoneReached().ToString());
                var needs = ZoneNeeds(out int free);
                Add("free_zonable_cells_beside_roads", free.ToString());
                var zn = new List<string>();
                foreach (var n in needs) zn.Add(Json(n.name + ": demand " + Demand(n.demand) + ", " + n.empty + " zoned cells still empty" + (n.locked ? ", locked" : "")));
                Add("zones", "[" + string.Join(",", zn) + "]");
                var sys = new List<string>();
                foreach (var s in helper.SystemSummaries()) sys.Add(Json(s));
                Add("systems", "[" + string.Join(",", sys) + "]");
                var L = MakeLayout(MainNetwork(RoadQuery()));
                var shore = NearestShore(L.centre);
                Add("water", Json(shore == null ? "no water found within 3 km" : "the nearest water is " + Mathf.RoundToInt(Vector2.Distance(shore.Value, L.centre)) + " meters " + Text.Compass(shore.Value.x - L.centre.x, shore.Value.y - L.centre.y) + " of the middle of the city"));
                Add("open_road_ends", L.roadEnds.Count.ToString());
                Add("land", Json(LandWords(out _)));
                var pol = new List<string>();
                foreach (var p in CityPolicies()) if (!p.locked) pol.Add(Json(p.name + (p.active ? " (on)" : " (off)")));
                Add("policies", "[" + string.Join(",", pol) + "]");
                Add("taxes_percent", TaxRate.ToString());
                var kinds = new Dictionary<string, int>();
                var bq = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } });
                using (var bl = bq.ToEntityArray(Allocator.Temp))
                    foreach (var b in bl) { string t = MapReader.Instance?.TypeName(b); if (t != null) kinds[t] = (kinds.TryGetValue(t, out var kn) ? kn : 0) + 1; }
                var kl = new List<KeyValuePair<string, int>>(kinds);
                kl.Sort((p1, p2) => p2.Value.CompareTo(p1.Value));
                var ks = new List<string>();
                for (int i = 0; i < kl.Count && i < 40; i++) ks.Add(Json(kl[i].Key + " x" + kl[i].Value));
                Add("buildings", "[" + string.Join(",", ks) + "]");
                var streets = new HashSet<string>();
                using (var rl = RoadQuery().ToEntityArray(Allocator.Temp))
                    foreach (var e in rl) { string sn = MapReader.Instance?.StreetOf(e); if (sn != null && streets.Count < 60) streets.Add(sn); }
                var ss = new List<string>(); foreach (var sn in streets) ss.Add(Json(sn));
                Add("streets", "[" + string.Join(",", ss) + "]");
                var probs = ProblemCounts();
                var ps = new List<string>(); foreach (var kv in probs) ps.Add(Json(kv.Key + " at " + kv.Value + " buildings"));
                Add("problems", "[" + string.Join(",", ps) + "]");
                Add("alerts", Json((PowerAlert() ?? "") + " " + (WaterAlert(false) ?? "") + " " + (WaterAlert(true) ?? "")));
                string here = MapReader.Instance?.CursorRoad();
                var hb = MapReader.Instance != null ? MapReader.Instance.CursorBuilding() : Entity.Null;
                Add("at_cursor", Json(hb != Entity.Null ? MapReader.Instance.BuildingName(hb) + " (" + MapReader.Instance.TypeName(hb) + ")" : here ?? "nothing"));
            }
            catch (Exception e) { Log.Write("ERROR city description: " + e.Message); }
            return "{" + string.Join(",", parts) + "}";
        }

        private Vector2? NearestShore(Vector2 from)
        {
            var shores = ShoreSamples(from);
            if (shores.Count == 0) return null;
            float best = float.MaxValue; Vector2 b = default;
            // Water on your own land (or touching it) first.
            foreach (var s in shores) { if (!Owned(s) && !Owned(s + (from - s).normalized * 64f)) continue; float d = (s - from).sqrMagnitude; if (d < best) { best = d; b = s; } }
            int ownedN = 0; foreach (var s in shores) if (Owned(s)) ownedN++;
            Log.Write("SHORE from " + from + ": " + shores.Count + " water points, " + ownedN + " on your land, nearest owned " + (best == float.MaxValue ? "none" : b.ToString()));
            if (best == float.MaxValue) foreach (var s in shores) { float d = (s - from).sqrMagnitude; if (d < best) { best = d; b = s; } }
            return b;
        }

        // ------------------------------------------------------------------ running a plan

        private HashSet<Entity> lastBuiltEdges;     // the streets the last grid or street made
        private Vector2? lastBuiltCentre;

        private void RunPlan(string text)
        {
            string reply = null;
            var steps = new List<Dictionary<string, string>>();
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("REPLY|", StringComparison.Ordinal)) reply = line.Substring(6);
                else if (line.StartsWith("STEP", StringComparison.Ordinal))
                {
                    var d = new Dictionary<string, string>();
                    foreach (var part in line.Split('|'))
                    {
                        int eq = part.IndexOf('=');
                        if (eq > 0) d[part.Substring(0, eq)] = part.Substring(eq + 1);
                    }
                    if (d.ContainsKey("action")) steps.Add(d);
                }
            }
            // Steps that say what they did themselves need no "doing this" first.
            bool speaks = steps.Count > 0 && steps.TrueForAll(s => G(s, "action") == "go_to" || G(s, "action") == "say" && G(s, "text") == "@overview" || G(s, "action") == "speed" && GI(s, "count", 1) > 0);
            if (steps.Count == 0) { Notify(reply ?? "The planner gave no answer"); return; }
            // Deleting needs a yes first: say exactly what would go.
            var warn = new List<string>();
            var nothing = new List<string>();
            foreach (var s in steps.ToArray())
            {
                string act = G(s, "action");
                if (act == "delete")
                {
                    var t = DeleteTargets(G(s, "name"), G(s, "where", "nearest"), GI(s, "count", 1));
                    s["resolved"] = "1";
                    pendingTargets[s] = t;
                    if (t.Count == 0) { nothing.Add("Nothing to delete: nothing matches " + (G(s, "name") == "" ? "what is at the cursor" : G(s, "name"))); steps.Remove(s); }
                    else warn.Add(DescribeTargets(t));
                }
                else if (act == "dezone")
                {
                    var k = ZoneClassOf(G(s, "kind"));
                    string kw = k == null ? "" : ZoneClassWords(k.Value) + " ";
                    bool city = k != null && G(s, "name") == "" && G(s, "where") != "cursor";
                    int cells = city ? ZonedCells(k.Value) : -1;
                    if (cells == 0) { nothing.Add("No " + kw + "zoning in the city to take off"); steps.Remove(s); continue; }
                    warn.Add("the " + kw + "zoning " + (G(s, "name") != "" ? "along " + G(s, "name") : city ? "in the whole city, " + cells + " cells" : "at the cursor"));
                }
            }
            // What it is about to do, unless nothing is left to do or the steps say it themselves.
            if (!speaks && steps.Count > 0) Notify(reply ?? "OK");
            foreach (var n in nothing) Notify(n);
            if (steps.Count == 0) return;
            if (warn.Count > 0)
            {
                pendingSteps = steps;
                Notify("This will remove " + string.Join("; and ", warn) + ". Press Enter to go ahead, or Escape to cancel");
                return;
            }
            StartSteps(steps);
        }

        private List<Dictionary<string, string>> pendingSteps;
        private int keyUsedFrame = -1;
        private readonly Dictionary<Dictionary<string, string>, List<Entity>> pendingTargets = new Dictionary<Dictionary<string, string>, List<Entity>>();

        /// <summary>How many cells of a kind of zone the city has.</summary>
        private int ZonedCells(ZoneClass kind)
        {
            var zs = world.GetExistingSystemManaged<Game.Prefabs.ZoneSystem>();
            var kindOf = new Dictionary<ushort, bool>();
            int n = 0;
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Zones.Block>(), ComponentType.ReadOnly<Game.Zones.Cell>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using (var blocks = q.ToEntityArray(Allocator.Temp))
                foreach (var be in blocks)
                {
                    var cells = em.GetBuffer<Game.Zones.Cell>(be, true);
                    for (int i = 0; i < cells.Length; i++)
                    {
                        var c = cells[i];
                        if (c.m_Zone.m_Index == 0 || (c.m_State & Game.Zones.CellFlags.Visible) == 0) continue;
                        if (!kindOf.TryGetValue(c.m_Zone.m_Index, out var w))
                        {
                            Entity zp = Entity.Null;
                            try { zp = zs.GetPrefab(new Game.Zones.ZoneType { m_Index = c.m_Zone.m_Index }); } catch { }
                            kindOf[c.m_Zone.m_Index] = w = zp != Entity.Null && ClassOfZonePrefab(zp) == kind;
                        }
                        if (w) n++;
                    }
                }
            return n;
        }

        private static readonly HashSet<string> Quick =new HashSet<string> { "taxes", "zone_tax", "budget", "speed", "say", "policy", "go_to" };

        private void StartSteps(List<Dictionary<string, string>> steps)
        {
            foreach (var s in steps) PlanStep(s);
            // "Finished" only after work that takes a while; a tax, budget, speed or answer says itself.
            bool long_ = steps.Count > 1 || steps.Exists(s => !Quick.Contains(G(s, "action")));
            if (long_) EnqueueSkill(FinishWhenDone);
        }

        // Steps can queue more work as they run (fixing builds what is missing): "Finished" waits for all of it.
        private void FinishWhenDone()
        {
            if (skillQueue.Count > 0 || autoQueue.Count > 0 || JobRunning) { EnqueueSkill(FinishWhenDone); NextSkillSoon(); return; }
            Notify("Finished: " + (LastRequest ?? "your request"));
            NextSkillSoon();
        }

        // Enter or Escape while a plan waits for a yes.
        private bool ConfirmTick(UnityEngine.InputSystem.Keyboard kb)
        {
            if (pendingSteps == null) return false;
            keyUsedFrame = Time.frameCount;     // the key answers the question, nothing else
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
            {
                var steps = pendingSteps; pendingSteps = null;
                Speech.Say("Going ahead");
                StartSteps(steps);
            }
            else if (kb.escapeKey.wasPressedThisFrame) { pendingSteps = null; pendingTargets.Clear(); Notify("Cancelled; nothing was changed"); }
            else if (kb.anyKey.wasPressedThisFrame) Speech.Say("Enter to go ahead, Escape to cancel");
            return true;
        }

        private string DescribeTargets(List<Entity> t)
        {
            var types = new Dictionary<string, int>();
            var order = new List<string>();
            var streets = new HashSet<string>();
            int buildings = 0, roads = 0;
            foreach (var e in t)
            {
                if (em.HasComponent<Building>(e))
                {
                    buildings++;
                    string n = MapReader.Instance?.TypeName(e) ?? "building";
                    if (!types.ContainsKey(n)) { types[n] = 0; order.Add(n); }
                    types[n]++;
                }
                else { roads++; streets.Add(MapReader.Instance?.StreetOf(e) ?? "?"); }
            }
            order.Sort((p1, p2) => types[p2].CompareTo(types[p1]));
            var parts = new List<string>();
            if (buildings > 0)
            {
                var kinds = order.ConvertAll(n => (types[n] > 1 ? types[n] + " " : "") + n);
                parts.Add(buildings + (buildings == 1 ? " building" : " buildings") + " (" + string.Join(", ", kinds.GetRange(0, Math.Min(6, kinds.Count))) + (kinds.Count > 6 ? ", and more" : "") + ")");
            }
            if (roads > 0)
            {
                if (streets.Count == 1) { foreach (var sn in streets) parts.Add(roads == 1 ? "a piece of " + sn : roads + " pieces of " + sn); }
                else parts.Add(roads + " road pieces on " + streets.Count + " streets");
            }
            return string.Join(" and ", parts);
        }
        // What "delete X" means: the thing at the cursor, or buildings and road pieces whose type,
        // name or street matches, nearest the cursor first.
        public List<Entity> DeleteTargets(string name, string where, int count)
        {
            var list = new List<Entity>();
            var reader = MapReader.Instance;
            if (reader == null) return list;
            name = (name ?? "").Trim().ToLowerInvariant();
            if (where == "cursor" || name == "")
            {
                var b = reader.CursorBuilding();
                if (b != Entity.Null) { list.Add(b); return list; }
                var r = reader.CursorRoadEdge();
                if (r != Entity.Null) list.Add(r);
                return list;
            }
            if (name.Contains("abandon") || name.Contains("ruin")) return ClearTargets();
            // The whole city (or all its buildings, or all its roads): everything built on your land
            // except the highways and the roads out of the map, which the game keeps.
            bool everything = Regex(name, @"^(the |my |this )?(entire |whole )?(city|town)$|^everything$|^(the )?(entire|whole) (city|town|map)|^it all$");
            bool allBuildings = everything || Regex(name, @"^(all )?(the )?buildings?$");
            bool allRoads = everything || Regex(name, @"^(all )?(the )?(roads?|streets?)$");
            if (allBuildings || allRoads)
            {
                if (allBuildings)
                {
                    var bq2 = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Game.Objects.OutsideConnection>(), ComponentType.ReadOnly<Owner>() } });
                    using (var bl = bq2.ToEntityArray(Allocator.Temp))
                        foreach (var b in bl)
                        {
                            // The map's own landmarks (ruins, monuments) are not part of the city.
                            if (em.HasComponent<Native>(b)) continue;
                            var bp = em.GetComponentData<Game.Objects.Transform>(b).m_Position;
                            if (!Owned(new Vector2(bp.x, bp.z))) continue;
                            list.Add(b);
                        }
                }
                if (allRoads || everything)
                {
                    var nq = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() } });
                    using (var el = nq.ToEntityArray(Allocator.Temp))
                        foreach (var e in el)
                        {
                            if (allRoads && !everything && !em.HasComponent<Road>(e)) continue;
                            string desc = reader.DescribeEntity(e) ?? "";
                            if (desc.IndexOf("Highway", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            var ed = em.GetComponentData<Edge>(e);
                            if (em.HasComponent<Game.Net.OutsideConnection>(ed.m_Start) || em.HasComponent<Game.Net.OutsideConnection>(ed.m_End)) continue;
                            var mp = Colossal.Mathematics.MathUtils.Position(em.GetComponentData<Curve>(e).m_Bezier, 0.5f);
                            if (!Owned(new Vector2(mp.x, mp.z)) || em.HasComponent<Native>(e)) continue;
                            list.Add(e);
                        }
                }
                return list;
            }
            // Words for kinds of buildings.
            Func<Entity, bool> kind = null;
            if (Regex(name, "power plant|power station|windmill|wind turbine")) kind = p => em.HasComponent<PowerPlantData>(p) || em.HasComponent<WindPoweredData>(p);
            else if (Regex(name, "water pump|water tower|pumping")) kind = p => em.HasComponent<WaterPumpingStationData>(p);
            else if (Regex(name, "sewage|outlet|treatment")) kind = p => em.HasComponent<SewageOutletData>(p);
            else if (Regex(name, "school|university|college")) kind = p => em.HasComponent<SchoolData>(p);
            else if (Regex(name, "clinic|hospital")) kind = p => em.HasComponent<HospitalData>(p);
            else if (Regex(name, "fire station|fire house|firehouse")) kind = p => em.HasComponent<FireStationData>(p);
            else if (Regex(name, "police")) kind = p => em.HasComponent<PoliceStationData>(p);
            else if (Regex(name, "landfill|garbage|recycling")) kind = p => em.HasComponent<GarbageFacilityData>(p);
            else if (Regex(name, "cemetery|crematorium")) kind = p => em.HasComponent<DeathcareFacilityData>(p);
            var cands = new List<(Entity e, float d)>();
            var bq = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Objects.Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } });
            using (var bl = bq.ToEntityArray(Allocator.Temp))
                foreach (var b in bl)
                {
                    var pf = em.GetComponentData<PrefabRef>(b).m_Prefab;
                    bool match = kind != null ? kind(pf) : false;
                    if (!match)
                    {
                        string t = (reader.TypeName(b) ?? "").ToLowerInvariant(), n = (reader.BuildingName(b) ?? "").ToLowerInvariant();
                        match = t.Contains(name) || n.Contains(name) || name.Length > 3 && (Regex(name, "house|home") && t.Contains("housing") || Regex(name, "shop|store") && t.Contains("business") || Regex(name, "factory|industry") && t.Contains("industrial"));
                    }
                    if (!match) continue;
                    var tp = em.GetComponentData<Game.Objects.Transform>(b).m_Position;
                    cands.Add((b, Vector2.Distance(Position, new Vector2(tp.x, tp.z))));
                }
            if (cands.Count == 0)
            {
                // A street by name: all its road pieces.
                using (var rl = RoadQuery().ToEntityArray(Allocator.Temp))
                    foreach (var e in rl)
                    {
                        string sn = (reader.StreetOf(e) ?? "").ToLowerInvariant();
                        if (sn.Length == 0 || !(sn == name || sn.Contains(name) && name.Length > 3)) continue;
                        var p = Colossal.Mathematics.MathUtils.Position(em.GetComponentData<Curve>(e).m_Bezier, 0.5f);
                        cands.Add((e, Vector2.Distance(Position, new Vector2(p.x, p.z))));
                    }
                // A whole street goes when asked for by name, unless one piece is asked for.
                if (cands.Count > 0 && where != "nearest") where = "everywhere";
            }
            cands.Sort((p1, p2) => p1.d.CompareTo(p2.d));
            int max = where == "everywhere" ? (count > 0 ? count : int.MaxValue) : Math.Max(1, count);
            foreach (var c in cands) { if (list.Count >= max) break; list.Add(c.e); }
            return list;
        }

        private static bool Regex(string s, string pattern) => System.Text.RegularExpressions.Regex.IsMatch(s, pattern);

        private static string G(Dictionary<string, string> d, string k, string def = "") => d.TryGetValue(k, out var v) && v != "" ? v : def;
        private static int GI(Dictionary<string, string> d, string k, int def) => d.TryGetValue(k, out var v) && int.TryParse(v, out var n) ? n : def;

        // One step of a plan, queued; steps that do not start a job of their own let the next one go.
        private void PlanStep(Dictionary<string, string> s)
        {
            void Q(Action a) => EnqueueSkill(() =>
            {
                try { a(); } catch (Exception e) { Log.Write("ERROR plan step: " + e); }
                if (!JobRunning && autoQueue.Count == 0) NextSkillSoon();
            });
            string action = G(s, "action");
            switch (action)
            {
                case "build_grid":
                    Q(() => StartGrid(Mathf.Clamp(GI(s, "wide", 3), 1, 6), Mathf.Clamp(GI(s, "deep", 2), 1, 6), Mathf.Clamp(GI(s, "size", 112) < 104 ? 112 : GI(s, "size", 112), 104, 136), G(s, "near", "homes")));
                    break;
                case "zone":
                    Q(() => ZoneFromPlan(G(s, "kind", "homes"), G(s, "density", "low"), Mathf.Clamp(GI(s, "count", 2), 1, 20), G(s, "where", "best"), G(s, "name", G(s, "near"))));
                    break;
                case "build":
                    int n = Mathf.Clamp(GI(s, "count", 1), 1, 5);
                    string sys = SystemName(G(s, "system"));
                    for (int i = 0; i < n; i++) Q(() => helper.BuildFor(sys));
                    break;
                case "build_missing": Q(() => helper.BuildMissingNow()); break;
                case "connect_all": Q(ConnectAll); break;
                case "clear_abandoned": Q(() => { var t = ClearTargets(); if (t.Count > 0) StartClear(t); else Notify("No abandoned or destroyed buildings to clear"); }); break;
                case "new_street":
                    Q(() =>
                    {
                        var before = AllEdges();
                        StartStreet(G(s, "kind") == "industry" ? ZoneClass.Industry : ZoneClass.Homes, ok => { if (ok) RememberNewEdges(before); });
                    });
                    break;
                case "taxes": Q(() => ChangeTaxes(Mathf.Clamp(GI(s, "change", 0), -10, 10))); break;
                case "policy":
                    Q(() =>
                    {
                        string name = G(s, "name").ToLowerInvariant();
                        var p = CityPolicies().Find(x => !x.locked && x.name.ToLowerInvariant().Contains(name));
                        if (p == null) { Notify("No unlocked policy called " + G(s, "name")); return; }
                        bool on = G(s, "on", "true") == "true";
                        if (p.active != on) SetPolicy(p, on, p.slider ? p.value : 0f); else Notify(p.name + " is " + (on ? "on" : "off") + " already");
                    });
                    break;
                case "buy_land":
                    for (int i = 0; i < Mathf.Clamp(GI(s, "count", 1), 1, 5); i++) Q(StartBuyTile);
                    break;
                case "place":
                    {
                        // "near homes" from the near field wins over a vague where (local models mix them up).
                        string pw = G(s, "where", "best"), pn = G(s, "near");
                        if ((pn == "homes" || pn == "water" || pn == "industry") && (pw == "best" || pw == "near_cursor" || pw == "")) pw = "near_" + pn;
                        Q(() => PlaceAsset(G(s, "name"), GI(s, "count", 1), pw));
                    }
                    break;
                case "road": Q(() => BuildRoad(G(s, "name"), G(s, "direction", G(s, "near")), GI(s, "count", 160))); break;
                case "budget": Q(() => SetBudget(G(s, "name"), GI(s, "count", 100))); break;
                case "zone_tax": Q(() => SetZoneTax(G(s, "kind"), GI(s, "count", 0), GI(s, "change", 0))); break;
                case "say":
                    Q(() => { string t = G(s, "text"); if (t == "@overview") SayOverview(); else Notify(t); });
                    break;
                case "delete":
                    Q(() =>
                    {
                        var t = pendingTargets.TryGetValue(s, out var pre) ? pre : DeleteTargets(G(s, "name"), G(s, "where", "nearest"), GI(s, "count", 1));
                        pendingTargets.Remove(s);
                        t.RemoveAll(e => !em.Exists(e) || em.HasComponent<Deleted>(e));
                        if (t.Count == 0) { Notify("Nothing to delete: nothing matches " + (G(s, "name") == "" ? "what is at the cursor" : G(s, "name"))); return; }
                        StartBulldoze(t, false);
                    });
                    break;
                case "dezone":
                    Q(() =>
                    {
                        string name = G(s, "name");
                        if (name != "")
                        {
                            // The street by name: move to it first.
                            var t = DeleteTargets(name, "nearest", 1);
                            if (t.Count > 0 && em.HasComponent<Curve>(t[0])) { var p = AimOf(t[0]).Value; x = p.x; z = p.y; }
                        }
                        var kind = ZoneClassOf(G(s, "kind"));
                        if (kind != null && name == "" && G(s, "where") != "cursor") StartDezone(false, kind, true);
                        else StartDezone(G(s, "where", "street") != "cursor" || name != "", kind);
                    });
                    break;
                case "fix_issues": Q(() => helper.FixEverything()); break;
                case "go_to":
                    Q(() =>
                    {
                        // A street by its name: its nearest point.
                        string sn = StreetNamed(G(s, "name"));
                        if (sn != null)
                        {
                            Vector2? at = null; float bd = float.MaxValue;
                            using (var rl = RoadQuery().ToEntityArray(Allocator.Temp))
                                foreach (var e in rl)
                                {
                                    if (MapReader.Instance?.StreetOf(e) != sn) continue;
                                    foreach (var ep in EdgePoints(e, 8f)) { float d = (ep - Position).sqrMagnitude; if (d < bd) { bd = d; at = ep; } }
                                }
                            if (at != null) { GoTo(at.Value, sn); return; }
                        }
                        var t = DeleteTargets(G(s, "name"), "nearest", 1);
                        if (t.Count == 0) { Notify("Found no " + G(s, "name")); return; }
                        var p = AimOf(t[0]).Value;
                        string title = em.HasComponent<Building>(t[0]) ? MapReader.Instance?.BuildingName(t[0]) : MapReader.Instance?.StreetOf(t[0]);
                        GoTo(p, title ?? G(s, "name"));
                    });
                    break;
                case "speed":
                    Q(() =>
                    {
                        int n2 = Mathf.Clamp(GI(s, "count", 1), 0, 3);
                        if (sim == null) return;
                        if (n2 == 0) sim.selectedSpeed = 0f; else SetSpeed(n2 - 1);
                    });
                    break;
                default: Log.Write("PLAN unknown action " + action); break;
            }
        }

        private static string SystemName(string s)
        {
            switch ((s ?? "").ToLowerInvariant())
            {
                case "electricity": case "power": return "Electricity";
                case "water": return "Water";
                case "sewage": return "Sewage";
                case "garbage": return "Garbage";
                case "healthcare": case "health": return "Healthcare";
                case "deathcare": return "Deathcare";
                case "fire": return "Fire";
                case "police": return "Police";
                default: return "Education";
            }
        }

        private void ConnectAll()
        {
            var needs = ConnectNeeds();
            if (needs.Count == 0) { Notify("Every building is joined to power, water and sewage"); return; }
            var segs = new List<Seg>();
            foreach (var c in needs)
            {
                var p = LinePrefab(c.utility);
                if (p != Entity.Null) segs.Add(new Seg { prefab = p, what = c.utility == "power" ? "power line" : c.utility + " pipe", a = c.from, b = c.to });
            }
            if (segs.Count > 0) StartLines("Joining the cut-off roads", segs);
        }

        /// <summary>The street's own name for words like "valley street" (or null).</summary>
        private string StreetNamed(string words)
        {
            string want = (words ?? "").Trim().ToLowerInvariant();
            if (want.Length < 3 || System.Text.RegularExpressions.Regex.IsMatch(want, @"^(homes?|houses?|water|shore|industry|shops?|offices?|cursor|here|anywhere|best|city|new_streets|near_\w+)$")) return null;
            string starts = null;
            using (var rl = RoadQuery().ToEntityArray(Allocator.Temp))
                foreach (var e in rl)
                {
                    var sn = MapReader.Instance?.StreetOf(e);
                    if (string.IsNullOrEmpty(sn)) continue;
                    string l = sn.ToLowerInvariant();
                    if (l == want) return sn;
                    if (starts == null && (l.StartsWith(want + " ") || want.StartsWith(l + " "))) starts = sn;
                }
            return starts;
        }

        private void ZoneFromPlan(string kindWord, string density, int count, string where, string street = null)
        {
            var kind = ZoneClassOf(kindWord) ?? ZoneClass.Homes;
            kindWord = kind == ZoneClass.Homes ? "homes" : kind == ZoneClass.Shops ? "shops" : kind == ZoneClass.Industry ? "industry" : "offices";
            if (string.IsNullOrEmpty(density)) density = "low";
            var types = ZoneTypes(kind).FindAll(a => !a.locked);
            if (types.Count == 0) { Notify(kindWord + " zones are locked"); return; }
            string d = char.ToUpperInvariant(density[0]) + density.Substring(1) + " Density";
            bool Plain(BuildMenu.Asset a) => a.title.IndexOf("Waterfront", StringComparison.OrdinalIgnoreCase) < 0 && a.title.IndexOf("Rent", StringComparison.OrdinalIgnoreCase) < 0 && a.title.IndexOf("Mixed", StringComparison.OrdinalIgnoreCase) < 0;
            var zone = types.Find(a => a.title.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0 && Plain(a));
            if (zone.entity == Entity.Null) zone = types.Find(a => a.title.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0);
            if (zone.entity == Entity.Null) zone = types.Find(Plain);
            if (zone.entity == Entity.Null) zone = types[0];
            string name = kind == ZoneClass.Homes ? "homes" : kind == ZoneClass.Shops ? "shops" : kind == ZoneClass.Industry ? "industry" : "offices";
            var need = new ZoneNeed { kind = kind, name = name, prefab = zone.entity, zoneTitle = zone.title, blocks = count, where = ZoneWhere.Best };
            if (where == "new_streets" && lastBuiltEdges != null && lastBuiltEdges.Count > 0) { need.onEdges = lastBuiltEdges; need.where = ZoneWhere.NearPoint; need.point = lastBuiltCentre ?? Position; }
            else if (where == "near_water")
            {
                var L = MakeLayout(MainNetwork(RoadQuery()));
                var shore = NearestShore(L.centre);
                if (shore != null) { need.where = ZoneWhere.NearPoint; need.point = shore.Value; }
            }
            else if (where == "near_cursor") need.where = ZoneWhere.NearCursor;
            // Along a street by its name.
            string sn = StreetNamed(street);
            if (sn != null) { need.where = ZoneWhere.Street; need.onStreet = sn; }
            else if (where == "street" && !string.IsNullOrEmpty(street)) { Notify("Found no street called " + street); return; }
            else if (where == "street") { need.onStreet = StreetAtCursor(); if (need.onStreet != null) need.where = ZoneWhere.Street; }
            StartZoning(new List<ZoneNeed> { need }, need.where != ZoneWhere.Best);
        }

        private HashSet<Entity> AllEdges()
        {
            var set = new HashSet<Entity>();
            using (var list = RoadQuery().ToEntityArray(Allocator.Temp)) foreach (var e in list) set.Add(e);
            return set;
        }

        private void RememberNewEdges(HashSet<Entity> before)
        {
            var now = AllEdges();
            var fresh = new HashSet<Entity>();
            var sum = Vector2.zero; int n = 0;
            foreach (var e in now)
                if (!before.Contains(e))
                {
                    fresh.Add(e);
                    foreach (var p in EdgePoints(e, 40f)) { sum += p; n++; }
                }
            if (fresh.Count == 0) return;
            lastBuiltEdges = fresh;
            lastBuiltCentre = n > 0 ? sum / n : (Vector2?)null;
        }

        // ------------------------------------------------------------------ anything from the build menu

        private static readonly HashSet<string> Filler = new HashSet<string>("a an the some new another more of me my please".Split(' '));

        private static List<string> Words(string s)
        {
            var list = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches((s ?? "").ToLowerInvariant(), @"[a-z0-9]+"))
                if (!Filler.Contains(m.Value)) list.Add(m.Value);
            return list;
        }

        private static bool WordIn(string w, List<string> title)
        {
            foreach (var t in title)
                if (t == w || t == w + "s" || w == t + "s" || t.StartsWith(w) && w.Length >= 4) return true;
            return false;
        }

        /// <summary>The build menu entry best matching the words ("park", "bus station", "four lane road").</summary>
        public BuildMenu.Asset FindAsset(string name, Func<Entity, bool> filter)
        {
            var want = Words(name);
            BuildMenu.Asset best = default; float bestScore = 0f;
            if (want.Count == 0) return best;
            var cands = new List<(string t, float s)>();
            int money = Money();
            foreach (var a in menu.Assets(filter))
            {
                var title = Words(a.title);
                int hit = 0; foreach (var w in want) if (WordIn(w, title)) hit++;
                if (hit < want.Count && !(want.Count >= 3 && hit >= want.Count - 1)) continue;
                float score = hit * 10f - Mathf.Abs(title.Count - want.Count);
                // A building over a prop ("park" is a park, not a park bench), and the main word last.
                if (em.HasComponent<BuildingData>(a.entity)) score += 20f;
                if (title.Count > 0 && want.Count > 0 && (title[title.Count - 1] == want[want.Count - 1] || title[title.Count - 1] == want[want.Count - 1] + "s")) score += 8f;
                for (int ti = 0; ti < title.Count; ti++) if (System.Text.RegularExpressions.Regex.IsMatch(title[ti], @"^\d+$")) { score -= 6f; break; }
                if ((" " + a.title.ToLowerInvariant() + " ").Contains(" " + string.Join(" ", want) + " ")) score += 15f;
                // The thing it is, its last real word: "Sport Park Bench 01" is a bench, not a park.
                string head = null;
                for (int ti = title.Count - 1; ti >= 0 && head == null; ti--) if (!System.Text.RegularExpressions.Regex.IsMatch(title[ti], @"^\d+$")) head = title[ti];
                string wantHead = want[want.Count - 1];
                if (head != null && head != wantHead && head != wantHead + "s" && wantHead != head + "s") score -= 12f;
                if (a.locked)
                {
                    score -= 30f;
                    // Of locked ones, the one that unlocks soonest.
                    var mm = System.Text.RegularExpressions.Regex.Match(a.unlocks ?? "", @"milestone (\d+)");
                    score -= mm.Success ? int.Parse(mm.Groups[1].Value) * 2f : 20f;
                }
                else if (money >= 0 && a.cost > money) score -= 15f;
                // A signature building is one of a kind with its own conditions: a plain one first.
                if (em.HasComponent<SignatureBuildingData>(a.entity) && !(" " + a.title.ToLowerInvariant() + " ").Contains(" " + string.Join(" ", want) + " ")) score -= 10f;
                else if (em.HasComponent<SignatureBuildingData>(a.entity)) score -= 4f;
                cands.Add((a.title + (a.locked ? " (locked: " + a.unlocks + ")" : ""), score));
                if (score > bestScore) { bestScore = score; best = a; }
            }
            cands.Sort((p, q) => q.s.CompareTo(p.s));
            Log.Write("FIND " + name + ": " + string.Join("; ", cands.GetRange(0, Math.Min(6, cands.Count)).ConvertAll(c => c.t + " " + Mathf.RoundToInt(c.s))));
            return best;
        }

        private bool IsNet(Entity p) => em.HasComponent<PlaceableNetData>(p) || em.HasComponent<NetData>(p) && !em.HasComponent<BuildingData>(p);

        /// <summary>Place anything from the build menu by its name, in a good place (or near the cursor).</summary>
        public void PlaceAsset(string name, int count, string where)
        {
            var a = FindAsset(name, p => !em.HasComponent<ZoneData>(p));
            if (a.entity == Entity.Null) { Notify("Found nothing called " + name + " in the build menu"); return; }
            if (a.locked)
            {
                // A locked hospital: the healthcare building you can build now, if there is one.
                string sys = helper.SystemOf(a.entity);
                bool other = sys != null && menu.Assets(q => helper.SystemOf(q) == sys).Exists(x => !x.locked);
                Notify(a.title + " is locked" + (a.unlocks != null ? ": " + a.unlocks : "") + (other ? ". Building the best " + sys.ToLowerInvariant() + " building you can have now instead" : ""));
                if (other) for (int i = 0; i < Mathf.Clamp(count, 1, 5); i++) helper.BuildFor(sys);
                return;
            }
            int money = Money();
            if (money >= 0 && a.cost > money) { Notify("Not enough money for " + a.title + ", it costs " + N((int)a.cost)); return; }
            if (IsNet(a.entity)) { BuildRoad(a.title, "", 160); return; }
            var p = a.entity;
            PlaceWhere w;
            if (where == "near_cursor" || where == "cursor" || where == "here") w = PlaceWhere.NearCursor;
            else if (where == "near_water" || where == "water") w = PlaceWhere.Shore;
            else if (where == "near_homes" || where == "homes") w = PlaceWhere.NearHomes;
            else if (where == "near_industry" || where == "industry") w = PlaceWhere.Industrial;
            else if (where == "away_from_homes") w = PlaceWhere.AwayFromHomes;
            else if (em.HasComponent<PlaceableObjectData>(p) && (em.GetComponentData<PlaceableObjectData>(p).m_Flags & Game.Objects.PlacementFlags.Shoreline) != 0) w = PlaceWhere.Shore;
            else if (em.HasComponent<WaterPumpingStationData>(p) && (em.GetComponentData<WaterPumpingStationData>(p).m_Types & AllowedWaterTypes.SurfaceWater) != 0) w = PlaceWhere.Shore;
            else if (em.HasComponent<PowerPlantData>(p) || em.HasComponent<WindPoweredData>(p) || em.HasComponent<GarbageFacilityData>(p) || em.HasComponent<SewageOutletData>(p)) w = PlaceWhere.Industrial;
            else if (em.HasComponent<WaterPumpingStationData>(p)) w = PlaceWhere.Clean;
            else if (em.HasComponent<DeathcareFacilityData>(p)) w = PlaceWhere.AwayFromHomes;
            else w = PlaceWhere.NearHomes;
            for (int i = 0; i < Mathf.Clamp(count, 1, 10); i++) AutoPlace(p, a.title, w, null, q => q == p);
        }

        /// <summary>A road, pipe or power line from the cursor, in a direction, so many meters long.</summary>
        public void BuildRoad(string name, string direction, int meters)
        {
            if (JobRunning) { EnqueueSkill(() => BuildRoad(name, direction, meters)); return; }
            var a = FindAsset(string.IsNullOrEmpty(name) ? "two lane road" : name, IsNet);
            if (a.entity == Entity.Null) { Notify("Found no road, pipe or line called " + name); return; }
            if (a.locked) { Notify(a.title + " is locked" + (a.unlocks != null ? ": " + a.unlocks : "")); return; }
            Vector2 dir;
            switch ((direction ?? "").ToLowerInvariant().Replace("-", " ").Trim())
            {
                case "north": case "up": dir = new Vector2(0, 1); break;
                case "south": case "down": dir = new Vector2(0, -1); break;
                case "east": case "right": dir = new Vector2(1, 0); break;
                case "west": case "left": dir = new Vector2(-1, 0); break;
                case "north east": case "northeast": dir = new Vector2(1, 1).normalized; break;
                case "north west": case "northwest": dir = new Vector2(-1, 1).normalized; break;
                case "south east": case "southeast": dir = new Vector2(1, -1).normalized; break;
                case "south west": case "southwest": dir = new Vector2(-1, -1).normalized; break;
                default: dir = new Vector2(1, 0); break;
            }
            meters = Mathf.Clamp(meters <= 0 ? 160 : meters, 16, 2000);
            // Start on the street nearest the cursor (within 48 meters), so the new road joins it.
            var from = Position;
            float bestD = 48f * 48f;
            using (var rl = RoadQuery().ToEntityArray(Allocator.Temp))
                foreach (var e in rl)
                    foreach (var pt in EdgePoints(e, 8f)) { float d = (pt - Position).sqrMagnitude; if (d < bestD) { bestD = d; from = pt; } }
            var to = from + dir * meters;
            StartLines("Building " + a.title + ", " + meters + " meters " + Text.Compass(dir.x, dir.y) + " from the cursor",
                new List<Seg> { new Seg { prefab = a.entity, what = a.title, a = from, b = to } }, null, stayAtEnd: true);
        }

        /// <summary>A city service's budget, in percent (the Economy panel's sliders).</summary>
        public void SetBudget(string service, int percent)
        {
            var budget = world.GetExistingSystemManaged<CityServiceBudgetSystem>();
            if (budget == null) return;
            var want = Words(service);
            Entity best = Entity.Null; string bestName = null; int bestHit = 0;
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<ServiceData>(), ComponentType.ReadOnly<PrefabData>());
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var e in list)
                {
                    string pn = null; try { pn = prefabs.GetPrefabName(e); } catch { }
                    if (pn == null) continue;
                    string title = Text.Translate("Services.NAME[" + pn + "]") ?? Text.Humanize(pn);
                    var tw = Words(title);
                    int hit = 0; foreach (var w in want) if (WordIn(w, tw)) hit++;
                    if (hit > bestHit) { bestHit = hit; best = e; bestName = title; }
                }
            if (best == Entity.Null) { Notify("Found no city service called " + service); return; }
            int before = budget.GetServiceBudget(best);
            int pct = Mathf.Clamp(percent, 50, 150);
            budget.SetServiceBudget(best, pct);
            Notify(bestName + " budget " + (pct == before ? "stays at " : "set from " + before + " to ") + pct + " percent" + (pct != percent ? " (the game allows 50 to 150)" : ""));
        }

        /// <summary>The tax rate of one kind of zone (residential, commercial, industrial, office).</summary>
        public void SetZoneTax(string kind, int rate, int change)
        {
            var tax = world.GetExistingSystemManaged<TaxSystem>();
            if (tax == null) return;
            string k = (kind ?? "").ToLowerInvariant();
            TaxAreaType area = k.StartsWith("home") || k.StartsWith("hous") || k.StartsWith("resid") ? TaxAreaType.Residential
                : k.StartsWith("shop") || k.StartsWith("commer") ? TaxAreaType.Commercial
                : k.StartsWith("indus") || k.StartsWith("factor") ? TaxAreaType.Industrial
                : k.StartsWith("office") ? TaxAreaType.Office : TaxAreaType.None;
            if (area == TaxAreaType.None) { ChangeTaxes(change != 0 ? change : rate - tax.TaxRate); return; }
            int before = tax.GetTaxRate(area);
            int target = rate > 0 ? rate : before + change;
            tax.SetTaxRate(area, target);
            int after = tax.GetTaxRate(area);
            Notify(area + " tax " + (after == before ? "stays at " + after : "set from " + before + " to " + after) + " percent" + (after != target ? " (the game's limit)" : ""));
        }

        // The names in the build menu, for the planner's quick reading of the words (not sent to an AI).
        private string AssetNamesJson()
        {
            var names = new HashSet<string>();
            // Locked ones too: asked for by name, the helper says what unlocks them.
            foreach (var a in menu.Assets(p => true)) names.Add(a.title);
            var parts = new List<string>();
            foreach (var n in names) parts.Add(Json(n));
            return "[" + string.Join(",", parts) + "]";
        }
        // ------------------------------------------------------------------ a grid of streets

        /// <summary>
        /// A grid of streets, wide by deep blocks of size meters, on free dry land of your own near
        /// the water, the homes, the industry or the cursor, joined to the city's streets by one road.
        /// </summary>
        public void StartGrid(int wide, int deep, float size, string near)
        {
            if (JobRunning) { EnqueueSkill(() => StartGrid(wide, deep, size, near)); return; }
            var road = LinePrefab("road");
            if (road == Entity.Null) { Notify("No road to build with"); return; }
            var q = RoadQuery();
            var main = MainNetwork(q);
            var L = MakeLayout(main);
            // Where it should be.
            Vector2 target = L.centre;
            if (near == "water") { var s = NearestShore(L.centre); if (s != null) target = s.Value; }
            else if (near == "industry" && L.industry.Count > 0) { var sum = Vector2.zero; foreach (var p in L.industry) sum += p; target = sum / L.industry.Count; }
            else if (near == "cursor") target = Position;
            // What is in the way: roads (any), buildings, water, land not yours.
            var roadCells = new HashSet<long>();
            var mainPts = new List<Vector2>();
            var mainDirs = new List<Vector2>();
            // Crossings (and road ends): a joining road should not start right next to one.
            var crossings = new List<Vector2>();
            using (var nodes = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }).ToEntityArray(Allocator.Temp))
                foreach (var n in nodes)
                {
                    if (em.GetBuffer<ConnectedEdge>(n, true).Length == 2) continue;
                    var np = em.GetComponentData<Node>(n).m_Position;
                    crossings.Add(new Vector2(np.x, np.z));
                }
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var e in list)
                {
                    bool isMain = main != null && main.Contains(e);
                    foreach (var p in EdgePoints(e, 8f)) roadCells.Add(Key16(p.x, p.y));
                    if (!isMain) continue;
                    var c = em.GetComponentData<Curve>(e);
                    int n = Mathf.Clamp(Mathf.CeilToInt(c.m_Length / 8f), 1, 120);
                    for (int i = 0; i <= n; i++)
                    {
                        float t = i / (float)n;
                        var p3 = Colossal.Mathematics.MathUtils.Position(c.m_Bezier, t);
                        var d3 = Colossal.Mathematics.MathUtils.Tangent(c.m_Bezier, t);
                        var p = new Vector2(p3.x, p3.z);
                        var d = new Vector2(d3.x, d3.z);
                        if (d.sqrMagnitude < 0.0001f) continue;
                        bool nearCrossing = false;
                        foreach (var cr in crossings) if ((cr - p).sqrMagnitude < 36f * 36f) { nearCrossing = true; break; }
                        if (nearCrossing) continue;
                        mainPts.Add(p); mainDirs.Add(d.normalized);
                    }
                }
            // A joining road leaves the street at a proper angle (60 degrees or more), or the game
            // calls it an invalid shape.
            bool GoodAngle(int i, Vector2 to)
            {
                var dir = (to - mainPts[i]).normalized;
                return Mathf.Abs(Vector2.Dot(dir, mainDirs[i])) <= 0.5f;
            }
            var taken = new HashSet<long>();
            var tq = em.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>() } });
            using (var ts = tq.ToComponentDataArray<Game.Objects.Transform>(Allocator.Temp))
                foreach (var t in ts) { taken.Add(Key16(t.m_Position.x, t.m_Position.z)); taken.Add(Key16(t.m_Position.x + 12f, t.m_Position.z)); taken.Add(Key16(t.m_Position.x - 12f, t.m_Position.z)); taken.Add(Key16(t.m_Position.x, t.m_Position.z + 12f)); taken.Add(Key16(t.m_Position.x, t.m_Position.z - 12f)); }
            var water = world.GetExistingSystemManaged<WaterSystem>();
            var data = water.GetSurfaceData(out var deps);
            deps.Complete();
            var reader = MapReader.Instance;
            var owned = new Dictionary<long, bool>();
            bool Ours(float px, float pz)
            {
                long k = ((long)Mathf.FloorToInt(px / 64f) << 32) ^ (uint)Mathf.FloorToInt(pz / 64f);
                if (owned.TryGetValue(k, out var o)) return o;
                o = reader == null || reader.OwnsLand(new Vector2(Mathf.Floor(px / 64f) * 64f + 32f, Mathf.Floor(pz / 64f) * 64f + 32f)) != false;
                owned[k] = o;
                return o;
            }
            int whyRoad = 0, whyBuilt = 0, whyLand = 0, whyWater = 0, whyJoin = 0;
            bool Free(float px, float pz)
            {
                if (roadCells.Contains(Key16(px, pz))) { whyRoad++; return false; }
                if (taken.Contains(Key16(px, pz))) { whyBuilt++; return false; }
                if (!Ours(px, pz)) { whyLand++; return false; }
                if (WaterUtils.SampleDepth(ref data, new Unity.Mathematics.float3(px, 0f, pz)) > 0.02f) { whyWater++; return false; }
                return true;
            }
            float W = wide * size, H = deep * size;
            var terrain = world.GetExistingSystemManaged<TerrainSystem>();
            var hdata = terrain.GetHeightData();
            float Height(float px, float pz) => TerrainUtils.SampleHeight(ref hdata, new Unity.Mathematics.float3(px, 0f, pz));
            int whySlope = 0;
            bool RectFree(float x0, float z0)
            {
                for (float px = x0 - 16f; px <= x0 + W + 16f; px += 16f)
                    for (float pz = z0 - 16f; pz <= z0 + H + 16f; pz += 16f)
                        if (!Free(px, pz)) return false;
                // Gentle ground along every street of the grid: under 12 percent between samples 16 meters apart.
                for (int j = 0; j <= deep; j++)
                    for (float px = x0; px + 16f <= x0 + W; px += 16f)
                        if (Mathf.Abs(Height(px + 16f, z0 + j * size) - Height(px, z0 + j * size)) > 1.9f) { whySlope++; return false; }
                for (int i = 0; i <= wide; i++)
                    for (float pz = z0; pz + 16f <= z0 + H; pz += 16f)
                        if (Mathf.Abs(Height(x0 + i * size, pz + 16f) - Height(x0 + i * size, pz)) > 1.9f) { whySlope++; return false; }
                return true;
            }
            float DistToRect(Vector2 p, float x0, float z0)
            {
                float dx = Mathf.Max(x0 - p.x, 0f, p.x - (x0 + W)), dz = Mathf.Max(z0 - p.y, 0f, p.y - (z0 + H));
                return Mathf.Sqrt(dx * dx + dz * dz);
            }
            // The road joining it: from the nearest point of the city's streets to the nearest crossing of the grid.
            bool Connector(float x0, float z0, out Vector2 from, out Vector2 to)
            {
                from = to = default;
                // The shortest pair (street point, grid crossing on the edge) that meets at a good angle.
                float bd = float.MaxValue;
                for (int i = 0; i <= wide; i++)
                    for (int j = 0; j <= deep; j++)
                    {
                        if (i != 0 && i != wide && j != 0 && j != deep) continue;
                        var node = new Vector2(x0 + i * size, z0 + j * size);
                        for (int k = 0; k < mainPts.Count; k++)
                        {
                            float d = Vector2.Distance(node, mainPts[k]);
                            if (d < 40f || d > 600f || d >= bd) continue;
                            if (!GoodAngle(k, node)) continue;
                            bd = d; to = node; from = mainPts[k];
                        }
                    }
                if (bd == float.MaxValue) return false;
                // The joining road itself must be clear (away from its start on the street).
                var dir = (to - from).normalized;
                float len = Vector2.Distance(from, to);
                for (float t = 24f; t < len - 8f; t += 8f)
                {
                    var p = from + dir * t;
                    if (!Free(p.x, p.y)) return false;
                }
                return true;
            }
            var cands = new List<(float x0, float z0, float score)>();
            for (float dx = -1200f; dx <= 1200f; dx += 48f)
                for (float dz = -1200f; dz <= 1200f; dz += 48f)
                {
                    float x0 = Mathf.Round((target.x + dx - W / 2f) / 8f) * 8f, z0 = Mathf.Round((target.y + dz - H / 2f) / 8f) * 8f;
                    float dt = DistToRect(target, x0, z0);
                    if (dt > 1300f) continue;
                    float conn = float.MaxValue;
                    foreach (var p in mainPts) conn = Mathf.Min(conn, DistToRect(p, x0, z0));
                    if (conn > 600f || conn < 40f) continue;
                    cands.Add((x0, z0, dt + conn * 0.7f));
                }
            cands.Sort((a, b) => a.score.CompareTo(b.score));
            float gx = 0, gz = 0; Vector2 cFrom = default, cTo = default; bool found = false;
            int checkedN = 0;
            foreach (var c in cands)
            {
                if (++checkedN > 3000) break;
                if (!RectFree(c.x0, c.z0)) continue;
                if (!Connector(c.x0, c.z0, out cFrom, out cTo)) { whyJoin++; continue; }
                gx = c.x0; gz = c.z0; found = true;
                break;
            }
            Log.Write("GRID search: " + cands.Count + " places, target " + target + ", refused for roads " + whyRoad + ", buildings " + whyBuilt + ", not your land " + whyLand + ", water " + whyWater + ", steep " + whySlope + ", no joining road " + whyJoin);
            // Big blocks (deep lots on every side) first; smaller ones if they don't fit.
            if (!found && size > 88f) { Log.Write("GRID no room for " + size + " m blocks, trying 80"); StartGrid(wide, deep, 80f, near); return; }
            if (!found) { Notify("Found no free land of your own for a " + wide + " by " + deep + " grid" + (near == "water" ? " near the water" : "") + ". Try a smaller one, or buy land: H, Land"); return; }
            var segs = new List<Seg>();
            for (int j = 0; j <= deep; j++) segs.Add(new Seg { prefab = road, what = "street", a = new Vector2(gx, gz + j * size), b = new Vector2(gx + W, gz + j * size) });
            for (int i = 0; i <= wide; i++)
                for (int j = 0; j < deep; j++)
                    segs.Add(new Seg { prefab = road, what = "street", a = new Vector2(gx + i * size, gz + j * size), b = new Vector2(gx + i * size, gz + (j + 1) * size) });
            segs.Add(new Seg { prefab = road, what = "joining road", a = cFrom, b = cTo });
            // A second joining road, to another corner, so the grid is joined even if the game refuses one
            // (and traffic has two ways in).
            {
                float bd2 = float.MaxValue; Vector2 f2 = default, t2 = default;
                var corners = new[] { new Vector2(gx, gz), new Vector2(gx + W, gz), new Vector2(gx, gz + H), new Vector2(gx + W, gz + H) };
                foreach (var corner in corners)
                {
                    if ((corner - cTo).sqrMagnitude < 1f) continue;
                    for (int k = 0; k < mainPts.Count; k++)
                    {
                        var p = mainPts[k];
                        float d = Vector2.Distance(p, corner);
                        if (d < 40f || d > 600f || (p - cFrom).sqrMagnitude < 60f * 60f || !GoodAngle(k, corner)) continue;
                        if (d < bd2) { bd2 = d; f2 = p; t2 = corner; }
                    }
                }
                if (bd2 < float.MaxValue)
                {
                    var dir2 = (t2 - f2).normalized; bool clear = true;
                    for (float t = 24f; t < bd2 - 8f && clear; t += 8f) { var p = f2 + dir2 * t; if (!Free(p.x, p.y)) clear = false; }
                    if (clear) segs.Add(new Seg { prefab = road, what = "second joining road", a = f2, b = t2 });
                }
            }
            // More ways to join it, in case the game refuses the first two: from the grid's outer
            // crossings, best lined up with the grid's own streets, nearest first.
            var joinOpts = new List<Seg>();
            {
                var opts = new List<(Vector2 f, Vector2 t, float s)>();
                for (int i = 0; i <= wide; i++)
                    for (int j = 0; j <= deep; j++)
                    {
                        if (i != 0 && i != wide && j != 0 && j != deep) continue;
                        var node = new Vector2(gx + i * size, gz + j * size);
                        var outs = new List<Vector2>();
                        if (i == 0) outs.Add(new Vector2(-1, 0)); if (i == wide) outs.Add(new Vector2(1, 0));
                        if (j == 0) outs.Add(new Vector2(0, -1)); if (j == deep) outs.Add(new Vector2(0, 1));
                        for (int k = 0; k < mainPts.Count; k++)
                        {
                            var p = mainPts[k];
                            float d = Vector2.Distance(p, node);
                            if (d < 40f || d > 500f || !GoodAngle(k, node)) continue;
                            var dir = (p - node) / d;
                            float align = -1f; foreach (var o in outs) align = Mathf.Max(align, Vector2.Dot(dir, o));
                            if (align < 0.7f) continue;
                            bool clear = true;
                            for (float t = 24f; t < d - 8f && clear; t += 8f) { var q2 = node + dir * t; if (!Free(q2.x, q2.y)) clear = false; }
                            if (!clear) continue;
                            opts.Add((p, node, d * (2.2f - align)));
                        }
                    }
                opts.Sort((a, b) => a.s.CompareTo(b.s));
                var usedNodes = new Dictionary<Vector2, int>();
                foreach (var o in opts)
                {
                    if (joinOpts.Count >= 6) break;
                    if ((o.t - cTo).sqrMagnitude < 1f && (o.f - cFrom).sqrMagnitude < 40f * 40f) continue;
                    if (joinOpts.Exists(s => (s.a - o.f).sqrMagnitude < 40f * 40f)) continue;
                    usedNodes.TryGetValue(o.t, out var un);
                    if (un >= 2) continue;
                    usedNodes[o.t] = un + 1;
                    joinOpts.Add(new Seg { prefab = road, what = "joining road", a = o.f, b = o.t });
                }
            }
            var before = AllEdges();
            var centre = new Vector2(gx + W / 2f, gz + H / 2f);
            float away = Vector2.Distance(Position, centre);
            string where = Mathf.RoundToInt(away) + " meters " + Text.Compass(centre.x - x, centre.y - z);
            Log.Write("GRID at " + gx + "," + gz + " size " + W + "x" + H + " joined from " + cFrom + " to " + cTo);
            StartLines("Building a " + wide + " by " + deep + " grid of streets, " + Mathf.RoundToInt(W) + " by " + Mathf.RoundToInt(H) + " meters, " + where + ", with a road joining it to " + (NearestStreet(cFrom) ?? "your streets"),
                segs, ok =>
                {
                    RememberNewEdges(before);
                    if (lastBuiltEdges != null) lastBuiltCentre = centre;
                    EnsureJoined(joinOpts, 0, before, centre);
                });
        }

        // The new streets must reach the city's, or nothing grows there: other joining roads until one works.
        private void EnsureJoined(List<Seg> opts, int i, HashSet<Entity> before, Vector2 centre)
        {
            var grid = lastBuiltEdges;
            if (grid == null || grid.Count == 0) return;
            var main = MainNetwork(RoadQuery());
            bool joined = false;
            foreach (var e in grid) if (main != null && main.Contains(e)) { joined = true; break; }
            Log.Write("GRID joined " + joined + ": " + grid.Count + " new pieces, city network " + (main?.Count ?? 0));
            if (joined)
            {
                if (i > 0) Speech.Say("The new streets are joined to the city now", false);
                return;
            }
            if (i >= opts.Count)
            {
                Notify("The new streets could not be joined to the city's roads, so nothing will grow there yet. Join them with a road: Tab, Roads, from one of their ends");
                return;
            }
            Log.Write("GRID not joined; trying joining road " + (i + 1) + " of " + opts.Count + " from " + opts[i].a + " to " + opts[i].b);
            StartLines("The new streets are not joined to the city yet. Trying another joining road", new List<Seg> { opts[i] }, ok =>
            {
                RememberNewEdges(before);
                if (lastBuiltEdges != null) lastBuiltCentre = centre;
                EnsureJoined(opts, i + 1, before, centre);
            }, false, false, true);
        }
    }
}
