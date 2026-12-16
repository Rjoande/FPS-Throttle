using System;
using System.Collections.Generic;
using UnityEngine;

namespace FPSThrottle
{
    // One optimisation the governor can tighten or relax. Level 0 means fully
    // released; levels 1-4 follow the governor states Rest, Alert, Limit, Emergency.
    internal abstract class Lever
    {
        public const int Levels = 5;

        public bool Enabled = true;
        public bool Failed;
        public int Level { get; private set; }

        public abstract string Id { get; }
        public abstract string Title { get; }
        public virtual bool Available => true;
        public virtual string UnavailableReason => null;
        public virtual string Status => string.Empty;
        public virtual bool HasOptions => false;

        // Extra controls shown in the window under the lever, when HasOptions.
        public virtual void DrawOptions() { }

        // Window choices of the lever, kept in the user file next to its switch.
        public virtual void SaveUser(ConfigNode user) { }
        public virtual void LoadUser(ConfigNode user) { }

        // node is the lever's LEVER config node, or null when the config has none.
        public abstract void Configure(ConfigNode node);
        public virtual void Tick(float now) { }
        protected abstract void OnLevel(int level);

        // Undoes everything the lever did; called at level 0 and when the scene ends.
        public abstract void Restore();

        public void SetLevel(int level)
        {
            if (level == Level) return;
            Level = level;
            OnLevel(level);
        }

        public void ForgetLevel()
        {
            Level = 0;
        }

        // Fills values[1..4] from the LEVEL sub-nodes; a state without a node
        // inherits the one below it, and Rest falls back to the built-in default.
        protected static void ReadLevels(ConfigNode node, string key, float[] values, float fallback)
        {
            bool[] set = new bool[Levels];
            if (node != null)
            {
                ConfigNode[] levels = node.GetNodes("LEVEL");
                for (int i = 0; i < levels.Length; i++)
                {
                    int index = StateIndex(levels[i].GetValue("state"));
                    float value = 0f;
                    if (index > 0 && levels[i].TryGetValue(key, ref value))
                    {
                        values[index] = value;
                        set[index] = true;
                    }
                }
            }
            if (!set[1]) values[1] = fallback;
            for (int i = 2; i < Levels; i++)
                if (!set[i]) values[i] = values[i - 1];
            values[0] = values[1];
        }

        // For on/off levers: the governor state from which the lever is engaged.
        protected static int ReadFromState(ConfigNode node, int fallback)
        {
            if (node == null || !node.HasValue("fromState")) return fallback;
            int index = StateIndex(node.GetValue("fromState"));
            return index > 0 ? index : fallback;
        }

        protected static string StateLabel(int state)
        {
            switch (state)
            {
                case 1: return "REST";
                case 2: return "ALERT";
                case 3: return "LIMIT";
                default: return "EMERGENCY";
            }
        }

        private static int StateIndex(string state)
        {
            if (string.IsNullOrEmpty(state)) return 0;
            switch (state.Trim().ToLowerInvariant())
            {
                case "rest": return 1;
                case "alert": return 2;
                case "limit": return 3;
                case "emergency": return 4;
                default:
                    Debug.LogWarning("[FPSThrottle] state '" + state + "' not recognised");
                    return 0;
            }
        }
    }

    internal static class Levers
    {
        public static readonly List<Lever> All = new List<Lever>();

        // state 0 releases every lever.
        public static void Apply(int state)
        {
            for (int i = 0; i < All.Count; i++)
            {
                Lever lever = All[i];
                int level = lever.Enabled && lever.Available && !lever.Failed ? state : 0;
                try
                {
                    lever.SetLevel(level);
                }
                catch (Exception e)
                {
                    Fail(lever, e);
                }
            }
        }

        public static void Tick(float now)
        {
            for (int i = 0; i < All.Count; i++)
            {
                Lever lever = All[i];
                if (lever.Failed) continue;
                try
                {
                    lever.Tick(now);
                }
                catch (Exception e)
                {
                    Fail(lever, e);
                }
            }
        }

        public static void RestoreAll()
        {
            for (int i = 0; i < All.Count; i++)
            {
                Lever lever = All[i];
                try
                {
                    lever.Restore();
                }
                catch (Exception e)
                {
                    Debug.LogError("[FPSThrottle] " + lever.Id + " restore: " + e);
                }
                lever.ForgetLevel();
            }
        }

        // A lever that throws is undone and left off until the game restarts.
        private static void Fail(Lever lever, Exception e)
        {
            lever.Failed = true;
            Debug.LogError("[FPSThrottle] lever " + lever.Id + " disabled for this session: " + e);
            try { lever.Restore(); }
            catch (Exception) { }
            lever.ForgetLevel();
        }
    }
}
