using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace FPSThrottle
{
    // Shipped defaults come from the FPSTHROTTLE node (ModuleManager can patch it);
    // choices made in the window are kept in PluginData and win over the defaults.
    internal static class Settings
    {
        private const string UserNode = "FPSTHROTTLE_USER";

        public static bool Enabled = true;
        public static float TargetFps = 60f;
        public static float TargetFpsNearBase = 40f;
        public static float NearBaseDistance = 10000f;
        public static float AlertMargin = 5f;
        public static float EmergencyRatio = 0.5f;
        public static float EscalateAfter = 1f;
        public static float SettleTime = 2f;
        public static float ReleaseAfter = 5f;
        public static float ReleaseBackoff = 60f;
        public static WorkSource WorkTimeSource = WorkSource.EndOfFrame;
        public static KeyCode ToggleKey = KeyCode.None;
        public static bool Log;

        private static string UserPath =>
            Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "FPSThrottle", "PluginData", "settings.cfg");

        public static void Load()
        {
            SetBuiltIns();
            try
            {
                ConfigNode[] nodes = GameDatabase.Instance.GetConfigNodes("FPSTHROTTLE");
                ConfigNode root = nodes != null && nodes.Length > 0 ? nodes[0] : null;
                if (root == null)
                    Debug.LogWarning("[FPSThrottle] FPSTHROTTLE node not found, using built-in defaults");
                else
                    ReadGlobals(root);

                for (int i = 0; i < Levers.All.Count; i++)
                {
                    Lever lever = Levers.All[i];
                    ConfigNode node = FindLever(root, lever.Id);
                    lever.Enabled = true;
                    if (node != null) node.TryGetValue("enabled", ref lever.Enabled);
                    lever.Configure(node);
                }

                if (File.Exists(UserPath))
                {
                    ConfigNode file = ConfigNode.Load(UserPath);
                    ConfigNode user = file != null ? file.GetNode(UserNode) : null;
                    if (user != null)
                    {
                        user.TryGetValue("enabled", ref Enabled);
                        user.TryGetValue("targetFps", ref TargetFps);
                        user.TryGetValue("targetFpsNearBase", ref TargetFpsNearBase);
                        user.TryGetValue("alertMargin", ref AlertMargin);
                        for (int i = 0; i < Levers.All.Count; i++)
                        {
                            user.TryGetValue("lever_" + Levers.All[i].Id, ref Levers.All[i].Enabled);
                            Levers.All[i].LoadUser(user);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[FPSThrottle] Settings.Load: " + e);
            }
            Clamp();
        }

        private static void SetBuiltIns()
        {
            Enabled = true;
            TargetFps = 60f;
            TargetFpsNearBase = 40f;
            NearBaseDistance = 10000f;
            AlertMargin = 5f;
            EmergencyRatio = 0.5f;
            EscalateAfter = 1f;
            SettleTime = 2f;
            ReleaseAfter = 5f;
            ReleaseBackoff = 60f;
            WorkTimeSource = WorkSource.EndOfFrame;
            ToggleKey = KeyCode.None;
            Log = false;
        }

        public static void Save()
        {
            try
            {
                var file = new ConfigNode();
                ConfigNode user = file.AddNode(UserNode);
                user.AddValue("enabled", Enabled);
                user.AddValue("targetFps", TargetFps.ToString(CultureInfo.InvariantCulture));
                user.AddValue("targetFpsNearBase", TargetFpsNearBase.ToString(CultureInfo.InvariantCulture));
                user.AddValue("alertMargin", AlertMargin.ToString(CultureInfo.InvariantCulture));
                for (int i = 0; i < Levers.All.Count; i++)
                {
                    user.AddValue("lever_" + Levers.All[i].Id, Levers.All[i].Enabled);
                    Levers.All[i].SaveUser(user);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(UserPath));
                file.Save(UserPath);
            }
            catch (Exception e)
            {
                Debug.LogError("[FPSThrottle] Settings.Save: " + e);
            }
        }

        // Writes an empty user file, so only the shipped defaults remain, and reloads.
        public static void ResetToDefaults()
        {
            try
            {
                if (File.Exists(UserPath))
                {
                    var file = new ConfigNode();
                    file.AddNode(UserNode);
                    file.Save(UserPath);
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[FPSThrottle] Settings.ResetToDefaults: " + e);
            }
            Load();
        }

        public static void Clamp()
        {
            TargetFps = Limit("targetFps", TargetFps, 15f, 240f);
            TargetFpsNearBase = Limit("targetFpsNearBase", TargetFpsNearBase, 15f, 240f);
            NearBaseDistance = Limit("nearBaseDistance", NearBaseDistance, 0f, 100000f);
            AlertMargin = Limit("alertMargin", AlertMargin, 0f, 30f);
            EmergencyRatio = Limit("emergencyRatio", EmergencyRatio, 0.1f, 0.9f);
            EscalateAfter = Limit("escalateAfter", EscalateAfter, 0.25f, 30f);
            SettleTime = Limit("settleTime", SettleTime, 0.5f, 30f);
            ReleaseAfter = Limit("releaseAfter", ReleaseAfter, 1f, 120f);
            ReleaseBackoff = Limit("releaseBackoff", ReleaseBackoff, 5f, 600f);
        }

        private static void ReadGlobals(ConfigNode root)
        {
            root.TryGetValue("enabled", ref Enabled);
            root.TryGetValue("targetFps", ref TargetFps);
            root.TryGetValue("targetFpsNearBase", ref TargetFpsNearBase);
            root.TryGetValue("nearBaseDistance", ref NearBaseDistance);
            root.TryGetValue("alertMargin", ref AlertMargin);
            root.TryGetValue("emergencyRatio", ref EmergencyRatio);
            root.TryGetValue("escalateAfter", ref EscalateAfter);
            root.TryGetValue("settleTime", ref SettleTime);
            root.TryGetValue("releaseAfter", ref ReleaseAfter);
            root.TryGetValue("releaseBackoff", ref ReleaseBackoff);
            root.TryGetValue("log", ref Log);

            string source = root.GetValue("workTimeSource");
            if (!string.IsNullOrEmpty(source))
            {
                if (Enum.TryParse(source.Trim(), true, out WorkSource parsed)) WorkTimeSource = parsed;
                else Debug.LogWarning("[FPSThrottle] workTimeSource '" + source + "' not recognised");
            }

            string key = root.GetValue("toggleKey");
            ToggleKey = KeyCode.None;
            if (!string.IsNullOrEmpty(key) && key.Trim().Length > 0)
            {
                if (Enum.TryParse(key.Trim(), true, out KeyCode parsed)) ToggleKey = parsed;
                else Debug.LogWarning("[FPSThrottle] toggleKey '" + key + "' not recognised");
            }
        }

        private static ConfigNode FindLever(ConfigNode root, string id)
        {
            if (root == null) return null;
            ConfigNode[] levers = root.GetNodes("LEVER");
            for (int i = 0; i < levers.Length; i++)
                if (levers[i].GetValue("name") == id) return levers[i];
            return null;
        }

        private static float Limit(string name, float value, float min, float max)
        {
            if (!float.IsNaN(value) && value >= min && value <= max) return value;
            float fixedValue = float.IsNaN(value) ? min : Mathf.Clamp(value, min, max);
            Debug.LogWarning("[FPSThrottle] " + name + " = " + value + " is out of range, using " + fixedValue);
            return fixedValue;
        }
    }
}
