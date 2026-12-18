using System;
using System.Collections;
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

        // Firefly's effect data per vessel; null when this version names it differently.
        private static FieldInfo fxField;
        private static FieldInfo fxCameraField;
        private static FieldInfo fxTextureField;
        private static FieldInfo fxMaterialField;
        private static FieldInfo fxParticlesField;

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
        private readonly List<Camera> strayCameras = new List<Camera>();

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

                FindEffectFields();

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

        private static void FindEffectFields()
        {
            FieldInfo fx = AccessTools.Field(moduleType, "fxVessel");
            if (fx == null) return;
            fxCameraField = AccessTools.Field(fx.FieldType, "airstreamCamera");
            fxTextureField = AccessTools.Field(fx.FieldType, "airstreamTexture");
            fxMaterialField = AccessTools.Field(fx.FieldType, "material");
            fxParticlesField = AccessTools.Field(fx.FieldType, "allParticles");
            if (fxCameraField != null && fxTextureField != null && fxMaterialField != null && fxParticlesField != null) fxField = fx;
            else Debug.LogWarning("[FPSThrottle] Firefly: effect data not recognised, leftover effects are not cleaned up");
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
                VesselModule module = FireflyModule(vessel);
                if (module == null) continue;
                if ((bool)loadedField.GetValue(module)) removeMethod.Invoke(module, removeArgs);
                else RemoveLeftovers(module);
            }
            suppressed = count;
            RemoveStrayCameras();
        }

        private static VesselModule FireflyModule(Vessel vessel)
        {
            List<VesselModule> modules = vessel.vesselModules;
            if (modules == null) return null;
            for (int i = 0; i < modules.Count; i++)
                if (modules[i] != null && moduleType.IsInstanceOfType(modules[i])) return modules[i];
            return null;
        }

        // When a vessel loses a part Firefly drops only the envelopes, meaning to
        // rebuild them at once. The prefix stops that, and its own removal skips a
        // vessel in this state, so finish the job here. A vessel without effect data
        // is built from scratch when it gets its effects back.
        private static void RemoveLeftovers(VesselModule module)
        {
            if (fxField == null) return;
            object fx = fxField.GetValue(module);
            if (fx == null) return;
            if (fxParticlesField.GetValue(fx) is IDictionary particles)
            {
                foreach (object particle in particles.Values)
                {
                    var system = AccessTools.Field(particle.GetType(), "system")?.GetValue(particle) as Component;
                    if (system != null) UnityEngine.Object.Destroy(system.gameObject);
                }
            }
            var material = fxMaterialField.GetValue(fx) as Material;
            if (material != null) UnityEngine.Object.Destroy(material);
            var camera = fxCameraField.GetValue(fx) as Camera;
            if (camera != null) UnityEngine.Object.Destroy(camera.gameObject);
            var texture = fxTextureField.GetValue(fx) as RenderTexture;
            if (texture != null) UnityEngine.Object.Destroy(texture);
            fxField.SetValue(module, null);
        }

        // A vessel destroyed in that same state leaves its camera behind, rendering
        // for nobody. A camera that no existing vessel refers to is one of those.
        private void RemoveStrayCameras()
        {
            if (fxField == null) return;
            strayCameras.Clear();
            Camera[] cameras = Camera.allCameras;
            for (int i = 0; i < cameras.Length; i++)
                if (cameras[i] != null && cameras[i].name.StartsWith(CameraPrefix, StringComparison.Ordinal)) strayCameras.Add(cameras[i]);

            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; i < vessels.Count && strayCameras.Count > 0; i++)
            {
                if (vessels[i] == null) continue;
                VesselModule module = FireflyModule(vessels[i]);
                object fx = module != null ? fxField.GetValue(module) : null;
                if (fx != null) strayCameras.Remove(fxCameraField.GetValue(fx) as Camera);
            }

            for (int i = 0; i < strayCameras.Count; i++)
            {
                RenderTexture texture = strayCameras[i].targetTexture;
                UnityEngine.Object.Destroy(strayCameras[i].gameObject);
                if (texture != null) UnityEngine.Object.Destroy(texture);
            }
            strayCameras.Clear();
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
