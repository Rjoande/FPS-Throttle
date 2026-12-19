using System;
using System.Collections;
using System.Text;
using KSP.UI.Screens;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace FPSThrottle
{
    // Owns the life cycle: starts with the game, works only in the flight scene,
    // and undoes every lever when the scene ends or the master switch goes off.
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class FPSThrottleCore : MonoBehaviour
    {
        private const float GovernorInterval = 0.25f;
        private const float SceneStartHold = 10f;
        private const float VesselChangeHold = 2f;

        private static readonly WaitForEndOfFrame endOfFrame = new WaitForEndOfFrame();

        private FarStaticsLever farStatics;
        private DebrisLever debris;
        private Coroutine endOfFrameRoutine;
        private ApplicationLauncherButton button;
        private ThrottleWindow window;
        private bool inFlight;
        private bool settingsLoaded;
        private float sceneStart;
        private float vesselChangedAt;
        private float nextGovernor;

        internal static FPSThrottleCore Instance { get; private set; }

        private void Awake()
        {
            if (Instance != null)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            farStatics = new FarStaticsLever();
            Levers.All.Add(farStatics);
            Levers.All.Add(new MasLever());
            Levers.All.Add(new SecondaryFxLever());
            debris = new DebrisLever();
            Levers.All.Add(debris);
            MasLever.Patch();
            SecondaryFxLever.Patch();

            GameEvents.onFlightReady.Add(OnFlightReady);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
            GameEvents.onVesselChange.Add(OnVesselChange);
            GameEvents.onPartDeCoupleNewVesselComplete.Add(debris.OnSeparated);
            GameEvents.onVesselsUndocking.Add(debris.OnSeparated);
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(OnLauncherDestroyed);
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            LeaveFlight();
            GameEvents.onFlightReady.Remove(OnFlightReady);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);
            GameEvents.onVesselChange.Remove(OnVesselChange);
            GameEvents.onPartDeCoupleNewVesselComplete.Remove(debris.OnSeparated);
            GameEvents.onVesselsUndocking.Remove(debris.OnSeparated);
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(OnLauncherDestroyed);
            Instance = null;
        }

        private void OnFlightReady()
        {
            LeaveFlight();
            if (!settingsLoaded)
            {
                Settings.Load();
                settingsLoaded = true;
            }
            inFlight = true;
            sceneStart = Time.unscaledTime;
            vesselChangedAt = sceneStart;
            if (Settings.Enabled) StartWorking();
        }

        private void OnSceneLoadRequested(GameScenes scene)
        {
            LeaveFlight();
            debris.ForgetSeparated();
        }

        private void OnVesselChange(Vessel vessel)
        {
            vesselChangedAt = Time.unscaledTime;
        }

        private void LeaveFlight()
        {
            if (!inFlight) return;
            inFlight = false;
            StopWorking();
            CloseWindow();
        }

        private void StartWorking()
        {
            Monitor.Install();
            Governor.Reset();
            nextGovernor = 0f;
            if (endOfFrameRoutine == null) endOfFrameRoutine = StartCoroutine(EndOfFrameLoop());
            Levers.Apply(Governor.State);
        }

        private void StopWorking()
        {
            Levers.RestoreAll();
            Monitor.Uninstall();
            if (endOfFrameRoutine != null)
            {
                StopCoroutine(endOfFrameRoutine);
                endOfFrameRoutine = null;
            }
        }

        internal void SetEnabled(bool enabled)
        {
            if (Settings.Enabled == enabled) return;
            Settings.Enabled = enabled;
            if (!inFlight) return;
            if (enabled) StartWorking();
            else StopWorking();
        }

        // Called after a lever checkbox or a threshold changed in the window.
        internal void Reapply()
        {
            if (inFlight && Settings.Enabled) Levers.Apply(Governor.State);
        }

        internal void ReloadSettings()
        {
            bool wasEnabled = Settings.Enabled;
            Settings.ResetToDefaults();
            if (!inFlight) return;
            if (Settings.Enabled && !wasEnabled) StartWorking();
            else if (!Settings.Enabled && wasEnabled) StopWorking();
            else Reapply();
        }

        // WaitForEndOfFrame resumes after all cameras and the GUI have rendered.
        private IEnumerator EndOfFrameLoop()
        {
            while (true)
            {
                yield return endOfFrame;
                Monitor.EndOfFrame();
            }
        }

        private void Update()
        {
            if (!inFlight) return;
            if (Settings.ToggleKey != KeyCode.None && Input.GetKeyDown(Settings.ToggleKey)) ToggleWindow();
            if (!Settings.Enabled) return;

            long started = Stopwatch.GetTimestamp();
            float now = Time.unscaledTime;
            Monitor.Watch(now);
            Levers.Tick(now);
            if (now >= nextGovernor)
            {
                nextGovernor = now + GovernorInterval;
                Governor.NearBase = farStatics.NearestSite < Settings.NearBaseDistance;
                Governor.Suspended = IsSuspended(now);
                Governor.Tick(now);
            }
            Monitor.AddOwnTicks(Stopwatch.GetTimestamp() - started);
        }

        private bool IsSuspended(float now)
        {
            return !FlightGlobals.ready
                || FlightDriver.Pause
                || !Application.isFocused
                || now - sceneStart < SceneStartHold
                || now - vesselChangedAt < VesselChangeHold
                || (TimeWarp.WarpMode == TimeWarp.Modes.HIGH && TimeWarp.CurrentRate > 1.01f);
        }

        // ---------------------------------------------------------------- window

        private void AddButton()
        {
            if (button != null || ApplicationLauncher.Instance == null) return;
            button = ApplicationLauncher.Instance.AddModApplication(
                OpenWindow, CloseWindowFromButton, null, null, null, null,
                ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW,
                MakeIcon());
        }

        private void OnLauncherDestroyed()
        {
            button = null;
        }

        private void ToggleWindow()
        {
            if (window == null) OpenWindow();
            else CloseWindow();
        }

        private void OpenWindow()
        {
            if (!inFlight || window != null) return;
            window = gameObject.AddComponent<ThrottleWindow>();
            if (button != null) button.SetTrue(false);
        }

        private void CloseWindowFromButton()
        {
            if (window == null) return;
            Destroy(window);
            window = null;
        }

        internal void CloseWindow()
        {
            CloseWindowFromButton();
            if (button != null) button.SetFalse(false);
        }

        // A plain gauge drawn in code, so the mod ships no texture.
        private static Texture2D MakeIcon()
        {
            const int size = 38;
            var texture = new Texture2D(size, size, TextureFormat.ARGB32, false);
            var clear = new Color(0f, 0f, 0f, 0f);
            var rim = new Color(0.85f, 0.85f, 0.85f, 1f);
            var needle = new Color(1f, 0.6f, 0.1f, 1f);
            float centre = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - centre;
                    float dy = y - centre;
                    float radius = Mathf.Sqrt(dx * dx + dy * dy);
                    Color pixel = clear;
                    if (radius > 13.5f && radius < 16.5f && dy > -8f) pixel = rim;
                    else if (radius < 13f && dx > 0f && dy > 0f && Mathf.Abs(dx - dy) < 1.6f) pixel = needle;
                    else if (radius < 2.5f) pixel = needle;
                    texture.SetPixel(x, y, pixel);
                }
            }
            texture.Apply(false, true);
            return texture;
        }

        // ---------------------------------------------------------------- report

        // One line with every reading, so a measurement can be copied out of KSP.log.
        internal void LogSnapshot()
        {
            try
            {
                var line = new StringBuilder(320);
                Vessel vessel = FlightGlobals.ActiveVessel;
                line.Append("[FPSThrottle] snapshot");
                if (vessel != null)
                {
                    // Stock craft keep a localization key as their name: resolve it for the log.
                    string vesselName = KSP.Localization.Localizer.Format(vessel.vesselName);
                    line.Append(" | vessel '").Append(vesselName).Append("' parts ").Append(vessel.parts.Count);
                    line.Append(" loaded ").Append(FlightGlobals.VesselsLoaded.Count);
                    line.Append(" alt ").Append(vessel.altitude.ToString("F0")).Append(" m");
                }
                line.Append(" | state ").Append(Settings.Enabled ? Governor.StateName : "OFF");
                line.Append(" target ").Append(Governor.TargetFps.ToString("F0"));
                line.Append(Governor.NearBase ? " (near base)" : string.Empty);
                line.Append(" | frame ").Append(Monitor.FrameMs.ToString("F2")).Append(" ms");
                line.Append(" work(eof) ").Append(Monitor.EofWorkMs.ToString("F2"));
                line.Append(" work(cameras) ").Append(Monitor.CameraWorkMs.ToString("F2"));
                // A single stall, such as a part breaking off, shifts the averages but not the median.
                line.Append(" median(2s) frame ").Append(Monitor.Median(WorkSource.Frame, 2000f).ToString("F2"));
                line.Append(" work(eof) ").Append(Monitor.Median(WorkSource.EndOfFrame, 2000f).ToString("F2"));
                line.Append(" | steps ").Append(Monitor.Steps.ToString("F2"));
                line.Append(" step ").Append(Monitor.StepMs.ToString("F2")).Append(" ms");
                line.Append(" fixed ").Append(Monitor.FixedMs.ToString("F2")).Append(" ms");
                line.Append(" | own ").Append(Monitor.OwnMs.ToString("F3")).Append(" ms");
                line.Append(" | vSync ").Append(QualitySettings.vSyncCount);
                line.Append(" cap ").Append(Governor.CeilingFps.ToString("F0"));
                line.Append(" | fxcams ").Append(SecondaryFxLever.CountFxCameras());
                for (int i = 0; i < Levers.All.Count; i++)
                {
                    Lever lever = Levers.All[i];
                    line.Append(" | ").Append(lever.Id).Append(" L").Append(lever.Level).Append(' ').Append(lever.Status);
                }
                Debug.Log(line.ToString());
                ScreenMessages.PostScreenMessage("FPS Throttle: snapshot written to KSP.log", 3f, ScreenMessageStyle.UPPER_CENTER);
            }
            catch (Exception e)
            {
                Debug.LogError("[FPSThrottle] snapshot: " + e);
            }
        }
    }
}
