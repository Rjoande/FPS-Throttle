using System.Text;
using UnityEngine;

namespace FPSThrottle
{
    // Exists only while the window is open, so a closed window costs nothing.
    internal sealed class ThrottleWindow : MonoBehaviour
    {
        private const float RefreshInterval = 0.25f;

        private static Rect rect = new Rect(120f, 120f, 430f, 10f);

        private readonly int id = "FPSThrottleWindow".GetHashCode();
        private readonly StringBuilder text = new StringBuilder(256);
        private string readings = string.Empty;
        private string[] leverLines = new string[0];
        private float nextRefresh;
        private GUIStyle greyLabel;
        private Lever optionsOf;

        private void Update()
        {
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + RefreshInterval;
            Refresh();
        }

        // Texts are rebuilt four times a second instead of on every GUI event.
        private void Refresh()
        {
            text.Length = 0;
            if (!Settings.Enabled)
            {
                text.Append("Switched off: nothing is measured or changed.");
            }
            else
            {
                text.Append("State: ").Append(Governor.Suspended ? "PAUSED (" + Governor.StateName + ")" : Governor.StateName);
                text.Append("    Target: ").Append(Governor.TargetFps.ToString("F0")).Append(" FPS");
                if (Governor.NearBase) text.Append(" (near base)");
                if (Governor.CeilingFps > 0f) text.Append("    Cap: ").Append(Governor.CeilingFps.ToString("F0"));
                text.Append('\n');
                float frame = Monitor.FrameMs;
                text.Append("Frame ").Append(frame.ToString("F1")).Append(" ms (");
                text.Append(frame > 0f ? (1000f / frame).ToString("F0") : "-").Append(" FPS)");
                text.Append("    Work ").Append(Monitor.WorkMs(Settings.WorkTimeSource).ToString("F1")).Append(" ms");
                text.Append("    Steps ").Append(Monitor.Steps.ToString("F2")).Append('\n');
                text.Append("Physics step ").Append(Monitor.StepMs.ToString("F1")).Append(" ms");
                text.Append("    Rest of frame ").Append(Mathf.Max(0f, Monitor.WorkMs(Settings.WorkTimeSource) - Monitor.FixedMs).ToString("F1")).Append(" ms\n");
                text.Append("Work to end of frame ").Append(Monitor.EofWorkMs.ToString("F1"));
                text.Append(" ms, to last camera ").Append(Monitor.CameraWorkMs.ToString("F1")).Append(" ms\n");
                float gain = Governor.CurrentGainMs;
                text.Append("Gain of this state ").Append(gain < 0f ? "n/a" : gain.ToString("F1") + " ms");
                text.Append("    Own cost ").Append(Monitor.OwnMs.ToString("F3")).Append(" ms");
            }
            readings = text.ToString();

            if (leverLines.Length != Levers.All.Count) leverLines = new string[Levers.All.Count];
            for (int i = 0; i < Levers.All.Count; i++)
            {
                Lever lever = Levers.All[i];
                text.Length = 0;
                text.Append(lever.Title);
                if (!lever.Available) text.Append("  -  ").Append(lever.UnavailableReason);
                else if (lever.Failed) text.Append("  -  failed, off until restart");
                else text.Append("    level ").Append(lever.Level).Append("    ").Append(lever.Status);
                leverLines[i] = text.ToString();
            }
        }

        private void OnGUI()
        {
            GUI.skin = HighLogic.Skin;
            if (greyLabel == null)
            {
                greyLabel = new GUIStyle(GUI.skin.label);
                greyLabel.normal.textColor = Color.grey;
            }
            rect = GUILayout.Window(id, rect, Draw, "FPS Throttle");
        }

        private void Draw(int windowId)
        {
            FPSThrottleCore core = FPSThrottleCore.Instance;

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Settings.Enabled ? "ON" : "OFF", GUILayout.Width(60f)))
            {
                core.SetEnabled(!Settings.Enabled);
                nextRefresh = 0f;
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close", GUILayout.Width(60f))) core.CloseWindow();
            GUILayout.EndHorizontal();

            GUILayout.Label(readings);

            for (int i = 0; i < Levers.All.Count && i < leverLines.Length; i++)
            {
                Lever lever = Levers.All[i];
                if (!lever.Available || lever.Failed)
                {
                    GUILayout.Label(leverLines[i], greyLabel);
                    continue;
                }
                GUILayout.BeginHorizontal();
                bool wanted = GUILayout.Toggle(lever.Enabled, leverLines[i]);
                if (lever.HasOptions)
                {
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Options", GUILayout.Width(70f)))
                    {
                        optionsOf = optionsOf == lever ? null : lever;
                        rect.height = 10f;
                    }
                }
                GUILayout.EndHorizontal();
                if (wanted != lever.Enabled)
                {
                    lever.Enabled = wanted;
                    core.Reapply();
                    nextRefresh = 0f;
                }
                if (optionsOf == lever) lever.DrawOptions();
            }

            // Buttons instead of text fields: number keys fire action groups in flight.
            Settings.TargetFps = Adjust("Target FPS", Settings.TargetFps, 5f, 15f, 240f);
            Settings.TargetFpsNearBase = Adjust("Near a base", Settings.TargetFpsNearBase, 5f, 15f, 240f);
            Settings.AlertMargin = Adjust("Alert margin", Settings.AlertMargin, 1f, 0f, 30f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Save")) Settings.Save();
            if (GUILayout.Button("Reset to defaults"))
            {
                core.ReloadSettings();
                nextRefresh = 0f;
            }
            if (GUILayout.Button("Log snapshot")) core.LogSnapshot();
            GUILayout.EndHorizontal();

            GUI.DragWindow();
        }

        internal static float Adjust(string label, float value, float step, float min, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(120f));
            if (GUILayout.Button("-", GUILayout.Width(30f))) value = Mathf.Max(min, value - step);
            GUILayout.Label(value.ToString("F0"), GUILayout.Width(50f));
            if (GUILayout.Button("+", GUILayout.Width(30f))) value = Mathf.Min(max, value + step);
            GUILayout.EndHorizontal();
            return value;
        }
    }
}
