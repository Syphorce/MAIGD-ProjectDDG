using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-ENV-02 wayfinding: puts a <see cref="WayBeacon"/> over every objective marker that is the CURRENT goal (same rule
    /// as the HUD map: <see cref="ObjectiveMapState.CollectCurrent"/>), so guidance follows objective progress. A collected
    /// item loses its beacon; a later Sequential step (e.g. Cannon Alley's Prize Podium) shows a dimmer "upcoming" beacon
    /// until its step starts. Only the running mission has markers, so other missions' objectives never show.
    /// Objective markers are floor XZ only (no height); the beacon finds the surface under the marker with a downward ray
    /// from <see cref="probeTopY"/>, or uses a per-label height override. Read-only over the run: it never changes objective
    /// state. Values TEMP.
    /// </summary>
    [AddComponentMenu("Death Debt/Experimental/Objective Beacon Driver (TNC-ENV-02)")]
    public class ObjectiveBeaconDriver : MonoBehaviour
    {
        [Serializable]
        public class HeightOverride
        {
            [Tooltip("Marker label in the running level (e.g. 'Control Deck').")]
            public string label = "";
            [Tooltip("World Y of the surface the beacon stands on.")]
            public float y;
        }

        public RunStateMachine run;
        public ObjectiveWorld objectives;
        [Tooltip("Inactive scene beacons cloned for current items, current zones and upcoming zones.")]
        public WayBeacon itemTemplate, zoneTemplate, upcomingTemplate;
        public bool showUpcoming = true;
        [Tooltip("Rays start at this height and go down to find the floor under a marker.")]
        public float probeTopY = 30f;
        public LayerMask groundLayers = 1;
        public List<HeightOverride> heightOverrides = new List<HeightOverride>();

        readonly Dictionary<string, WayBeacon> live = new Dictionary<string, WayBeacon>();
        readonly Dictionary<string, float> groundCache = new Dictionary<string, float>();
        readonly HashSet<string> items = new HashSet<string>(), zones = new HashSet<string>(), seen = new HashSet<string>();
        readonly List<ObjectiveWorld.MarkerView> markers = new List<ObjectiveWorld.MarkerView>();
        readonly List<string> drop = new List<string>();
        object lastSpec;

        /// <summary>Beacons shown this frame (tests / QA).</summary>
        public int VisibleCount { get; private set; }
        /// <summary>Marker ids with a visible beacon this frame, with "item:", "zone:" or "next:" prefixes (tests / QA).</summary>
        public IReadOnlyCollection<string> VisibleKeys => live.Keys;
        /// <summary>World position of the visible beacon for a marker id, if any (tests / QA).</summary>
        public bool TryGetBeacon(string markerId, out Vector3 position)
        {
            foreach (var kv in live)
                if (kv.Key.EndsWith(":" + markerId, StringComparison.Ordinal) && kv.Value.gameObject.activeSelf) { position = kv.Value.transform.position; return true; }
            position = default;
            return false;
        }

        void LateUpdate()
        {
            var spec = objectives != null ? objectives.Spec : null;
            bool on = run != null && run.isActiveAndEnabled && spec != null && (run.State == RunState.Intro || run.State == RunState.Wave);
            if (!on) { Clear(); return; }
            if (!ReferenceEquals(spec, lastSpec)) { Clear(); groundCache.Clear(); lastSpec = spec; }

            ObjectiveMapState.CollectCurrent(spec, run.Objective != null ? run.Objective.Progress : null, items, zones);
            objectives.GetMarkers(markers);
            seen.Clear();
            foreach (var m in markers)
            {
                if (m.taken) continue;
                bool current = m.isZone ? zones.Contains(m.id) : items.Contains(m.id);
                WayBeacon template;
                string key;
                if (current) { template = m.isZone ? zoneTemplate : itemTemplate; key = (m.isZone ? "zone:" : "item:") + m.id; }
                else if (showUpcoming && m.isZone) { template = upcomingTemplate; key = "next:" + m.id; }
                else continue;
                if (template == null) continue;
                if (!live.TryGetValue(key, out var b) || b == null)
                {
                    b = Instantiate(template, transform);
                    b.name = $"Beacon {key}";
                    if (m.isZone) b.ringRadius = m.radius;
                    b.gameObject.SetActive(true);
                    live[key] = b;
                }
                b.transform.position = new Vector3(m.position.x, GroundY(m), m.position.y);
                seen.Add(key);
            }
            drop.Clear();
            foreach (var kv in live) if (!seen.Contains(kv.Key)) drop.Add(kv.Key);
            foreach (var k in drop) { if (live[k] != null) Destroy(live[k].gameObject); live.Remove(k); }
            VisibleCount = live.Count;
        }

        float GroundY(ObjectiveWorld.MarkerView m)
        {
            if (groundCache.TryGetValue(m.id, out float y)) return y;
            y = 0f;
            string label = LabelOf(m.id);
            var ov = label != null ? heightOverrides.Find(h => h != null && h.label == label) : null;
            if (ov != null) y = ov.y;
            else
            {
                var hits = Physics.RaycastAll(new Vector3(m.position.x, probeTopY, m.position.y), Vector3.down, probeTopY + 50f, groundLayers, QueryTriggerInteraction.Ignore);
                float best = float.NegativeInfinity;
                foreach (var h in hits)
                {
                    if (h.collider.GetComponentInParent<FirstPersonPlayerMotor>() != null) continue;
                    if (h.collider.GetComponentInParent<CannonMount>() != null) continue;
                    if (h.point.y > best) best = h.point.y;
                }
                if (!float.IsNegativeInfinity(best)) y = best;
            }
            groundCache[m.id] = y;
            return y;
        }

        string LabelOf(string markerId)
        {
            var lv = run != null ? run.ActiveLevel : null;
            if (lv == null) return null;
            foreach (var mk in lv.markers) if (mk != null && mk.markerId == markerId) return mk.label;
            return null;
        }

        void Clear()
        {
            foreach (var kv in live) if (kv.Value != null) Destroy(kv.Value.gameObject);
            live.Clear();
            VisibleCount = 0;
            lastSpec = null;
        }

        void OnDisable() => Clear();
    }
}
