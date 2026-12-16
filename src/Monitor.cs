using System;
using UnityEngine;
using UnityEngine.LowLevel;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace FPSThrottle
{
    internal enum WorkSource { EndOfFrame, Cameras, Frame }

    // Frame timing from three PlayerLoop markers plus two "rendering is over" stamps.
    // Work time is the frame without the wait for vertical sync, which is what tells
    // how much headroom is left when the frame rate is capped.
    internal static class Monitor
    {
        private sealed class FrameMarker { }
        private sealed class FixedBeginMarker { }
        private sealed class FixedEndMarker { }

        private const int Capacity = 256;
        private static readonly double TickMs = 1000.0 / Stopwatch.Frequency;

        private static readonly float[] frameRing = new float[Capacity];
        private static readonly float[] eofRing = new float[Capacity];
        private static readonly float[] camRing = new float[Capacity];
        private static readonly float[] scratch = new float[Capacity];
        private static int head;
        private static int count;

        private static readonly PlayerLoopSystem.UpdateFunction frameFn = OnFrame;
        private static readonly PlayerLoopSystem.UpdateFunction fixedBeginFn = OnFixedBegin;
        private static readonly PlayerLoopSystem.UpdateFunction fixedEndFn = OnFixedEnd;
        private static readonly Camera.CameraCallback cameraFn = OnCameraPost;

        private static long frameStart;
        private static long eofStamp;
        private static long camStamp;
        private static long fixedBegin;
        private static long fixedTicks;
        private static int fixedSteps;
        private static long ownTicks;
        private static long frames;
        private static long watchedFrames;
        private static float watchedAt;

        public static bool Installed { get; private set; }

        // Smoothed readings for display (time constant about half a second).
        public static float FrameMs { get; private set; }
        public static float EofWorkMs { get; private set; }
        public static float CameraWorkMs { get; private set; }
        public static float FixedMs { get; private set; }
        public static float StepMs { get; private set; }
        public static float Steps { get; private set; }
        public static float OwnMs { get; private set; }

        public static float WorkMs(WorkSource source)
        {
            switch (source)
            {
                case WorkSource.EndOfFrame: return EofWorkMs;
                case WorkSource.Cameras: return CameraWorkMs;
                default: return FrameMs;
            }
        }

        public static void Install()
        {
            if (Installed) return;
            try
            {
                PlayerLoopSystem root = Strip(PlayerLoop.GetCurrentPlayerLoop());
                PlayerLoopSystem[] top = root.subSystemList;
                if (top == null) return;

                bool frameDone = false;
                bool fixedDone = false;
                for (int p = 0; p < top.Length; p++)
                {
                    PlayerLoopSystem phase = top[p];
                    PlayerLoopSystem[] subs = phase.subSystemList;
                    if (subs == null || subs.Length == 0) continue;

                    bool isFixed = phase.type != null && phase.type.Name == "FixedUpdate";
                    if (!frameDone && !isFixed)
                    {
                        phase.subSystemList = Wrap(subs, Make(typeof(FrameMarker), frameFn), null);
                        frameDone = true;
                    }
                    else if (isFixed)
                    {
                        phase.subSystemList = Wrap(subs,
                            Make(typeof(FixedBeginMarker), fixedBeginFn),
                            Make(typeof(FixedEndMarker), fixedEndFn));
                        fixedDone = true;
                    }
                    top[p] = phase;
                }
                if (!frameDone || !fixedDone)
                {
                    Debug.LogWarning("[FPSThrottle] PlayerLoop layout not recognised, monitor disabled");
                    return;
                }
                root.subSystemList = top;
                PlayerLoop.SetPlayerLoop(root);

                Camera.onPostRender -= cameraFn;
                Camera.onPostRender += cameraFn;
                Installed = true;
                Reset();
            }
            catch (Exception e)
            {
                Debug.LogError("[FPSThrottle] Monitor.Install: " + e);
            }
        }

        public static void Uninstall()
        {
            if (!Installed) return;
            Installed = false;
            Camera.onPostRender -= cameraFn;
            try { PlayerLoop.SetPlayerLoop(Strip(PlayerLoop.GetCurrentPlayerLoop())); }
            catch (Exception e) { Debug.LogError("[FPSThrottle] Monitor.Uninstall: " + e); }
        }

        public static void Reset()
        {
            head = 0;
            count = 0;
            frameStart = 0;
            eofStamp = 0;
            camStamp = 0;
            fixedTicks = 0;
            fixedSteps = 0;
            ownTicks = 0;
            FrameMs = EofWorkMs = CameraWorkMs = FixedMs = StepMs = Steps = OwnMs = 0f;
            watchedFrames = frames;
            watchedAt = Time.unscaledTime;
        }

        // Another mod may replace the PlayerLoop and drop the markers: put them back.
        public static void Watch(float now)
        {
            if (!Installed || now - watchedAt < 1f) return;
            watchedAt = now;
            if (frames == watchedFrames)
            {
                Debug.Log("[FPSThrottle] PlayerLoop markers lost, reinstalling");
                Installed = false;
                Install();
            }
            watchedFrames = frames;
        }

        public static void EndOfFrame()
        {
            eofStamp = Stopwatch.GetTimestamp();
        }

        public static void AddOwnTicks(long ticks)
        {
            ownTicks += ticks;
        }

        // Median of the chosen reading over the most recent frames covering windowMs.
        public static float Median(WorkSource source, float windowMs)
        {
            if (count == 0) return 0f;
            float[] ring = source == WorkSource.EndOfFrame ? eofRing
                : source == WorkSource.Cameras ? camRing : frameRing;
            int n = 0;
            float covered = 0f;
            int i = head;
            while (n < count && covered < windowMs)
            {
                i = i == 0 ? Capacity - 1 : i - 1;
                scratch[n++] = ring[i];
                covered += frameRing[i];
            }
            Array.Sort(scratch, 0, n);
            return scratch[n / 2];
        }

        private static void OnFrame()
        {
            long now = Stopwatch.GetTimestamp();
            if (frameStart != 0)
            {
                float frame = (float)((now - frameStart) * TickMs);
                float eof = eofStamp > frameStart ? (float)((eofStamp - frameStart) * TickMs) : frame;
                float cam = camStamp > frameStart ? (float)((camStamp - frameStart) * TickMs) : frame;
                float fixedMs = (float)(fixedTicks * TickMs);

                frameRing[head] = frame;
                eofRing[head] = eof;
                camRing[head] = cam;
                head = head + 1 == Capacity ? 0 : head + 1;
                if (count < Capacity) count++;

                float a = frame >= 500f ? 1f : frame / 500f;
                if (FrameMs <= 0f) a = 1f;
                FrameMs += (frame - FrameMs) * a;
                EofWorkMs += (eof - EofWorkMs) * a;
                CameraWorkMs += (cam - CameraWorkMs) * a;
                FixedMs += (fixedMs - FixedMs) * a;
                Steps += (fixedSteps - Steps) * a;
                if (fixedSteps > 0) StepMs += (fixedMs / fixedSteps - StepMs) * a;
                OwnMs += ((float)(ownTicks * TickMs) - OwnMs) * a;
            }
            frameStart = now;
            fixedTicks = 0;
            fixedSteps = 0;
            ownTicks = 0;
            frames++;
        }

        private static void OnFixedBegin()
        {
            fixedBegin = Stopwatch.GetTimestamp();
        }

        private static void OnFixedEnd()
        {
            fixedTicks += Stopwatch.GetTimestamp() - fixedBegin;
            fixedSteps++;
        }

        private static void OnCameraPost(Camera camera)
        {
            camStamp = Stopwatch.GetTimestamp();
        }

        private static PlayerLoopSystem Make(Type marker, PlayerLoopSystem.UpdateFunction fn)
        {
            return new PlayerLoopSystem { type = marker, updateDelegate = fn };
        }

        private static PlayerLoopSystem[] Wrap(PlayerLoopSystem[] subs, PlayerLoopSystem first, PlayerLoopSystem? last)
        {
            var list = new PlayerLoopSystem[subs.Length + (last.HasValue ? 2 : 1)];
            list[0] = first;
            Array.Copy(subs, 0, list, 1, subs.Length);
            if (last.HasValue) list[list.Length - 1] = last.Value;
            return list;
        }

        private static bool IsOwn(Type t)
        {
            return t == typeof(FrameMarker) || t == typeof(FixedBeginMarker) || t == typeof(FixedEndMarker);
        }

        // Returns the loop without our markers, leaving everything else as found.
        private static PlayerLoopSystem Strip(PlayerLoopSystem root)
        {
            PlayerLoopSystem[] top = root.subSystemList;
            if (top == null) return root;
            for (int p = 0; p < top.Length; p++)
            {
                PlayerLoopSystem[] subs = top[p].subSystemList;
                if (subs == null) continue;
                int own = 0;
                for (int s = 0; s < subs.Length; s++)
                    if (IsOwn(subs[s].type)) own++;
                if (own == 0) continue;
                var kept = new PlayerLoopSystem[subs.Length - own];
                int k = 0;
                for (int s = 0; s < subs.Length; s++)
                    if (!IsOwn(subs[s].type)) kept[k++] = subs[s];
                PlayerLoopSystem phase = top[p];
                phase.subSystemList = kept;
                top[p] = phase;
            }
            root.subSystemList = top;
            return root;
        }
    }
}
