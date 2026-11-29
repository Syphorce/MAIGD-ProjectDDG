using System;
using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// The minigame objective in the arena (GDD Rev 2 §5.2): greybox pickups for Collection markers and floor zones for
    /// Area Control markers, built from the level when a minigame starts and destroyed when it ends. Detection is a
    /// deterministic horizontal-distance check against the player (no trigger colliders), and only runs while
    /// <see cref="Detecting"/>. An item disappears only when the objective accepts it (<see cref="TryCollect"/>).
    /// Objects carry no colliders, so they never block the player or hazards.
    /// </summary>
    public class ObjectiveWorld : MonoBehaviour
    {
        public Transform player;
        public Material itemMaterial;
        public Material zoneMaterial;
        [Tooltip("Zone material while the player stands in it (also shown as text on the HUD).")]
        public Material zoneOccupiedMaterial;
        [Min(0.1f)] public float itemHeight = 2.4f;
        [Min(0.05f)] public float itemWidth = 0.45f;
        [Min(0.005f)] public float zoneThickness = 0.03f;

        sealed class Item { public string id; public Vector2 pos; public float radius; public GameObject go; public bool taken; }
        sealed class Zone { public string id; public Vector2 pos; public float radius; public Renderer renderer; public bool occupied; public bool inactive; public bool blink; }

        readonly List<Item> items = new List<Item>();
        readonly List<Zone> zones = new List<Zone>();
        readonly List<string> occupied = new List<string>();
        Transform root;

        /// <summary>Asked when the player reaches an item: true = counted (the item is removed), false = it stays.</summary>
        public Func<string, bool> TryCollect { get; set; }
        public bool Detecting { get; set; }
        public IReadOnlyList<string> OccupiedZoneIds => occupied;
        public bool InAnyZone => occupied.Count > 0;
        public int ItemsLeft { get { int n = 0; foreach (var i in items) if (!i.taken) n++; return n; } }
        public int ItemCount => items.Count;
        public int ZoneCount => zones.Count;

        /// <summary>Read-only (DEV journey driver, tests): the nearest item not yet taken, in arena XZ.</summary>
        public bool TryGetNearestItem(Vector2 from, out Vector2 position)
        {
            position = default;
            float best = float.MaxValue;
            foreach (var i in items)
            {
                if (i.taken) continue;
                float d = (i.pos - from).sqrMagnitude;
                if (d < best) { best = d; position = i.pos; }
            }
            return best < float.MaxValue;
        }

        /// <summary>Read-only (HUD map): the objective spec the current markers were built for; null when nothing is built.</summary>
        [field: NonSerialized] public ObjectiveSpec Spec { get; private set; } // runtime only; never serialized (recursive type)

        /// <summary>Read-only snapshot of one built marker (HUD map). Taken items are reported, not removed, so callers decide.</summary>
        public struct MarkerView
        {
            public string id;
            public bool isZone;
            public Vector2 position;
            public float radius;
            public bool taken;
            public bool occupied;
        }

        /// <summary>Read-only (HUD map): fills <paramref name="into"/> with every built marker; empty after <see cref="Clear"/>.</summary>
        public void GetMarkers(List<MarkerView> into)
        {
            into.Clear();
            foreach (var i in items) into.Add(new MarkerView { id = i.id, position = i.pos, radius = i.radius, taken = i.taken });
            foreach (var z in zones) if (!z.inactive) into.Add(new MarkerView { id = z.id, isZone = true, position = z.pos, radius = z.radius, occupied = Detecting && z.occupied }); // TNC-NPC-004: an inactive zone is not a marker
        }

        /// <summary>Read-only: the first control zone's centre, in arena XZ.</summary>
        public bool TryGetFirstZone(out Vector2 position)
        {
            position = zones.Count > 0 ? zones[0].pos : default;
            return zones.Count > 0;
        }

        /// <summary>Builds the markers <paramref name="spec"/> uses (its own and its components').</summary>
        public void Build(DeathDebtLevelDefinition level, ObjectiveSpec spec)
        {
            Clear();
            if (level == null || spec == null) return;
            var itemIds = new HashSet<string>();
            var zoneIds = new HashSet<string>();
            Collect(spec, itemIds, zoneIds);
            Spec = spec;
            root = new GameObject("ObjectiveWorld").transform;
            root.SetParent(transform, false);
            foreach (var m in level.markers)
            {
                if (m == null) continue;
                if (m.kind == ObjectiveMarkerKind.CollectItem && itemIds.Contains(m.markerId)) items.Add(MakeItem(m));
                else if (m.kind == ObjectiveMarkerKind.ControlZone && zoneIds.Contains(m.markerId)) zones.Add(MakeZone(m));
            }
        }

        /// <summary>Removes every objective object and stops detection (minigame end, death, restart).</summary>
        public void Clear()
        {
            Detecting = false;
            Spec = null;
            items.Clear();
            zones.Clear();
            occupied.Clear();
            PlayerInActiveZone = false;
            if (root != null) Destroy(root.gameObject);
            root = null;
        }

        // ---- TNC-NPC-001 (opt-in): other contestants who may take part in the objective ----

        /// <summary>
        /// TNC-NPC-001 (opt-in, runtime only): asked each frame for the OTHER eligible participants (living NPC contestants), in
        /// addition to <see cref="player"/>. Null (default, every production scene) = the player alone, exactly as before.
        /// The player is always checked first, so a tie on the same frame is attributed to the player.
        /// </summary>
        [field: NonSerialized] public Func<IReadOnlyList<Transform>> ExtraParticipants { get; set; }

        /// <summary>TNC-NPC-001: an item was accepted by the objective, with the participant who reached it (raised once per item).</summary>
        public event Action<string, Transform> ItemCollectedBy;

        /// <summary>TNC-NPC-001 telemetry: participants standing in any zone during the last detection frame (player included).</summary>
        public int ParticipantsInZones { get; private set; }

        readonly List<Transform> participantBuffer = new List<Transform>();

        // ---- TNC-NPC-004 (opt-in, runtime only): individual competition. Unused (null / never called) in production scenes. ----

        /// <summary>
        /// TNC-NPC-004: asked instead of <see cref="TryCollect"/> when set, with the participant who reached the item, so the item is
        /// credited to that contestant alone. True = counted (the item is removed). Items are checked one participant at a time and
        /// an accepted item is marked taken at once, so simultaneous contact awards it exactly once (the player is checked first).
        /// </summary>
        [field: NonSerialized] public Func<string, Transform, bool> TryCollectBy { get; set; }

        /// <summary>TNC-NPC-004: the player (alone) stood in an active zone during the last detection frame.</summary>
        public bool PlayerInActiveZone { get; private set; }

        [Tooltip("TNC-NPC-004: blink rate (Hz) of a zone flagged as expiring (only used by experiment scenes).")]
        [Min(0.5f)] public float zoneBlinkHz = 4f;

        /// <summary>TNC-NPC-004: ids of the built items (marker and runtime), in build order.</summary>
        public void GetItemIds(List<string> into) { into.Clear(); foreach (var i in items) into.Add(i.id); }

        /// <summary>TNC-NPC-004: the built zone ids, in build order.</summary>
        public void GetZoneIds(List<string> into) { into.Clear(); foreach (var z in zones) into.Add(z.id); }

        /// <summary>TNC-NPC-004: adds an extra item at <paramref name="pos"/> (arena XZ) under the objective root; false when nothing is built or the id exists.</summary>
        public bool AddRuntimeItem(string id, Vector2 pos, float radius)
        {
            if (root == null || string.IsNullOrEmpty(id)) return false;
            foreach (var i in items) if (i.id == id) return false;
            var m = new ObjectiveMarker { markerId = id, label = id, kind = ObjectiveMarkerKind.CollectItem, position = pos, radius = Mathf.Max(0.1f, radius) };
            items.Add(MakeItem(m));
            return true;
        }

        /// <summary>TNC-NPC-004: places item <paramref name="id"/> at <paramref name="pos"/> and makes it collectable again (replenishment).</summary>
        public bool RespawnItem(string id, Vector2 pos)
        {
            foreach (var i in items)
            {
                if (i.id != id) continue;
                i.pos = pos;
                i.taken = false;
                i.go.transform.localPosition = new Vector3(pos.x, itemHeight * 0.5f, pos.y);
                i.go.SetActive(true);
                return true;
            }
            return false;
        }

        /// <summary>TNC-NPC-004: hides item <paramref name="id"/> without crediting anyone (it counts as taken until respawned).</summary>
        public bool HideItem(string id)
        {
            foreach (var i in items)
            {
                if (i.id != id) continue;
                i.taken = true;
                i.go.SetActive(false);
                return true;
            }
            return false;
        }

        /// <summary>
        /// TNC-NPC-004: moves zone <paramref name="id"/> to <paramref name="pos"/> (arena XZ) and sets whether it is active (an inactive
        /// zone is hidden, never occupied and not reported as a marker) and whether it blinks (expiring). A radius of 0 or less keeps it.
        /// </summary>
        public bool SetZoneState(string id, Vector2 pos, bool active, bool blink, float radius = 0f)
        {
            foreach (var z in zones)
            {
                if (z.id != id) continue;
                z.pos = pos;
                if (radius > 0f) z.radius = radius;
                z.inactive = !active;
                z.blink = active && blink;
                if (!active) z.occupied = false;
                var tr = z.renderer.transform;
                tr.localPosition = new Vector3(pos.x, tr.localPosition.y, pos.y);
                tr.localScale = new Vector3(z.radius * 2f, tr.localScale.y, z.radius * 2f);
                RefreshZones();
                return true;
            }
            return false;
        }

        void Update()
        {
            occupied.Clear();
            ParticipantsInZones = 0;
            PlayerInActiveZone = false;
            if (!Detecting || player == null) { RefreshZones(); return; }
            participantBuffer.Clear();
            participantBuffer.Add(player);
            var extra = ExtraParticipants?.Invoke();
            if (extra != null) foreach (var t in extra) if (t != null && t != player) participantBuffer.Add(t);

            foreach (var z in zones) z.occupied = false;
            foreach (var t in participantBuffer)
            {
                var p = new Vector2(t.position.x, t.position.z);
                bool inAny = false;
                foreach (var z in zones)
                {
                    if (z.inactive || (p - z.pos).sqrMagnitude > z.radius * z.radius) continue;
                    z.occupied = true;
                    inAny = true;
                }
                if (inAny) ParticipantsInZones++;
                if (inAny && t == player) PlayerInActiveZone = true;
            }
            foreach (var z in zones) if (z.occupied) occupied.Add(z.id);
            RefreshZones();
            foreach (var t in participantBuffer)
            {
                var p = new Vector2(t.position.x, t.position.z);
                foreach (var i in items)
                {
                    if (i.taken || (p - i.pos).sqrMagnitude > i.radius * i.radius) continue;
                    if (TryCollectBy != null ? !TryCollectBy(i.id, t) : TryCollect == null || !TryCollect(i.id)) continue;
                    i.taken = true;
                    i.go.SetActive(false);
                    ItemCollectedBy?.Invoke(i.id, t);
                }
            }
        }

        void RefreshZones()
        {
            foreach (var z in zones)
            {
                bool on = Detecting && z.occupied;
                var mat = on && zoneOccupiedMaterial != null ? zoneOccupiedMaterial : zoneMaterial;
                if (z.renderer.sharedMaterial != mat) z.renderer.sharedMaterial = mat;
                bool visible = !z.inactive && (!z.blink || Mathf.Repeat(Time.time * zoneBlinkHz, 1f) < 0.5f); // TNC-NPC-004 (opt-in)
                if (z.renderer.enabled != visible) z.renderer.enabled = visible;
            }
        }

        static void Collect(ObjectiveSpec s, HashSet<string> itemIds, HashSet<string> zoneIds)
        {
            foreach (var id in s.itemIds) itemIds.Add(id);
            foreach (var id in s.zoneIds) zoneIds.Add(id);
            foreach (var c in s.children) if (c != null) Collect(c, itemIds, zoneIds);
        }

        Item MakeItem(ObjectiveMarker m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = $"Item '{m.label}'";
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(m.position.x, itemHeight * 0.5f, m.position.y);
            go.transform.localScale = new Vector3(itemWidth, itemHeight * 0.5f, itemWidth);
            if (itemMaterial != null) go.GetComponent<Renderer>().sharedMaterial = itemMaterial;
            return new Item { id = m.markerId, pos = m.position, radius = m.radius, go = go };
        }

        Zone MakeZone(ObjectiveMarker m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = $"Zone '{m.label}'";
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(m.position.x, zoneThickness * 0.5f + 0.01f, m.position.y);
            go.transform.localScale = new Vector3(m.radius * 2f, zoneThickness * 0.5f, m.radius * 2f);
            var r = go.GetComponent<Renderer>();
            if (zoneMaterial != null) r.sharedMaterial = zoneMaterial;
            return new Zone { id = m.markerId, pos = m.position, radius = m.radius, renderer = r };
        }
    }
}
