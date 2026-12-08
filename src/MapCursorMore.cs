using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Common;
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
    /// More of the City helper's skills: money (taxes and loans), city policies, and buying land
    /// (map tiles). Each uses the same game functions the game's own panels use.
    /// </summary>
    internal partial class MapCursor
    {
        private static string N(int v) => v.ToString("N0", CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ money

        public string MoneyWords()
        {
            var parts = new List<string>();
            int money = Money();
            parts.Add(money == -1 ? "unlimited" : N(money));
            try
            {
                var budget = world.GetExistingSystemManaged<CityServiceBudgetSystem>();
                if (budget != null)
                {
                    int inc = budget.GetTotalIncome(), exp = budget.GetTotalExpenses();
                    parts.Add("income " + N(inc) + ", expenses " + N(Math.Abs(exp)) + " a month, " + (inc + exp >= 0 ? "a profit of " + N(inc + exp) : "a loss of " + N(-(inc + exp))));
                }
                var tax = world.GetExistingSystemManaged<TaxSystem>();
                if (tax != null) parts.Add("taxes " + tax.TaxRate + " percent");
                var loan = world.GetExistingSystemManaged<LoanSystem>();
                if (loan != null && loan.CurrentLoan.m_Amount > 0) parts.Add("loan " + N(loan.CurrentLoan.m_Amount) + ", paying " + N(loan.CurrentLoan.m_DailyPayment) + " a day");
            }
            catch (Exception e) { Log.Write("ERROR money: " + e.Message); }
            return string.Join("; ", parts);
        }

        public int TaxRate => world.GetExistingSystemManaged<TaxSystem>()?.TaxRate ?? -1;

        public void ChangeTaxes(int delta)
        {
            var tax = world.GetExistingSystemManaged<TaxSystem>();
            if (tax == null) { Speech.Say("No taxes here"); return; }
            int before = tax.TaxRate;
            tax.TaxRate = before + delta;
            int after = tax.TaxRate;
            Notify(after == before ? "Taxes stay at " + after + " percent, the limit" : "Taxes " + (after > before ? "raised" : "lowered") + " to " + after + " percent. Higher taxes bring money but slow growth and make people less happy", true);
        }

        /// <summary>What a loan bigger by this much would be: the new total, and the payment a day.</summary>
        public bool LoanOffer(int more, out int total, out int daily, out int limit)
        {
            total = daily = limit = 0;
            var loan = world.GetExistingSystemManaged<LoanSystem>();
            if (loan == null) return false;
            limit = loan.Creditworthiness;
            var offer = loan.RequestLoanOffer(Math.Max(0, loan.CurrentLoan.m_Amount + more));
            total = offer.m_Amount; daily = offer.m_DailyPayment;
            return true;
        }

        public int CurrentLoan => world.GetExistingSystemManaged<LoanSystem>()?.CurrentLoan.m_Amount ?? 0;

        public void SetLoan(int amount)
        {
            var loan = world.GetExistingSystemManaged<LoanSystem>();
            if (loan == null) return;
            int before = loan.CurrentLoan.m_Amount;
            var offer = loan.RequestLoanOffer(Math.Max(0, amount));
            if (offer.m_Amount < before && Money() >= 0 && Money() < before - offer.m_Amount) { Speech.Say("Not enough money to pay that back"); return; }
            loan.ChangeLoan(offer.m_Amount);
            Notify(offer.m_Amount > before ? "Loan taken: " + N(offer.m_Amount - before) + " more, " + N(offer.m_Amount) + " in all, paying " + N(offer.m_DailyPayment) + " a day"
                 : offer.m_Amount == 0 ? "Loan paid back" : "Loan lowered to " + N(offer.m_Amount));
        }

        // ------------------------------------------------------------------ policies

        public class PolicyItem
        {
            public Entity entity;
            public string name, description;
            public bool active, locked, slider;
            public float value, def, min, max, step;
        }

        public List<PolicyItem> CityPolicies()
        {
            var list = new List<PolicyItem>();
            var city = world.GetExistingSystemManaged<CitySystem>()?.City ?? Entity.Null;
            if (city == Entity.Null) return list;
            DynamicBuffer<Game.Policies.Policy> active = default;
            bool hasActive = em.HasBuffer<Game.Policies.Policy>(city);
            if (hasActive) active = em.GetBuffer<Game.Policies.Policy>(city, true);
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<PolicyData>() },
                Any = new[] { ComponentType.ReadOnly<CityOptionData>(), ComponentType.ReadOnly<CityModifierData>() },
            });
            using (var ents = q.ToEntityArray(Allocator.Temp))
                foreach (var e in ents)
                {
                    string pn = null;
                    try { pn = prefabs.GetPrefabName(e); } catch { }
                    if (pn == null) continue;
                    var it = new PolicyItem
                    {
                        entity = e,
                        name = Text.Translate("Policy.TITLE[" + pn + "]") ?? Text.Humanize(pn),
                        description = Text.Translate("Policy.DESCRIPTION[" + pn + "]"),
                        locked = em.HasComponent<Locked>(e) && em.IsComponentEnabled<Locked>(e),
                        slider = em.HasComponent<PolicySliderData>(e),
                    };
                    if (it.slider)
                    {
                        var sd = em.GetComponentData<PolicySliderData>(e);
                        it.def = it.value = sd.m_Default; it.min = sd.m_Range.min; it.max = sd.m_Range.max; it.step = sd.m_Step;
                    }
                    if (hasActive)
                        for (int i = 0; i < active.Length; i++)
                            if (active[i].m_Policy == e) { it.active = (active[i].m_Flags & Game.Policies.PolicyFlags.Active) != 0; it.value = active[i].m_Adjustment; break; }
                    list.Add(it);
                }
            list.Sort((a, b) => a.locked != b.locked ? a.locked.CompareTo(b.locked) : string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        /// <summary>Switch a city policy on or off, as the game's policy panel does.</summary>
        public void SetPolicy(PolicyItem p, bool on, float value)
        {
            var city = world.GetExistingSystemManaged<CitySystem>()?.City ?? Entity.Null;
            if (city == Entity.Null) return;
            var e = em.CreateEntity(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Game.Policies.Modify>());
            em.SetComponentData(e, new Game.Policies.Modify(city, p.entity, on, value));
            Notify(p.name + (on ? " on" + (p.slider ? ", " + Mathf.RoundToInt(value) : "") : " off"));
        }

        // ------------------------------------------------------------------ land

        public string LandWords(out bool canBuy)
        {
            canBuy = false;
            var mt = world.GetExistingSystemManaged<MapTilePurchaseSystem>();
            if (mt == null) return "unknown";
            int owned = 0, other = 0;
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Areas.MapTile>());
            using (var ents = q.ToEntityArray(Allocator.Temp))
                foreach (var e in ents) { if (em.HasComponent<Native>(e)) other++; else owned++; }
            int avail = 0;
            try { avail = mt.GetAvailableTiles(); } catch { }
            canBuy = avail > 0 && other > 0;
            return owned + " tiles are yours, " + other + " are not" + (other == 0 ? "" : avail > 0 ? "; you can buy " + avail + " now" : "; no tile permits now" + (mt.IsMilestonesLeft() ? ", the next milestone brings more" : ""));
        }

        private class TileJob
        {
            public Entity tile;
            public Vector2 at, origin;
            public int step, wait, stable, checkAt;
            public bool wasSelecting;
            public int tries;
        }
        private TileJob tileJob;

        // The tile next to your land nearest the homes (or the city's middle).
        private Entity BestTile(out Vector2 centre)
        {
            centre = default;
            var ownedNodes = new List<Vector2>();
            var cands = new List<(Entity e, Vector2 c)>();
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Areas.MapTile>(), ComponentType.ReadOnly<Game.Areas.Node>());
            using (var ents = q.ToEntityArray(Allocator.Temp))
                foreach (var e in ents)
                {
                    var nodes = em.GetBuffer<Game.Areas.Node>(e, true);
                    var sum = Vector2.zero;
                    var pts = new List<Vector2>();
                    for (int i = 0; i < nodes.Length; i++) { var p = new Vector2(nodes[i].m_Position.x, nodes[i].m_Position.z); pts.Add(p); sum += p; }
                    if (pts.Count == 0) continue;
                    if (!em.HasComponent<Native>(e)) ownedNodes.AddRange(pts);
                    else cands.Add((e, sum / pts.Count));
                }
            var L = MakeLayout(MainNetwork(RoadQuery()));
            float best = float.MaxValue; Entity bestE = Entity.Null;
            foreach (var c in cands)
            {
                // Next to your land: a corner shared with a tile you own.
                var nodes = em.GetBuffer<Game.Areas.Node>(c.e, true);
                bool touches = false;
                for (int i = 0; i < nodes.Length && !touches; i++)
                {
                    var p = new Vector2(nodes[i].m_Position.x, nodes[i].m_Position.z);
                    foreach (var o in ownedNodes) if ((o - p).sqrMagnitude < 4f) { touches = true; break; }
                }
                if (!touches) continue;
                float d = Vector2.Distance(c.c, L.centre);
                if (d < best) { best = d; bestE = c.e; centre = c.c; }
            }
            return bestE;
        }

        public void StartBuyTile()
        {
            if (JobRunning) { EnqueueSkill(StartBuyTile); return; }
            var mt = world.GetExistingSystemManaged<MapTilePurchaseSystem>();
            if (mt == null) return;
            var tile = BestTile(out var c);
            if (tile == Entity.Null) { Speech.Say("No tile next to your land to buy", false); return; }
            tileJob = new TileJob { tile = tile, at = c, origin = Position, wasSelecting = mt.selecting };
            mt.selecting = true;
            lastTool = toolSystem.activeTool; lastPrefab = toolSystem.activePrefab;
            x = c.x; z = c.y;
            tileJob.wait = 10;
            Speech.Say("Choosing the tile " + Mathf.RoundToInt(Vector2.Distance(tileJob.origin, c)) + " meters " + Text.Compass(c.x - tileJob.origin.x, c.y - tileJob.origin.y) + ", next to your land. Any key stops", false);
        }

        private void TileStep(Keyboard kb)
        {
            var job = tileJob;
            var mt = world.GetExistingSystemManaged<MapTilePurchaseSystem>();
            if (kb.anyKey.wasPressedThisFrame) { StopAllJobs(); FinishTile("Stopped"); return; }
            switch (job.step)
            {
                case 0:
                    if (!Settled(ref job.wait, ref job.stable, 4)) return;
                    Click();
                    job.step = 1; job.checkAt = Time.frameCount + 30; job.tries = 0;
                    return;
                case 1:
                    if (Time.frameCount < job.checkAt) return;
                    var st = mt.status;
                    int sel = 0; try { sel = mt.GetSelectedTileCount(); } catch { }
                    Log.Write("TILE status " + st + " selected " + sel + " cost " + mt.cost + " tool " + toolSystem.activeTool?.toolID);
                    if (sel == 0 && ++job.tries < 3) { Click(); job.checkAt = Time.frameCount + 30; return; }
                    var why = new List<string>();
                    if ((st & TilePurchaseErrorFlags.NoSelection) != 0) why.Add("the game did not take the choice");
                    if ((st & TilePurchaseErrorFlags.InsufficientFunds) != 0) why.Add("not enough money, it costs " + N(mt.cost));
                    if ((st & TilePurchaseErrorFlags.InsufficientPermits) != 0) why.Add("no tile permits left; the next milestone brings more");
                    if ((st & (TilePurchaseErrorFlags.NoAvailable | TilePurchaseErrorFlags.NoCurrentlyAvailable)) != 0) why.Add("no tiles can be bought now");
                    if (why.Count > 0) { FinishTile("Can't buy the tile: " + string.Join(", ", why)); return; }
                    int cost = Money(), upkeep = mt.upkeep;     // the price: what the money goes down by
                    mt.PurchaseSelection();
                    job.step = 2; job.checkAt = Time.frameCount + 20;
                    job.wait = cost; job.stable = upkeep;    // kept for the report
                    return;
                default:
                    if (Time.frameCount < job.checkAt) return;
                    bool ours = em.Exists(job.tile) && !em.HasComponent<Native>(job.tile);
                    int now = Money();
                    string price = job.wait >= 0 && now >= 0 ? (job.wait - now > 0 ? "for " + N(job.wait - now) + ", " + N(now) + " left" : "for free") : "";
                    FinishTile(ours ? "Bought the tile " + price + (job.stable > 0 ? ", upkeep " + N(job.stable) + " a month" : "") + ". New land to build on " + Text.Compass(job.at.x - job.origin.x, job.at.y - job.origin.y) : "The tile was not bought");
                    return;
            }
        }

        private void FinishTile(string msg)
        {
            var job = tileJob;
            tileJob = null;
            var mt = world.GetExistingSystemManaged<MapTilePurchaseSystem>();
            if (mt != null) mt.selecting = false;
            ToolOff();
            x = job.origin.x; z = job.origin.y;
            Notify(msg);
            NextSkillSoon();
        }
    }
}
