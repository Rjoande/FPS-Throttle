using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace FPSThrottle
{
    // Makes the game unload debris much closer to the active vessel than usual, by
    // shortening the load and unload distances of those vessels only. An unloaded
    // vessel has no parts in the scene, so it costs no scripts, cameras or effects.
    // Pieces that came off the active vessel count as debris whatever their type:
    // the game types a piece after its parts, so a station module stays a Station.
    internal sealed class DebrisLever : Lever
    {
        private const float ScanInterval = 2f;
        private const float MinDistance = 100f;
        private const float MaxDistance = 2000f;
        private const float DistanceStep = 50f;
        private const float LoadRatio = 2f / 3f;

        // A vessel whose distances were shortened. What it is made of is noted while
        // it is loaded, because an unloaded vessel has no parts to look at.
        private sealed class Entry
        {
            public Vessel Vessel;
            public VesselRanges Original;
            public bool CrewCapable;
            public bool Command;
            public bool SpaceObject;
        }

        private readonly Dictionary<Vessel, Entry> saved = new Dictionary<Vessel, Entry>();
        private readonly List<Entry> dropped = new List<Entry>();

        // Pieces separated from the active vessel, or from another such piece, in this flight.
        private readonly HashSet<Vessel> separated = new HashSet<Vessel>();

        private int fromState = Governor.Limit;
        private float unloadDistance = 150f;
        private bool keepCrewCapable = true;
        private bool keepCommand = true;
        private bool keepSpaceObjects = true;
        private bool active;
        private float nextScan;

        public override string Id => "debris";
        public override string Title => "Debris";
        public override string Status => active ? saved.Count + " shortened" : "standby below " + StateLabel(fromState);
        public override bool HasOptions => true;

        public override void Configure(ConfigNode node)
        {
            fromState = ReadFromState(node, Governor.Limit);
            unloadDistance = 150f;
            keepCrewCapable = keepCommand = keepSpaceObjects = true;
            if (node != null)
            {
                node.TryGetValue("unloadDistance", ref unloadDistance);
                node.TryGetValue("keepCrewCapable", ref keepCrewCapable);
                node.TryGetValue("keepCommand", ref keepCommand);
                node.TryGetValue("keepSpaceObjects", ref keepSpaceObjects);
            }
            unloadDistance = Mathf.Clamp(unloadDistance, MinDistance, MaxDistance);
            Refresh();
        }

        public override void LoadUser(ConfigNode user)
        {
            user.TryGetValue("debris_unloadDistance", ref unloadDistance);
            user.TryGetValue("debris_keepCrewCapable", ref keepCrewCapable);
            user.TryGetValue("debris_keepCommand", ref keepCommand);
            user.TryGetValue("debris_keepSpaceObjects", ref keepSpaceObjects);
            unloadDistance = Mathf.Clamp(unloadDistance, MinDistance, MaxDistance);
            Refresh();
        }

        public override void SaveUser(ConfigNode user)
        {
            user.AddValue("debris_unloadDistance", unloadDistance.ToString(CultureInfo.InvariantCulture));
            user.AddValue("debris_keepCrewCapable", keepCrewCapable);
            user.AddValue("debris_keepCommand", keepCommand);
            user.AddValue("debris_keepSpaceObjects", keepSpaceObjects);
        }

        public override void DrawOptions()
        {
            float distance = ThrottleWindow.Adjust("Unload distance", unloadDistance, DistanceStep, MinDistance, MaxDistance);
            bool crew = GUILayout.Toggle(keepCrewCapable, "Keep crew-capable parts");
            bool command = GUILayout.Toggle(keepCommand, "Keep command parts");
            bool objects = GUILayout.Toggle(keepSpaceObjects, "Keep asteroids and comets");
            if (distance == unloadDistance && crew == keepCrewCapable && command == keepCommand && objects == keepSpaceObjects) return;
            unloadDistance = distance;
            keepCrewCapable = crew;
            keepCommand = command;
            keepSpaceObjects = objects;
            Refresh();
        }

        protected override void OnLevel(int level)
        {
            active = level > 0 && level >= fromState;
            if (!active) RestoreRanges();
            nextScan = 0f;
        }

        // Fired for decoupling, undocking and structural failure alike.
        public void OnSeparated(Vessel from, Vessel piece)
        {
            if (piece == null || from == null) return;
            if (from == FlightGlobals.ActiveVessel || separated.Contains(from)) separated.Add(piece);
        }

        public void ForgetSeparated()
        {
            separated.Clear();
        }

        public override void Tick(float now)
        {
            if (!active || now < nextScan) return;
            nextScan = now + ScanInterval;
            Vessel current = FlightGlobals.ActiveVessel;
            if (current == null) return;
            Vessel target = TargetVessel();

            // Give the normal distances back to vessels that no longer qualify.
            dropped.Clear();
            foreach (Entry entry in saved.Values)
                if (entry.Vessel == null || !IsFragment(entry.Vessel, current, target) || !IsAllowed(entry)) dropped.Add(entry);
            for (int i = 0; i < dropped.Count; i++)
            {
                if (dropped[i].Vessel != null) dropped[i].Vessel.vesselRanges = dropped[i].Original;
                saved.Remove(dropped[i].Vessel);
            }
            dropped.Clear();

            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            for (int i = 0; i < loaded.Count; i++)
            {
                Vessel vessel = loaded[i];
                if (vessel == null || saved.ContainsKey(vessel) || !IsFragment(vessel, current, target)) continue;
                Entry entry = Inspect(vessel);
                if (!IsAllowed(entry)) continue;
                entry.Original = vessel.vesselRanges;
                saved.Add(vessel, entry);
                Shorten(entry);
            }
        }

        public override void Restore()
        {
            RestoreRanges();
            active = false;
        }

        // Applies changed options in place. Handing the normal distances back first
        // would make the game load every piece again just to unload it at once.
        private void Refresh()
        {
            foreach (Entry entry in saved.Values)
                if (entry.Vessel != null) Shorten(entry);
            nextScan = 0f;
        }

        private void RestoreRanges()
        {
            foreach (Entry entry in saved.Values)
                if (entry.Vessel != null) entry.Vessel.vesselRanges = entry.Original;
            saved.Clear();
        }

        private bool IsFragment(Vessel vessel, Vessel current, Vessel target)
        {
            if (vessel == current || vessel == target) return false;
            if (vessel.vesselType != VesselType.Debris && !separated.Contains(vessel)) return false;
            // The game kills the crew of a vessel it destroys on rails.
            return !vessel.isEVA && vessel.GetCrewCount() == 0;
        }

        // The window boxes. With its box unticked, crew-capable debris still goes one state later.
        private bool IsAllowed(Entry entry)
        {
            if (entry.CrewCapable && (keepCrewCapable || Level <= Mathf.Min(fromState, Governor.Emergency - 1))) return false;
            if (entry.Command && keepCommand) return false;
            return !(entry.SpaceObject && keepSpaceObjects);
        }

        private static Entry Inspect(Vessel vessel)
        {
            var entry = new Entry { Vessel = vessel };
            List<Part> parts = vessel.parts;
            for (int i = 0; i < parts.Count; i++)
            {
                Part part = parts[i];
                if (part == null) continue;
                if (part.CrewCapacity > 0) entry.CrewCapable = true;
                if (part.FindModuleImplementing<ModuleCommand>() != null) entry.Command = true;
                if (part.FindModuleImplementing<ModuleAsteroid>() != null || part.FindModuleImplementing<ModuleComet>() != null)
                    entry.SpaceObject = true;
            }
            return entry;
        }

        // Load stays below unload, so a vessel on the edge is not swapped in and out.
        private void Shorten(Entry entry)
        {
            var ranges = new VesselRanges(entry.Original);
            float load = unloadDistance * LoadRatio;
            Shorten(ranges.prelaunch, load);
            Shorten(ranges.landed, load);
            Shorten(ranges.splashed, load);
            Shorten(ranges.flying, load);
            Shorten(ranges.subOrbital, load);
            Shorten(ranges.orbit, load);
            Shorten(ranges.escaping, load);
            entry.Vessel.vesselRanges = ranges;
        }

        private void Shorten(VesselRanges.Situation situation, float load)
        {
            if (situation.unload > unloadDistance) situation.unload = unloadDistance;
            if (situation.load > load) situation.load = load;
        }

        private static Vessel TargetVessel()
        {
            ITargetable target = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            return target != null ? target.GetVessel() : null;
        }
    }
}
