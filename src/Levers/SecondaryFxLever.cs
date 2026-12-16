using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FPSThrottle
{
    // Keeps Firefly's re-entry effects on the active vessel only. Every other loaded
    // vessel would get its own depth camera, command buffer and particles.
    internal sealed class SecondaryFxLever : Lever
    {
        private const float SweepInterval = 2f;
        private const string CameraPrefix = "AtmoFxCamera";

        private static Type moduleType;
        private static FieldInfo loadedField;
        private static MethodInfo removeMethod;
        private static bool found;
        private static bool patched;
        private static bool failedOnce;

        // Read by the Harmony prefix whenever Firefly wants to create effects.
        private static bool active;

        private static readonly object[] removeArgs = { false };

        private int fromState = Governor.Alert;
        private float nextSweep;
        private Vessel lastActive;
        private int suppressed;

        public override string Id => "secondaryFx";
        public override string Title => "Secondary effects";
        public override bool Available => patched;
        public override string UnavailableReason => found ? "Firefly version not supported" : "Firefly not installed";
        public override string Status => active ? "fx off on " + suppressed : "standby below " + StateLabel(fromState);

        // Applied once and never removed, like every patch of this mod.
        public static void Patch()
        {
            if (patched) return;
            try
            {
                moduleType = AccessTools.TypeByName("Firefly.AtmoFxModule");
                if (moduleType == null) return;
                found = true;

                loadedField = AccessTools.Field(moduleType, "isLoaded");
                removeMethod = moduleType.GetMethod("RemoveVesselFx", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(bool) }, null);
                MethodInfo create = moduleType.GetMethod("CreateVesselFx", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                if (loadedField == null || loadedField.FieldType != typeof(bool) || removeMethod == null || create == null
                    || !typeof(VesselModule).IsAssignableFrom(moduleType))
                {
                    Debug.LogWarning("[FPSThrottle] Firefly: expected members not found, lever 'secondaryFx' unavailable");
                    return;
                }

                var harmony = new Harmony("rjoande.fpsthrottle.firefly");
                var prefix = new HarmonyMethod(typeof(SecondaryFxLever).GetMethod(nameof(CreatePrefix), BindingFlags.Static | BindingFlags.NonPublic));
                harmony.Patch(create, prefix: prefix);
                patched = true;
                Debug.Log("[FPSThrottle] Firefly: effect creation patched");
            }
            catch (Exception e)
            {
                Debug.LogError("[FPSThrottle] Firefly patch: " + e);
            }
        }

        // Cameras Firefly currently has alive, for the snapshot line.
        public static int CountFxCameras()
        {
            if (!found) return 0;
            int count = 0;
            Camera[] cameras = Camera.allCameras;
            for (int i = 0; i < cameras.Length; i++)
                if (cameras[i] != null && cameras[i].name.StartsWith(CameraPrefix, StringComparison.Ordinal)) count++;
            return count;
        }

        public override void Configure(ConfigNode node)
        {
            fromState = ReadFromState(node, Governor.Alert);
        }

        protected override void OnLevel(int level)
        {
            bool wanted = level > 0 && level >= fromState;
            if (wanted == active) return;
            active = wanted;
            suppressed = 0;
            nextSweep = 0f;
            lastActive = null;
        }

        public override void Tick(float now)
        {
            if (!active) return;
            Vessel current = FlightGlobals.ActiveVessel;
            if (now < nextSweep && current == lastActive) return;
            nextSweep = now + SweepInterval;
            lastActive = current;
            Sweep(current);
        }

        // Firefly brings the effects back by itself once the prefix lets it.
        public override void Restore()
        {
            active = false;
            suppressed = 0;
            lastActive = null;
        }

        // Removes effects that already exist on vessels other than the active one;
        // the prefix then keeps Firefly from creating them again.
        private void Sweep(Vessel current)
        {
            int count = 0;
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            for (int i = 0; i < loaded.Count; i++)
            {
                Vessel vessel = loaded[i];
                if (vessel == null || vessel == current) continue;
                count++;
                List<VesselModule> modules = vessel.vesselModules;
                if (modules == null) continue;
                for (int m = 0; m < modules.Count; m++)
                {
                    VesselModule module = modules[m];
                    if (module == null || !moduleType.IsInstanceOfType(module)) continue;
                    if ((bool)loadedField.GetValue(module)) removeMethod.Invoke(module, removeArgs);
                    break;
                }
            }
            suppressed = count;
        }

        private static bool CreatePrefix(VesselModule __instance)
        {
            if (!active) return true;
            try
            {
                Vessel vessel = __instance.Vessel;
                return vessel == null || vessel == FlightGlobals.ActiveVessel;
            }
            catch (Exception e)
            {
                if (!failedOnce)
                {
                    failedOnce = true;
                    Debug.LogError("[FPSThrottle] Firefly prefix: " + e);
                }
                return true;
            }
        }
    }
}
