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
        sealed class Zone { public string id; public Vector2 pos; public float radius; public Renderer renderer; public bool occupied; }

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
            foreach (var z in zones) into.Add(new MarkerView { id = z.id, isZone = true, position = z.pos, radius = z.radius, occupied = Detecting && z.occupied });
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
            if (root != null) Destroy(root.gameObject);
            root = null;
        }

        void Update()
        {
            occupied.Clear();
            if (!Detecting || player == null) { RefreshZones(); return; }
            var p = new Vector2(player.position.x, player.position.z);
            foreach (var z in zones)
            {
                z.occupied = (p - z.pos).sqrMagnitude <= z.radius * z.radius;
                if (z.occupied) occupied.Add(z.id);
            }
            RefreshZones();
            foreach (var i in items)
            {
                if (i.taken || (p - i.pos).sqrMagnitude > i.radius * i.radius) continue;
                if (TryCollect == null || !TryCollect(i.id)) continue;
                i.taken = true;
                i.go.SetActive(false);
            }
        }

        void RefreshZones()
        {
            foreach (var z in zones)
            {
                bool on = Detecting && z.occupied;
                var mat = on && zoneOccupiedMaterial != null ? zoneOccupiedMaterial : zoneMaterial;
                if (z.renderer.sharedMaterial != mat) z.renderer.sharedMaterial = mat;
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
