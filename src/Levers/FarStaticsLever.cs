using System.Collections.Generic;
using UnityEngine;

namespace FPSThrottle
{
    // Switches off launch sites and other static scenery (PQSCity / PQSCity2) far
    // from the active vessel, and back on when it gets close. Each of them carries
    // renderers and colliders the game keeps moving every physics step.
    internal sealed class FarStaticsLever : Lever
    {
        private readonly float[] offDistance = new float[Levels];
        private readonly float[] onDistance = new float[Levels];
        private readonly List<GameObject> switchedOff = new List<GameObject>();
        private readonly List<Transform> sites = new List<Transform>();

        private const float FirstScanDelay = 5f;

        private float interval = 2f;
        private float nextScan;
        private bool released = true;
        private CelestialBody body;
        private Transform sitesParent;
        private int sitesChildCount = -1;

        public override string Id => "farStatics";
        public override string Title => "Far statics";
        public override string Status => switchedOff.Count + " off";

        // Distance from the active vessel to the closest site, switched off or not.
        public float NearestSite { get; private set; } = float.MaxValue;

        public override void Configure(ConfigNode node)
        {
            interval = 2f;
            if (node != null) node.TryGetValue("interval", ref interval);
            if (interval < 0.5f) interval = 0.5f;

            ReadLevels(node, "offDistance", offDistance, 80000f);
            ReadLevels(node, "onDistance", onDistance, 70000f);
            for (int i = 0; i < Levels; i++)
            {
                if (offDistance[i] < 1000f) offDistance[i] = 1000f;
                // Without a gap a site on the boundary would flicker on and off.
                if (onDistance[i] > offDistance[i] * 0.9f) onDistance[i] = offDistance[i] * 0.9f;
            }
        }

        protected override void OnLevel(int level)
        {
            if (level == 0)
            {
                Restore();
                released = true;
                nextScan = 0f;
                return;
            }
            // Coming from released, usually at scene start: let the scene settle first.
            nextScan = released ? Time.unscaledTime + FirstScanDelay : 0f;
            released = false;
        }

        public override void Tick(float now)
        {
            if (now < nextScan) return;
            nextScan = now + interval;
            Scan();
        }

        public override void Restore()
        {
            for (int i = 0; i < switchedOff.Count; i++)
            {
                GameObject site = switchedOff[i];
                if (site != null && !site.activeSelf) site.SetActive(true);
            }
            switchedOff.Clear();
            sites.Clear();
            body = null;
            sitesParent = null;
            sitesChildCount = -1;
            NearestSite = float.MaxValue;
        }

        private void Scan()
        {
            Vessel vessel = FlightGlobals.ActiveVessel;
            if (vessel == null || vessel.mainBody == null) return;
            if (vessel.mainBody != body)
            {
                Restore();
                body = vessel.mainBody;
            }

            PQS pqs = body.pqsController;
            if (pqs == null || !pqs.gameObject.activeInHierarchy)
            {
                NearestSite = float.MaxValue;
                return;
            }
            RefreshSites(pqs.transform);

            Vector3 position = vessel.transform.position;
            float on = onDistance[Level];
            float off = offDistance[Level];

            for (int i = switchedOff.Count - 1; i >= 0; i--)
            {
                GameObject site = switchedOff[i];
                if (site == null || site.activeSelf)
                {
                    // Destroyed, or switched back on by someone else: not ours any more.
                    switchedOff.RemoveAt(i);
                    continue;
                }
                if (Vector3.Distance(site.transform.position, position) < on)
                {
                    site.SetActive(true);
                    switchedOff.RemoveAt(i);
                }
            }

            float nearest = float.MaxValue;
            for (int i = 0; i < sites.Count; i++)
            {
                Transform site = sites[i];
                if (site == null) continue;
                float distance = Vector3.Distance(site.position, position);
                if (distance < nearest) nearest = distance;
                if (Level > 0 && distance > off && site.gameObject.activeSelf)
                {
                    site.gameObject.SetActive(false);
                    switchedOff.Add(site.gameObject);
                }
            }
            NearestSite = nearest;
        }

        // The site list only changes when something is added to or removed from the
        // planet, so it is rebuilt on a child-count change rather than on every scan.
        private void RefreshSites(Transform parent)
        {
            if (parent == sitesParent && parent.childCount == sitesChildCount) return;
            sitesParent = parent;
            sitesChildCount = parent.childCount;
            sites.Clear();
            for (int i = 0; i < sitesChildCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child.GetComponent<PQSCity>() != null || child.GetComponent<PQSCity2>() != null)
                    sites.Add(child);
            }
        }
    }
}
