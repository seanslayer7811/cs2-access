using System;
using System.Collections.Generic;
using Game.Buildings;
using Game.Prefabs;
using Unity.Entities;
using UnityEngine.InputSystem;

namespace CS2Access
{
    /// <summary>
    /// Enter on a building with a problem: a short list of what is wrong and what can be done about it.
    /// The first entries say each problem with the game's own explanation; then come the fixes that
    /// fit ("Build more power: open Electricity in the build menu", "Go to the nearest landfill",
    /// "Zone more homes", "Bulldoze it"); then the building's information panel, and Close.
    /// Up and Down move (they stop at the ends), Enter does it, Escape closes.
    /// </summary>
    internal class FixMenu
    {
        private class Option
        {
            public string label;
            public Action run;
        }

        private readonly MapCursor cursor;
        private readonly List<Option> options = new List<Option>();
        private int index;
        public bool IsOpen { get; private set; }

        public FixMenu(MapCursor cursor) { this.cursor = cursor; }

        public void Open(Entity building, string name, List<MapReader.Problem> problems)
        {
            options.Clear();
            index = 0;
            var titles = problems.ConvertAll(p => p.title);
            foreach (var p in problems)
            {
                var pp = p;
                options.Add(new Option { label = "What is wrong: " + pp.title, run = () => Speech.Say(pp.title + ". " + (string.IsNullOrEmpty(pp.description) ? "" : pp.description)) });
            }
            var added = new HashSet<string>();
            void Fix(string label, Action run) { if (added.Add(label)) options.Add(new Option { label = label, run = run }); }
            foreach (var p in problems) AddFixes(p.key, building, Fix);
            Fix("Open its information panel", () => { Close(true); cursor.InspectHere(); });
            Fix("Close", () => Close(false));
            IsOpen = true;
            Speech.Say(name + ": " + string.Join(", ", titles) + ". " + Describe());
        }

        private string Describe() => options[index].label + ", " + (index + 1) + " of " + options.Count;

        public void Close(bool silent)
        {
            if (!IsOpen) return;
            IsOpen = false;
            cursor.MenuClosed();
            if (!silent) Speech.Say("Closed");
        }

        public void Update(Keyboard kb)
        {
            if (KeyRepeat.Pressed(kb.downArrowKey)) { if (index < options.Count - 1) index++; Speech.Say(Describe()); }
            else if (KeyRepeat.Pressed(kb.upArrowKey)) { if (index > 0) index--; Speech.Say(Describe()); }
            else if (kb.homeKey.wasPressedThisFrame) { index = 0; Speech.Say(Describe()); }
            else if (kb.endKey.wasPressedThisFrame) { index = options.Count - 1; Speech.Say(Describe()); }
            else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
            {
                var o = options[index];
                // Fixes that move on (open a menu, go somewhere) close this list first.
                if (!o.label.StartsWith("What is wrong", StringComparison.Ordinal)) Close(true);
                try { o.run(); } catch (Exception e) { Log.Write("ERROR fix: " + e); }
            }
            else if (kb.escapeKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame) Close(false);
        }

        private static bool Has(string key, params string[] parts)
        {
            foreach (var p in parts) if (key.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // What can be done for each problem.
        private void AddFixes(string key, Entity building, Action<string, Action> fix)
        {
            var c = cursor;
            if (key == "NoPowerConnection" || Has(key, "Powerline Not Connected", "Bottleneck Notification") && Has(key, "Electric", "Powerline"))
            {
                if (Has(key, "NoPowerConnection") && !c.HasAny("Electricity")) fix("Build a power plant for me, in a good place", () => c.HelperBuild("Electricity"));
                else if (Has(key, "NoPowerConnection")) fix("Join this road to power for me, with a power line", () => c.ConnectFor("power"));
                fix("Go to the nearest power plant, to follow the roads from it", () => c.GoToNearest("power plant", (e, p) => c.EM.HasComponent<ElectricityProducer>(e)));
                fix("Build a power plant: open Electricity in the build menu", () => c.OpenBuildMenuAt("Electricity"));
                fix("Build a road to join this one: open Roads in the build menu", () => c.OpenBuildMenuAt("Roads"));
            }
            else if (Has(key, "Electric", "Battery"))
            {
                fix("Build more power for me, in a good place", () => c.HelperBuild("Electricity"));
                fix("Build more power: open Electricity in the build menu", () => c.OpenBuildMenuAt("Electricity"));
                fix("Go to the nearest power plant", () => c.GoToNearest("power plant", (e, p) => c.EM.HasComponent<ElectricityProducer>(e)));
            }
            if (key == "NoWaterConnection" || key == "NoSewageConnection" || Has(key, "Pipeline Not Connected"))
            {
                if (key == "NoWaterConnection" && !c.HasAny("Water")) fix("Build a water pump for me, in a good place", () => c.HelperBuild("Water"));
                else if (key == "NoWaterConnection") fix("Join this road to water for me, with a pipe", () => c.ConnectFor("water"));
                if (key == "NoSewageConnection" && !c.HasAny("Sewage")) fix("Build a sewage outlet for me, in a good place", () => c.HelperBuild("Sewage"));
                else if (key == "NoSewageConnection") fix("Join this road to sewage for me, with a pipe", () => c.ConnectFor("sewage"));
                fix("Go to the nearest water pump, to follow the roads from it", () => c.GoToNearest("water pump", (e, p) => c.EM.HasComponent<Game.Buildings.WaterPumpingStation>(e)));
                fix("Build a road to join this one: open Roads in the build menu", () => c.OpenBuildMenuAt("Roads"));
            }
            else if (Has(key, "Water Notification", "Surface Water", "Groundwater", "Water Not Enough", "Dirty Water"))
            {
                fix("Build more water for me, in a good place", () => c.HelperBuild("Water"));
                fix("Build more water: open Water and Sewage in the build menu", () => c.OpenBuildMenuAt("Water"));
                fix("Go to the nearest shore, for a water pump", () => c.GoToNearestShore());
            }
            if (Has(key, "Sewage Notification", "Sewage Not Enough"))
                fix("Build more sewage handling for me, in a good place", () => c.HelperBuild("Sewage"));
            if (Has(key, "Sewage Notification", "Sewage Not Enough"))
                fix("Build sewage treatment: open Water and Sewage in the build menu", () => c.OpenBuildMenuAt("Water"));
            if (Has(key, "Garbage"))
            {
                fix("Build a landfill for me, in a good place", () => c.HelperBuild("Garbage"));
                fix("Build a landfill: open Garbage Management in the build menu", () => c.OpenBuildMenuAt("Garbage"));
                fix("Go to the nearest garbage service", () => c.GoToNearestService("Garbage"));
            }
            if (Has(key, "Ambulance", "Hospital"))
            {
                fix("Build a clinic for me, near the homes", () => c.HelperBuild("Healthcare"));
                fix("Build a clinic: open Healthcare in the build menu", () => c.OpenBuildMenuAt("Health"));
                fix("Go to the nearest health service", () => c.GoToNearestService("Health"));
            }
            if (Has(key, "Hearse"))
                fix("Build a cemetery for me, in a good place", () => c.HelperBuild("Deathcare"));
            if (Has(key, "Hearse"))
                fix("Build a cemetery or crematory: open Healthcare and Deathcare in the build menu", () => c.OpenBuildMenuAt("Health"));
            if (Has(key, "Crime"))
            {
                fix("Build a police station for me, near the homes", () => c.HelperBuild("Police"));
                fix("Build a police station: open Police in the build menu", () => c.OpenBuildMenuAt("Police"));
                fix("Go to the nearest police", () => c.GoToNearestService("Police"));
            }
            if (Has(key, "Fire Notification"))
            {
                fix("Build a fire station for me, near the homes", () => c.HelperBuild("Fire"));
                fix("Build a fire station: open Fire and Rescue in the build menu", () => c.OpenBuildMenuAt("Fire"));
                fix("Go to the nearest fire station", () => c.GoToNearestService("Fire"));
            }
            if (Has(key, "Abandoned", "Burned Down", "Destroyed", "Condemned", "Collapsed"))
                fix("Bulldoze it, so it can be rebuilt", () => c.BulldozeHere());
            if (Has(key, "Abandoned", "Burned Down", "Destroyed", "Condemned", "Collapsed"))
                fix("Clear every abandoned and destroyed building in the city", () => c.StartClear(c.ClearTargets()));
            if (Has(key, "MissingUneducatedWorkers", "No Customers", "Rent Too High"))
            {
                fix("Zone what the city asks for, for me", () => c.ZoneForMe());
                fix("Zone more homes: open Residential zones in the build menu", () => c.OpenBuildMenuAt("Zones", "Residential"));
                fix("Go to the nearest land that is not zoned", () => c.GoToNearestUnzoned());
            }
            if (Has(key, "MissingEducatedWorkers"))
                fix("Build a school for me, near the homes", () => c.HelperBuild("Education"));
            if (Has(key, "MissingEducatedWorkers"))
                fix("Build schools: open Education in the build menu", () => c.OpenBuildMenuAt("Education"));
            if (Has(key, "No Road Access", "Dead End", "Traffic", "No Car Access", "No Pedestrian Access", "No Outside Connection"))
            {
                fix("Build roads: open Roads in the build menu", () => c.OpenBuildMenuAt("Roads"));
                fix("Go to the nearest road", () => c.GoToNearestRoad());
            }
            if (Has(key, "Turned Off"))
                fix("Open its information panel to switch it on", () => c.InspectHere());
        }
    }
}
