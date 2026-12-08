using System;
using System.Collections.Generic;
using System.Globalization;
using Game.City;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CS2Access
{
    /// <summary>
    /// The build menu (Tab on the map), like the architect menu of RimWorld Access: the game's own
    /// toolbar as a list you walk with the keys. Three levels: the toolbar (Zones, Roads, Electricity,
    /// the Bulldozer...), the categories of a menu (Small Roads, Medium Roads...), and the things to
    /// build. The lists come from the same prefab data the game's toolbar is made from, in the same
    /// order, filtered to the city's theme like the toolbar.
    /// Keys: Up / Down move, Home / End first and last, Right or Enter go in, Left or Backspace go
    /// back out, Enter on something to build picks it, F1 its description, letters jump to the next
    /// entry starting with them, Escape or Tab close.
    /// </summary>
    internal class BuildMenu
    {
        internal class Entry
        {
            public Entity entity;
            public string name;      // prefab name
            public string title;     // spoken name
            public int level;        // 0 toolbar, 1 category, 2 asset
            public bool isMenu;      // has children
            public List<Entry> children;
            public Entry parent;
        }

        private readonly MapCursor owner;
        private EntityManager em;
        private PrefabSystem prefabs;
        private ToolSystem tools;

        public bool IsOpen { get; private set; }
        // The toolbar, its menus and their contents; the entry the menu is on.
        private List<Entry> roots;
        private Entry current;
        private Entry lastPicked;
        private string typed = "";
        private float typedAt;

        public BuildMenu(MapCursor owner) { this.owner = owner; }

        public void Bind(World world)
        {
            em = world.EntityManager;
            prefabs = world.GetExistingSystemManaged<PrefabSystem>();
            tools = world.GetExistingSystemManaged<ToolSystem>();
        }

        // ------------------------------------------------------------------ building the lists

        private List<Entry> Toolbar()
        {
            var result = new List<Entry>();
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<UIGroupElement>(), ComponentType.ReadOnly<UIToolbarGroupData>());
            using (var groups = q.ToEntityArray(Allocator.Temp))
            {
                var sorted = new List<KeyValuePair<int, Entity>>();
                foreach (var g in groups) sorted.Add(new KeyValuePair<int, Entity>(em.GetComponentData<UIToolbarGroupData>(g).m_Priority, g));
                sorted.Sort((a, b) => a.Key.CompareTo(b.Key));
                foreach (var g in sorted)
                {
                    foreach (var e in SortedElements(g.Value))
                    {
                        bool isMenu = em.HasComponent<UIAssetMenuData>(e);
                        result.Add(new Entry { entity = e, name = PrefabName(e), level = 0, isMenu = isMenu });
                    }
                }
            }
            foreach (var en in result) en.title = TitleOf(en);
            return result;
        }

        private List<Entry> ChildrenOf(Entry parent)
        {
            if (parent.children != null) return parent.children;
            var result = new List<Entry>();
            if (parent.level == 0)
            {
                foreach (var c in SortedElements(parent.entity))
                {
                    if (!em.HasComponent<UIAssetCategoryData>(c) || !em.HasBuffer<UIGroupElement>(c)) continue;
                    if (AssetsOf(c).Count == 0) continue;
                    result.Add(new Entry { entity = c, name = PrefabName(c), level = 1, isMenu = true, parent = parent });
                }
            }
            else if (parent.level == 1)
            {
                foreach (var a in AssetsOf(parent.entity))
                    result.Add(new Entry { entity = a, name = PrefabName(a), level = 2, parent = parent });
            }
            foreach (var en in result) en.title = TitleOf(en);
            // A menu with a single category goes straight to its assets.
            if (parent.level == 0 && result.Count == 1)
            {
                var only = ChildrenOf(result[0]);
                foreach (var a in only) a.parent = parent;
                result = only;
            }
            parent.children = result;
            return result;
        }

        // Things to build in a category, like the toolbar shows them: the city's theme, no upgrades.
        private List<Entity> AssetsOf(Entity category)
        {
            var result = new List<Entity>();
            Entity theme = Entity.Null;
            try { theme = em.World.GetExistingSystemManaged<CityConfigurationSystem>().defaultTheme; } catch { }
            foreach (var a in SortedElements(category))
            {
                if (em.HasComponent<ServiceUpgradeData>(a)) continue;
                if (theme != Entity.Null && em.HasBuffer<ObjectRequirementElement>(a))
                {
                    var reqs = em.GetBuffer<ObjectRequirementElement>(a, true);
                    bool themed = false, ours = false;
                    for (int i = 0; i < reqs.Length; i++)
                    {
                        var r = reqs[i].m_Requirement;
                        if (em.HasComponent<ThemeData>(r)) { themed = true; if (r == theme) ours = true; }
                    }
                    if (themed && !ours) continue;
                }
                result.Add(a);
            }
            return result;
        }

        private List<Entity> SortedElements(Entity group)
        {
            var items = new List<KeyValuePair<int, Entity>>();
            if (!em.HasBuffer<UIGroupElement>(group)) return new List<Entity>();
            var buf = em.GetBuffer<UIGroupElement>(group, true);
            for (int i = 0; i < buf.Length; i++)
            {
                var p = buf[i].m_Prefab;
                int pri = em.HasComponent<UIObjectData>(p) ? em.GetComponentData<UIObjectData>(p).m_Priority : 0;
                items.Add(new KeyValuePair<int, Entity>(pri, p));
            }
            // Stable sort by priority, like the game's.
            var order = new List<int>();
            for (int i = 0; i < items.Count; i++) order.Add(i);
            order.Sort((a, b) => { int c = items[a].Key.CompareTo(items[b].Key); return c != 0 ? c : a.CompareTo(b); });
            var result = new List<Entity>();
            foreach (var i in order) result.Add(items[i].Value);
            return result;
        }

        private string PrefabName(Entity e)
        {
            try { return prefabs.GetPrefabName(e); } catch { return null; }
        }

        private string TitleOf(Entry en)
        {
            string n = en.name ?? "";
            string t = null;
            if (en.level == 0) t = Text.Translate("Services.NAME[" + n + "]") ?? Text.Translate("Assets.NAME[" + n + "]") ?? Text.Translate("Tools.TITLE[" + n + "]");
            else if (en.level == 1) t = Text.Translate("SubServices.NAME[" + n + "]") ?? Text.Translate("Assets.NAME[" + n + "]");
            else t = Text.Translate("Assets.NAME[" + n + "]");
            return t ?? Text.Humanize(n);
        }

        private string Description(Entry en)
        {
            string n = en.name ?? "";
            return Text.Translate("Assets.DESCRIPTION[" + n + "]") ?? Text.Translate("Services.DESCRIPTION[" + n + "]") ?? Text.Translate("SubServices.DESCRIPTION[" + n + "]");
        }

        // What unlocks a locked entry: "unlocks at milestone 3", "needs Elementary School". For a menu,
        // the soonest milestone among the things in it.
        private string Unlocks(Entry en)
        {
            int milestone = int.MaxValue;
            var needs = new List<string>();
            // A menu opens when the first thing in it unlocks: its own list names those things, so only
            // milestones count for menus.
            bool milestonesOnly = en.isMenu;
            void Look(Entity e)
            {
                if (!em.HasBuffer<UnlockRequirement>(e)) return;
                var reqs = em.GetBuffer<UnlockRequirement>(e, true);
                for (int i = 0; i < reqs.Length; i++)
                {
                    var r = reqs[i].m_Prefab;
                    if (r == e || r == Entity.Null) continue;
                    if (em.HasComponent<MilestoneData>(r)) milestone = Math.Min(milestone, em.GetComponentData<MilestoneData>(r).m_Index);
                    else if (IsLocked(r) && em.HasBuffer<UnlockRequirement>(r))
                    {
                        // A locked service (Healthcare & Deathcare) unlocks at a milestone of its own.
                        var rr = em.GetBuffer<UnlockRequirement>(r, true);
                        for (int j = 0; j < rr.Length; j++)
                            if (rr[j].m_Prefab != Entity.Null && em.HasComponent<MilestoneData>(rr[j].m_Prefab)) milestone = Math.Min(milestone, em.GetComponentData<MilestoneData>(rr[j].m_Prefab).m_Index);
                    }
                    if (em.HasComponent<MilestoneData>(r)) { }
                    else if (!milestonesOnly && IsLocked(r) && em.HasComponent<UIObjectData>(r))
                    {
                        string n = PrefabName(r);
                        string t = n == null ? null : Text.Translate("Assets.NAME[" + n + "]") ?? Text.Translate("Services.NAME[" + n + "]");
                        if (t != null && !needs.Contains(t)) needs.Add(t);
                    }
                }
            }
            try
            {
                Look(en.entity);
                if (en.isMenu)
                    foreach (var c in ChildrenOf(en)) { Look(c.entity); if (c.isMenu) foreach (var cc in ChildrenOf(c)) Look(cc.entity); }
            }
            catch { }
            var parts = new List<string>();
            if (milestone != int.MaxValue) parts.Add("unlocks at milestone " + milestone);
            if (needs.Count > 0) parts.Add("needs " + string.Join(" and ", needs.GetRange(0, Math.Min(2, needs.Count))));
            return parts.Count > 0 ? string.Join(", ", parts) : null;
        }

        private bool IsLocked(Entity e)
        {
            try { return em.HasComponent<Locked>(e) && em.IsComponentEnabled<Locked>(e); } catch { return false; }
        }

        private List<Entry> Siblings(Entry en) => en.parent == null ? roots : en.parent.children;

        // "Roads, menu, 4 of 16"; "Two-Lane Road, costs 50,000, 1 of 28".
        private string Describe(Entry en)
        {
            var parts = new List<string> { en.title };
            if (IsLocked(en.entity)) { parts.Add("locked"); string why = Unlocks(en); if (why != null) parts.Add(why); }
            if (!en.isMenu && em.HasComponent<PlaceableObjectData>(en.entity))
            {
                uint cost = em.GetComponentData<PlaceableObjectData>(en.entity).m_ConstructionCost;
                if (cost > 0) parts.Add("costs " + cost.ToString("N0", CultureInfo.InvariantCulture));
            }
            else if (!en.isMenu && em.HasComponent<PlaceableNetData>(en.entity))
            {
                // Roads, pipes and lines are priced by length: the game's figure is for each 8 meter cell.
                uint per = em.GetComponentData<PlaceableNetData>(en.entity).m_DefaultConstructionCost;
                if (per > 0) parts.Add("costs " + per.ToString("N0", CultureInfo.InvariantCulture) + " per 8 meters");
            }
            if (en.isMenu) parts.Add("menu");
            var sib = Siblings(en);
            parts.Add((sib.IndexOf(en) + 1) + " of " + sib.Count);
            return string.Join(", ", parts);
        }

        private void Say(Entry en, string before = null)
        {
            Speech.Say((before ?? "") + Describe(en));
        }

        public struct Asset
        {
            public Entity entity;
            public string title;
            public bool locked;
            public uint cost;
            public string unlocks;
        }

        private List<Entry> allCache;
        private float allCacheAt;

        /// <summary>Everything in the build menu that passes the filter (for the City helper).</summary>
        public List<Asset> Assets(Func<Entity, bool> filter)
        {
            var result = new List<Asset>();
            var saveRoots = roots;
            try
            {
                // The whole menu, read once a minute (the helper asks many times in a row).
                if (allCache == null || UnityEngine.Time.realtimeSinceStartup - allCacheAt > 60f)
                {
                    roots = Toolbar();
                    allCache = new List<Entry>(All());
                    allCacheAt = UnityEngine.Time.realtimeSinceStartup;
                }
                foreach (var en in allCache)
                {
                    if (en.isMenu || !filter(en.entity)) continue;
                    if (result.Exists(a => a.entity == en.entity)) continue;
                    bool locked = IsLocked(en.entity);
                    uint cost = em.HasComponent<PlaceableObjectData>(en.entity) ? em.GetComponentData<PlaceableObjectData>(en.entity).m_ConstructionCost : 0;
                    result.Add(new Asset { entity = en.entity, title = en.title, locked = locked, cost = cost, unlocks = locked ? Unlocks(en) : null });
                }
            }
            catch (Exception e) { Log.Write("ERROR assets: " + e.Message); }
            finally { if (IsOpen) roots = saveRoots; }
            return result;
        }

        /// <summary>The toolbar entry for the bulldozer, to switch it on with Delete.</summary>
        public Entity BulldozerEntity()
        {
            foreach (var en in Toolbar())
                if (prefabs.TryGetPrefab<PrefabBase>(en.entity, out var p) && p is BulldozePrefab) return en.entity;
            return Entity.Null;
        }

        /// <summary>The spoken name of a prefab, as the menu would say it.</summary>
        public string TitleOfPrefab(PrefabBase p)
        {
            if (p == null) return null;
            string n = p.name;
            return Text.Translate("Assets.NAME[" + n + "]") ?? Text.Translate("Services.NAME[" + n + "]") ?? Text.Humanize(n);
        }

        // ------------------------------------------------------------------ opening and walking
        // One menu at a time: Up and Down move inside the menu you are in and stop at its ends,
        // Enter goes into a menu or picks what to build, Escape goes back out.

        public void Open()
        {
            var top = Toolbar();
            if (top.Count == 0) { Speech.Say("Build menu is empty"); return; }
            IsOpen = true;
            typed = "";
            roots = top;
            current = top[0];
            // Open where you were: the thing picked last, or the active tool's.
            Entity want = Entity.Null;
            var ap = tools.activePrefab;
            if (ap != null) { try { want = prefabs.GetEntity(ap); } catch { } }
            if (want == Entity.Null && lastPicked != null) want = lastPicked.entity;
            // Always open at the main level, on the menu used last ("Build menu. Roads, menu, 4 of 16");
            // Enter then goes down the way to what was picked before.
            trail = null;
            if (want != Entity.Null && Reveal(want)) { trail = current; while (current.parent != null) current = current.parent; }
            Say(current, "Build menu. ");
        }

        /// <summary>
        /// Opens on a given menu ("Electricity"), and inside it on a category ("Residential") if given,
        /// for the fix menu: "Build menu, Zones. Residential Zones, menu, 1 of 5".
        /// </summary>
        public void OpenAt(string menuName, string categoryName = null)
        {
            var top = Toolbar();
            if (top.Count == 0) { Speech.Say("Build menu is empty"); return; }
            roots = top;
            typed = "";
            trail = null;
            bool Match(Entry en, string key) => en.title.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 || (en.name ?? "").IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0;
            var root = top.Find(en => Match(en, menuName)) ?? top[0];
            current = root;
            string where = "";
            if (categoryName != null && root.isMenu)
            {
                var cat = ChildrenOf(root).Find(en => Match(en, categoryName));
                if (cat != null) { current = cat; where = ", " + root.title; }
            }
            IsOpen = true;
            Say(current, "Build menu" + where + ". ");
        }

        // What was picked last (or the active tool's), to come back to it when going into its menus.
        private Entry trail;

        private static bool Holds(Entry menu, Entry e)
        {
            for (var p = e?.parent; p != null; p = p.parent) if (p == menu) return true;
            return false;
        }

        // Puts the menu on an entity anywhere in the menus.
        private bool Reveal(Entity want)
        {
            foreach (var en in All())
            {
                if (en.entity != want) continue;
                current = en;
                return true;
            }
            return false;
        }

        // Every entry, menus and their contents, in order (loads the menus' contents).
        private List<Entry> All()
        {
            var all = new List<Entry>();
            void Add(List<Entry> list)
            {
                foreach (var en in list)
                {
                    all.Add(en);
                    if (en.isMenu) Add(ChildrenOf(en));
                }
            }
            Add(roots);
            return all;
        }

        public void Close(bool silent = false)
        {
            if (!IsOpen) return;
            IsOpen = false;
            owner.MenuClosed();
            if (!silent) Speech.Say("Closed");
        }

        /// <summary>Called every frame while open.</summary>
        public void Update(Keyboard kb)
        {
            if (kb == null) return;
            bool shift = kb.shiftKey.isPressed;
            if (KeyRepeat.Pressed(kb.downArrowKey)) Move(1);
            else if (KeyRepeat.Pressed(kb.upArrowKey)) Move(-1);
            else if (kb.homeKey.wasPressedThisFrame) { current = Siblings(current)[0]; Say(current); }
            else if (kb.endKey.wasPressedThisFrame) { var s = Siblings(current); current = s[s.Count - 1]; Say(current); }
            else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame)
                Enter(!kb.rightArrowKey.wasPressedThisFrame);
            else if (kb.leftArrowKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame) Back(false);
            else if (kb.escapeKey.wasPressedThisFrame) Back(true);
            else if (kb.tabKey.wasPressedThisFrame && !shift) Close();
            else if (kb.f1Key.wasPressedThisFrame) Speech.Say(Description(current) ?? "no description");
            else if (!kb.ctrlKey.isPressed && !kb.altKey.isPressed)
            {
                // Letters and digits: the character the key makes on this keyboard layout.
                for (Key k = Key.A; k <= Key.Z; k++) if (kb[k].wasPressedThisFrame) { TypeAhead(KeyChar(kb, k)); return; }
                for (Key k = Key.Digit1; k <= Key.Digit0; k++) if (kb[k].wasPressedThisFrame) { TypeAhead(KeyChar(kb, k)); return; }
            }
        }

        private static char KeyChar(Keyboard kb, Key k)
        {
            string d = kb[k].displayName;
            if (!string.IsNullOrEmpty(d) && d.Length == 1) return d[0];
            if (k >= Key.A && k <= Key.Z) return (char)('a' + (k - Key.A));
            return k == Key.Digit0 ? '0' : (char)('1' + (k - Key.Digit1));
        }

        // Up and Down: inside the menu you are in. At its first or last entry they stay there and
        // say it again; they don't wrap round or run on into the next menu.
        private void Move(int d)
        {
            var s = Siblings(current);
            int to = s.IndexOf(current) + d;
            if (to >= 0 && to < s.Count) current = s[to];
            Say(current);
        }

        // Enter: into a menu ("Roads. Small Roads, menu, 1 of 9"), or pick what to build.
        // Right does the same for menus, and only says the entry for things to build.
        private void Enter(bool pick)
        {
            var en = current;
            if (en.isMenu)
            {
                var kids = ChildrenOf(en);
                if (kids.Count == 0) { Speech.Say("empty"); return; }
                current = kids[0];
                // Come back to the last thing picked, or the menu it is in.
                if (trail != null) foreach (var k in kids) if (k == trail || Holds(k, trail)) current = k;
                Say(current, en.title + ". ");
                return;
            }
            if (!pick) { Say(en); return; }
            if (IsLocked(en.entity)) { Speech.Say(en.title + " is locked"); return; }
            if (!prefabs.TryGetPrefab<PrefabBase>(en.entity, out var prefab)) { Speech.Say("Can't use " + en.title); return; }
            lastPicked = en;
            Close(true);
            owner.PickedFromMenu(prefab, en.title);
        }

        // Escape, Left, Backspace: back out to the menu this is in. Escape at the top closes the menu.
        private void Back(bool closeAtTop)
        {
            var p = current.parent;
            if (p == null)
            {
                if (closeAtTop) Close();
                else Say(current);
                return;
            }
            current = p;
            Say(current);
        }

        // Letters jump to the next entry in this menu whose name starts with what was typed
        // (within a second); the same letter again goes on to the next one.
        private void TypeAhead(char c)
        {
            if (char.IsControl(c)) return;
            float now = Time.realtimeSinceStartup;
            if (now - typedAt > 1f) typed = "";
            typedAt = now;
            string prev = typed;
            typed += char.ToLowerInvariant(c);
            if (Find(typed, prev.Length > 0)) return;
            typed = char.ToLowerInvariant(c).ToString();
            if (Find(typed, false)) return;
            Speech.Say("no " + c);
        }

        private bool Find(string text, bool includeCurrent)
        {
            var list = Siblings(current);
            int at = list.IndexOf(current);
            int start = includeCurrent ? at : at + 1;
            for (int n = 0; n < list.Count; n++)
            {
                var en = list[(start + n) % list.Count];
                if (!en.title.ToLowerInvariant().StartsWith(text, StringComparison.Ordinal)) continue;
                current = en;
                Say(en);
                return true;
            }
            return false;
        }
    }
}

