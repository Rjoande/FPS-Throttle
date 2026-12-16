using UnityEngine;

namespace FPSThrottle
{
    // Moves between Rest, Alert, Limit and Emergency (1-4) from the measured work
    // time, one step at a time, remembering what each step gained so that a step
    // is only undone when the frame is expected to stay within budget afterwards.
    internal static class Governor
    {
        public const int Rest = 1;
        public const int Alert = 2;
        public const int Limit = 3;
        public const int Emergency = 4;

        private const float ReturnWindow = 10f;
        private const float BackoffForget = 120f;
        private const float BackoffMax = 600f;

        // A frame this close to the frame rate cap counts as sitting on it.
        private const float CeilingTolerance = 0.97f;

        private static readonly float[] gain = new float[Lever.Levels];
        private static readonly bool[] gainKnown = new bool[Lever.Levels];

        private static float belowSince = -1f;
        private static float aboveSince = -1f;
        private static float settleUntil;
        private static float releaseBlockedUntil;
        private static float lastStepDownAt = float.NegativeInfinity;
        private static float backoff;
        private static float workBefore;
        private static bool measuring;
        private static bool releaseOnTrial;

        // Frame rate the game cannot exceed (vSync or frame limiter), 0 when none.
        public static float CeilingFps { get; private set; }

        public static int State { get; private set; } = Rest;
        public static bool NearBase;
        public static bool Suspended;
        public static float TargetFps { get; private set; } = 60f;
        public static float DecisionMs { get; private set; }

        public static string StateName
        {
            get
            {
                switch (State)
                {
                    case Rest: return "REST";
                    case Alert: return "ALERT";
                    case Limit: return "LIMIT";
                    default: return "EMERGENCY";
                }
            }
        }

        // Gain measured when the current state was entered, or -1 when unknown.
        public static float CurrentGainMs => gainKnown[State] ? gain[State] : -1f;

        public static void Reset()
        {
            State = Rest;
            belowSince = aboveSince = -1f;
            settleUntil = 0f;
            releaseBlockedUntil = 0f;
            lastStepDownAt = float.NegativeInfinity;
            backoff = Settings.ReleaseBackoff;
            measuring = false;
            releaseOnTrial = false;
            DecisionMs = 0f;
            for (int i = 0; i < Lever.Levels; i++) gainKnown[i] = false;
        }

        public static void Tick(float now)
        {
            TargetFps = NearBase ? Settings.TargetFpsNearBase : Settings.TargetFps;
            CeilingFps = ReadCeiling();

            if (Suspended)
            {
                // Readings taken while paused or loading say nothing about the scene.
                belowSince = aboveSince = -1f;
                measuring = false;
                return;
            }

            float work = Monitor.Median(Settings.WorkTimeSource, 2000f);
            if (work <= 0f) return;
            DecisionMs = work;

            if (now < settleUntil) return;
            if (measuring)
            {
                gain[State] = Mathf.Max(0f, workBefore - work);
                gainKnown[State] = true;
                measuring = false;
            }
            // A release that held this long was right: forget the earlier failures.
            if (releaseOnTrial && now - lastStepDownAt > BackoffForget)
            {
                releaseOnTrial = false;
                backoff = Settings.ReleaseBackoff;
            }

            int wanted = Classify(work);
            if (wanted > State)
            {
                aboveSince = -1f;
                if (belowSince < 0f) belowSince = now;
                if (now - belowSince >= Settings.EscalateAfter) StepUp(now, work);
                return;
            }
            belowSince = -1f;

            if (State == Rest) return;
            // On the cap the frame cannot get any shorter, so the spare time is
            // unknown and the stored gain says nothing: release on trial and let
            // the backoff hold the next attempt if the frame rate drops again.
            bool mayRelease = wanted < State && OnCeiling(work);
            if (!mayRelease)
            {
                float expected = work + (gainKnown[State] ? gain[State] : 0f);
                mayRelease = Classify(expected) < State;
            }
            if (mayRelease && now >= releaseBlockedUntil)
            {
                if (aboveSince < 0f) aboveSince = now;
                if (now - aboveSince >= Settings.ReleaseAfter) StepDown(now);
            }
            else
            {
                aboveSince = -1f;
            }
        }

        private static int Classify(float workMs)
        {
            float fps = 1000f / workMs;
            if (fps < TargetFps * Settings.EmergencyRatio) return Emergency;

            // With a cap at or below the target the thresholds above it can never
            // be met: a frame sitting on the cap is as good as it gets.
            float limitFps = TargetFps;
            float alertFps = TargetFps + Settings.AlertMargin;
            if (CeilingFps > 0f)
            {
                float reachable = CeilingFps * CeilingTolerance;
                if (limitFps > reachable) limitFps = reachable;
                if (alertFps > reachable) alertFps = reachable;
            }
            if (fps < limitFps) return Limit;
            if (fps < alertFps) return Alert;
            return Rest;
        }

        private static bool OnCeiling(float workMs)
        {
            return CeilingFps > 0f && 1000f / workMs >= CeilingFps * CeilingTolerance;
        }

        private static float ReadCeiling()
        {
            int vSync = QualitySettings.vSyncCount;
            if (vSync > 0)
            {
                int refresh = Screen.currentResolution.refreshRate;
                return refresh > 0 ? (float)refresh / vSync : 0f;
            }
            int limit = Application.targetFrameRate;
            return limit > 0 ? limit : 0f;
        }

        private static void StepUp(float now, float work)
        {
            // Coming straight back after a release means the release was wrong:
            // hold the next one for longer each time.
            if (now - lastStepDownAt < ReturnWindow)
            {
                releaseOnTrial = false;
                releaseBlockedUntil = now + backoff;
                backoff = Mathf.Min(backoff * 2f, BackoffMax);
            }
            workBefore = work;
            measuring = true;
            belowSince = -1f;
            Change(State + 1, now);
        }

        private static void StepDown(float now)
        {
            lastStepDownAt = now;
            releaseOnTrial = true;
            measuring = false;
            aboveSince = -1f;
            Change(State - 1, now);
        }

        private static void Change(int state, float now)
        {
            State = state;
            settleUntil = now + Settings.SettleTime;
            Levers.Apply(state);
            if (Settings.Log)
                Debug.Log("[FPSThrottle] state " + StateName + " at " + DecisionMs.ToString("F1") + " ms, target " + TargetFps.ToString("F0") + " FPS");
        }
    }
}
