using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace FPSThrottle
{
    // Cuts the cost of MAS (AvionicsSystems) screens. Their "textmethod" texts run
    // on every physics step for every page of every screen, shown or not, and each
    // screen owns a camera that renders even in external view.
    internal sealed class MasLever : Lever
    {
        private static FieldInfo pageField;
        private static FieldInfo meshField;
        private static FieldInfo cameraField;
        private static bool patched;
        private static bool failedOnce;

        // Read by the Harmony prefix on every text update.
        private static bool active;
        private static bool pauseOutsideIva = true;
        private static bool skipInactivePages = true;
        private static int stepsPerUpdate = 1;
        private const int OutsideCheckSteps = 50;

        private static readonly List<MonoBehaviour> monitors = new List<MonoBehaviour>();
        private static readonly List<Camera> monitorCameras = new List<Camera>();
        private static bool monitorsDirty;

        private readonly float[] textHz = new float[Levels];
        private bool camerasOffOutsideIva = true;
        private bool camerasWanted = true;

        public override string Id => "masScreens";
        public override string Title => "MAS screens";
        public override bool Available => patched;
        public override string UnavailableReason => "MAS not installed";
        public override string Status => monitors.Count + " mon";

        // Patches are applied once and never removed: Harmony keeps every generated
        // method for good, so unpatching would only leak more. The prefix lets
        // everything through while the lever is released.
        public static void Patch()
        {
            if (patched) return;
            try
            {
                Type page = AccessTools.TypeByName("AvionicsSystems.MASPageText");
                Type monitor = AccessTools.TypeByName("AvionicsSystems.MASMonitor");
                if (page == null || monitor == null) return;

                meshField = AccessTools.Field(page, "meshObject");
                cameraField = AccessTools.Field(monitor, "screenCamera");

                var harmony = new Harmony("rjoande.fpsthrottle.mas");
                var prefix = new HarmonyMethod(typeof(MasLever).GetMethod(nameof(TextUpdatePrefix), BindingFlags.Static | BindingFlags.NonPublic));
                int coroutines = 0;
                foreach (Type nested in page.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
                {
                    if (!nested.Name.StartsWith("<TextMethodUpdate>", StringComparison.Ordinal)) continue;
                    MethodInfo moveNext = nested.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (moveNext == null) continue;
                    pageField = AccessTools.Field(nested, "<>4__this");
                    harmony.Patch(moveNext, prefix: prefix);
                    coroutines++;
                }

                MethodInfo start = monitor.GetMethod("Start", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (start != null && cameraField != null)
                {
                    var postfix = new HarmonyMethod(typeof(MasLever).GetMethod(nameof(MonitorStarted), BindingFlags.Static | BindingFlags.NonPublic));
                    harmony.Patch(start, postfix: postfix);
                }

                patched = coroutines > 0 && pageField != null && meshField != null;
                Debug.Log("[FPSThrottle] MAS: " + coroutines + " text coroutine(s) patched, screen cameras "
                    + (start != null && cameraField != null ? "handled" : "not handled"));
            }
            catch (Exception e)
            {
                Debug.LogError("[FPSThrottle] MAS patch: " + e);
            }
        }

        public override void Configure(ConfigNode node)
        {
            pauseOutsideIva = true;
            skipInactivePages = true;
            camerasOffOutsideIva = true;
            if (node != null)
            {
                node.TryGetValue("pauseOutsideIVA", ref pauseOutsideIva);
                node.TryGetValue("skipInactivePages", ref skipInactivePages);
                node.TryGetValue("camerasOffOutsideIVA", ref camerasOffOutsideIva);
            }
            ReadLevels(node, "textHz", textHz, 10f);
            SetRate(Level);
        }

        protected override void OnLevel(int level)
        {
            active = level > 0;
            SetRate(level);
            monitorsDirty = true;
            if (level == 0 && cameraField != null)
            {
                // Nothing ticks the lever once released, so give the cameras back now.
                ApplyCameras(true);
                camerasWanted = true;
            }
        }

        public override void Tick(float now)
        {
            if (monitors.Count == 0 || cameraField == null) return;
            bool wanted = Level == 0 || !camerasOffOutsideIva || InIva();
            if (wanted == camerasWanted && !monitorsDirty) return;
            camerasWanted = wanted;
            ApplyCameras(wanted);
        }

        // The screen list is kept: entries of a finished scene drop out by themselves
        // once their objects are destroyed.
        public override void Restore()
        {
            active = false;
            if (cameraField != null) ApplyCameras(true);
            camerasWanted = true;
        }

        private void SetRate(int level)
        {
            float hz = textHz[level];
            float step = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
            stepsPerUpdate = hz > 0f ? Mathf.Max(1, Mathf.RoundToInt(1f / (step * hz))) : 1;
        }

        private static void ApplyCameras(bool wanted)
        {
            bool unresolved = false;
            for (int i = monitors.Count - 1; i >= 0; i--)
            {
                MonoBehaviour monitor = monitors[i];
                if (monitor == null)
                {
                    monitors.RemoveAt(i);
                    monitorCameras.RemoveAt(i);
                    continue;
                }
                Camera camera = monitorCameras[i];
                if (camera == null)
                {
                    camera = cameraField.GetValue(monitor) as Camera;
                    if (camera == null)
                    {
                        // The screen has not created its camera yet: try again next frame.
                        unresolved = true;
                        continue;
                    }
                    monitorCameras[i] = camera;
                }
                if (camera.enabled != wanted) camera.enabled = wanted;
            }
            monitorsDirty = unresolved;
        }

        private static bool InIva()
        {
            CameraManager manager = CameraManager.Instance;
            if (manager == null) return true;
            CameraManager.CameraMode mode = manager.currentCameraMode;
            return mode == CameraManager.CameraMode.IVA || mode == CameraManager.CameraMode.Internal;
        }

        // Skipping the body while returning true keeps the coroutine alive, so it
        // simply tries again on the next physics step.
        private static bool TextUpdatePrefix(object __instance, ref bool __result)
        {
            if (!active) return true;
            try
            {
                if (CameraManager.Instance == null) return true;
                object page;
                GameObject mesh;
                if (!InIva())
                {
                    if (!pauseOutsideIva) return true;
                    // Now and then look whether the page is gone: the coroutine only
                    // ends by itself when its body runs, so a destroyed one is let through.
                    if ((PhysicsStep() + Offset(__instance)) % OutsideCheckSteps == 0)
                    {
                        page = pageField.GetValue(__instance);
                        if (page == null) return true;
                        mesh = meshField.GetValue(page) as GameObject;
                        if (mesh == null) return true;
                    }
                    __result = true;
                    return false;
                }
                page = pageField.GetValue(__instance);
                if (page == null) return true;
                mesh = meshField.GetValue(page) as GameObject;
                if (mesh == null) return true;
                if (skipInactivePages && !mesh.activeInHierarchy)
                {
                    __result = true;
                    return false;
                }
                if (stepsPerUpdate > 1)
                {
                    // Spread the texts over the steps so they do not all update together.
                    if ((PhysicsStep() + Offset(__instance)) % stepsPerUpdate != 0)
                    {
                        __result = true;
                        return false;
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                if (!failedOnce)
                {
                    failedOnce = true;
                    Debug.LogError("[FPSThrottle] MAS prefix: " + e);
                }
                return true;
            }
        }

        private static int PhysicsStep()
        {
            return (int)(Time.fixedTime / Time.fixedDeltaTime + 0.5f);
        }

        // Differs per coroutine, so their turns are spread over the steps.
        private static int Offset(object instance)
        {
            return (RuntimeHelpers.GetHashCode(instance) >> 4) & 0xffffff;
        }

        private static void MonitorStarted(MonoBehaviour __instance)
        {
            if (__instance == null || monitors.Contains(__instance)) return;
            monitors.Add(__instance);
            monitorCameras.Add(null);
            monitorsDirty = true;
        }
    }
}
