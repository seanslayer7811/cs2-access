using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace CS2Access
{
    /// <summary>
    /// The game's notifications, read aloud as they happen and kept for later: Chirper posts,
    /// milestones and what they unlock, fires, the event journal (disasters and city events), money
    /// running low, and the mod's own alerts (shortages, new kinds of warnings). Alt+N says the latest;
    /// pressing it again goes back through older ones. The City helper lists them too.
    /// </summary>
    internal partial class MapCursor
    {
        public static bool ReadChirper = true;
        private readonly List<string> news = new List<string>();
        public IReadOnlyList<string> News => news;
        private int newsBack = -1;
        private float newsBackAt;

        /// <summary>Say it (after what is being said) and keep it in the list.</summary>
        public void Notify(string text, bool speak = true)
        {
            if (string.IsNullOrEmpty(text)) return;
            string when = GameTimeWords();
            news.Add(text + (when != null ? ", " + when : ""));
            if (news.Count > 50) news.RemoveAt(0);
            if (speak) Speech.Say(text, false);
        }

        private string GameTimeWords()
        {
            try
            {
                var ts = world.GetExistingSystemManaged<TimeSystem>();
                if (ts == null) return null;
                var dt = ts.GetCurrentDateTime();
                return dt.ToString("d MMMM, HH:mm", CultureInfo.InvariantCulture);
            }
            catch { return null; }
        }

        // Alt+N: the latest notification, then older ones.
        private void SayNews()
        {
            if (news.Count == 0) { Speech.Say("No notifications yet"); return; }
            float now = Time.realtimeSinceStartup;
            if (newsBack < 0 || now - newsBackAt > 6f) newsBack = news.Count - 1;
            else newsBack = Math.Max(0, newsBack - 1);
            newsBackAt = now;
            int n = news.Count - newsBack;
            Speech.Say(news[newsBack] + ". " + (n == 1 ? "Latest" : n + " back") + ", " + news.Count + " in all" + (newsBack == 0 ? ", the oldest" : ""));
        }

        // ------------------------------------------------------------------ watching

        private float nextNewsCheck;
        private bool newsKnown;
        private uint lastChirpFrame;
        private readonly HashSet<Entity> knownFires = new HashSet<Entity>();
        private readonly HashSet<Entity> knownJournal = new HashSet<Entity>();
        private int knownMilestone = -1;
        private HashSet<Entity> lockedBefore;
        private int moneyState;      // 0 fine, 1 low, 2 in debt
        private Entity newsCity = Entity.Null;
        private float quietUntil;

        // A newly loaded city: everything that watches takes stock quietly for a few seconds.
        private void NoteCity()
        {
            var city = world.GetExistingSystemManaged<CitySystem>()?.City ?? Entity.Null;
            if (city == newsCity) return;
            newsCity = city; newsKnown = false; lastChirpFrame = 0; knownFires.Clear(); knownJournal.Clear();
            knownMilestone = -1; moneyState = 0; news.Clear(); quietUntil = Time.realtimeSinceStartup + 10f;
        }

        private void WatchNews(bool active)
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextNewsCheck) return;
            nextNewsCheck = now + 2f;
            try
            {
                NoteCity();
                if (now < quietUntil) newsKnown = false;
                bool say = newsKnown && active;
                WatchChirps(say);
                WatchFires(say);
                WatchJournal(say);
                WatchMilestone(say);
                WatchMoney(say);
                newsKnown = true;
            }
            catch (Exception e) { Log.Write("ERROR news: " + e.Message); }
        }

        private void WatchChirps(bool say)
        {
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Triggers.Chirp>());
            var fresh = new List<(uint frame, Entity e)>();
            uint max = lastChirpFrame;
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var e in list)
                {
                    var c = em.GetComponentData<Game.Triggers.Chirp>(e);
                    if (c.m_CreationFrame > lastChirpFrame) fresh.Add((c.m_CreationFrame, e));
                    if (c.m_CreationFrame > max) max = c.m_CreationFrame;
                }
            lastChirpFrame = max;
            if (!newsKnown) return;       // taking stock
            fresh.Sort((a, b) => a.frame.CompareTo(b.frame));
            foreach (var f in fresh)
            {
                string text = ChirpText(f.e);
                if (text != null) Notify("Chirper: " + text, say && ReadChirper);
            }
        }

        private static readonly Regex Placeholder = new Regex(@"\{([A-Za-z_]+?)_?(\d*)\}");

        private string ChirpText(Entity chirp)
        {
            var ui = world.GetExistingSystemManaged<Game.UI.InGame.ChirperUISystem>();
            if (ui == null) return null;
            string id = ui.GetMessageID(chirp);
            if (string.IsNullOrEmpty(id)) return null;
            string text = Text.Translate(id);
            if (text == null) return null;
            var links = new List<string>();
            if (em.HasBuffer<Game.Triggers.ChirpEntity>(chirp))
            {
                var buf = em.GetBuffer<Game.Triggers.ChirpEntity>(chirp, true);
                for (int i = 0; i < buf.Length; i++) links.Add(MapReader.Instance?.EntityName(buf[i].m_Entity) ?? "");
            }
            int next = 0;
            text = Placeholder.Replace(text, m =>
            {
                int idx;
                if (m.Groups[2].Value.Length > 0 && int.TryParse(m.Groups[2].Value, out idx)) idx -= 1;
                else idx = next;
                next = idx + 1;
                return idx >= 0 && idx < links.Count ? links[idx] : "";
            });
            var c = em.GetComponentData<Game.Triggers.Chirp>(chirp);
            string sender = MapReader.Instance?.EntityName(c.m_Sender);
            return (string.IsNullOrEmpty(sender) ? "" : sender + ": ") + text;
        }

        private void WatchFires(bool say)
        {
            var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Events.OnFire>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            var now = new HashSet<Entity>();
            var started = new List<Entity>();
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var e in list) { now.Add(e); if (!knownFires.Contains(e)) started.Add(e); }
            if (say && started.Count > 0)
            {
                var t = em.GetComponentData<Game.Objects.Transform>(started[0]).m_Position;
                var p = new Vector2(t.x, t.z);
                float d = Vector2.Distance(Position, p);
                Notify("Fire! " + (MapReader.Instance?.BuildingName(started[0]) ?? "A building") + " is burning, " + Mathf.RoundToInt(d) + " meters " + Text.Compass(p.x - x, p.y - z)
                    + (started.Count > 1 ? ", and " + (started.Count - 1) + " more" : "") + ". Control Page Down to Problems finds it");
            }
            knownFires.Clear();
            foreach (var e in now) knownFires.Add(e);
        }

        private void WatchJournal(bool say)
        {
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Events.EventJournalEntry>());
            using (var list = q.ToEntityArray(Allocator.Temp))
                foreach (var e in list)
                {
                    if (!knownJournal.Add(e) || !newsKnown) continue;
                    var ev = em.GetComponentData<Game.Events.EventJournalEntry>(e).m_Event;
                    string name = null;
                    if (ev != Entity.Null && em.Exists(ev) && em.HasComponent<PrefabRef>(ev))
                    {
                        string pn = null;
                        try { pn = prefabs.GetPrefabName(em.GetComponentData<PrefabRef>(ev).m_Prefab); } catch { }
                        if (pn != null) name = Text.Translate("Journal.EVENT_TITLE[" + pn + "]") ?? Text.Translate("EventJournal.TITLE[" + pn + "]") ?? Text.Translate("Assets.NAME[" + pn + "]") ?? Text.Humanize(pn);
                    }
                    Notify("Event: " + (name ?? "something happened in the city") + ". The event journal has the details");
                }
        }

        private int MilestoneReached()
        {
            var citySys = world.GetExistingSystemManaged<CitySystem>();
            if (citySys == null) return -1;
            int xp = citySys.XP, reached = 0;
            var mq = em.CreateEntityQuery(ComponentType.ReadOnly<MilestoneData>());
            using (var ms = mq.ToComponentDataArray<MilestoneData>(Allocator.Temp))
                foreach (var m in ms) if (m.m_XpRequried <= xp) reached = Math.Max(reached, m.m_Index);
            return reached;
        }

        private HashSet<Entity> LockedThings()
        {
            var set = new HashSet<Entity>();
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<UIObjectData>(), ComponentType.ReadOnly<Locked>());
            using (var list = q.ToEntityArray(Allocator.Temp)) foreach (var e in list) set.Add(e);
            return set;
        }

        private float milestoneCheckAt = -1f;

        private void WatchMilestone(bool say)
        {
            int m = MilestoneReached();
            if (m < 0) return;
            if (knownMilestone < 0 || !newsKnown) { knownMilestone = m; lockedBefore = LockedThings(); return; }
            if (m > knownMilestone && milestoneCheckAt < 0f) milestoneCheckAt = Time.realtimeSinceStartup + 3f;   // unlocking takes a moment
            if (milestoneCheckAt < 0f || Time.realtimeSinceStartup < milestoneCheckAt) return;
            milestoneCheckAt = -1f;
            var lockedNow = LockedThings();
            var names = new List<string>();
            if (lockedBefore != null)
                foreach (var e in lockedBefore)
                {
                    if (lockedNow.Contains(e)) continue;
                    string pn = null;
                    try { pn = prefabs.GetPrefabName(e); } catch { }
                    if (pn == null) continue;
                    string t = Text.Translate("Assets.NAME[" + pn + "]") ?? Text.Translate("Services.NAME[" + pn + "]");
                    if (t != null && !names.Contains(t)) names.Add(t);
                }
            string title = Text.Translate("Progression.MILESTONE_NAME:" + m) ?? Text.Translate("Progression.MILESTONE_NAME[" + m + "]");
            string list = names.Count == 0 ? "" : ". Unlocked " + names.Count + ": " + string.Join(", ", names.GetRange(0, Math.Min(12, names.Count))) + (names.Count > 12 ? ", and more" : "");
            Notify("Milestone " + m + " reached" + (title != null ? ": " + title : "") + list + ". H shows what you can build now", say);
            knownMilestone = m;
            lockedBefore = lockedNow;
        }

        private void WatchMoney(bool say)
        {
            int money = Money();
            if (money == -1) { moneyState = 0; return; }
            int state = money < 0 ? 2 : money < 20000 ? 1 : 0;
            if (state > moneyState && say)
                Notify(state == 2 ? "Alert: the city is in debt, " + money.ToString("N0", CultureInfo.InvariantCulture) + ". Raise taxes or take a loan: H, Money"
                                  : "Alert: money is running low, " + money.ToString("N0", CultureInfo.InvariantCulture) + " left. H, Money has taxes and loans");
            else if (state == 0 && moneyState > 0 && money > 40000) { if (say) Notify("Money is fine again, " + money.ToString("N0", CultureInfo.InvariantCulture)); }
            if (state > moneyState || state == 0 && money > 40000) moneyState = state;
        }
    }
}
