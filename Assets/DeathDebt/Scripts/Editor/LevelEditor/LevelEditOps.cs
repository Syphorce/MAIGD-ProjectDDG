using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Editor
{
    public enum NodeKind { Level, Wave, Group, Spawner, Cannon }

    /// <summary>Address of a node in the Level ▸ Wave ▸ Group ▸ Spawner tree (indices into the raw lists).</summary>
    public readonly struct NodeRef
    {
        public readonly NodeKind kind;
        public readonly int w, g, s;

        public NodeRef(NodeKind kind, int w = -1, int g = -1, int s = -1) { this.kind = kind; this.w = w; this.g = g; this.s = s; }

        public static NodeRef Level => new NodeRef(NodeKind.Level);

        /// <summary>Unique tree id: indices limited to 1023 per level.</summary>
        public int Key
        {
            get
            {
                switch (kind)
                {
                    case NodeKind.Wave: return (w + 1) << 20;
                    case NodeKind.Group: return ((w + 1) << 20) | ((g + 1) << 10);
                    case NodeKind.Spawner: return ((w + 1) << 20) | ((g + 1) << 10) | (s + 1);
                    case NodeKind.Cannon: return 0x40000000 | (s + 1);
                    default: return int.MaxValue;
                }
            }
        }
    }

    /// <summary>
    /// Structural edits of a level (add / clone / disable / reorder / remove). Every edit records Undo on the level
    /// object first, so the window's Undo/Redo covers it. Works on any level object (draft or asset).
    /// </summary>
    public static class LevelEditOps
    {
        const string UndoPrefix = "Level Editor: ";

        static void Record(DeathDebtLevelDefinition l, string what)
        {
            Undo.RecordObject(l, UndoPrefix + what);
            EditorUtility.SetDirty(l);
        }

        static T Copy<T>(T x) => JsonUtility.FromJson<T>(JsonUtility.ToJson(x));

        public static LevelSpawner NewSpawner(HazardDefinition hazard) => new LevelSpawner { hazard = hazard, delay = 1f };

        public static SpawnGroup NewGroup(HazardDefinition hazard)
        {
            var g = new SpawnGroup();
            g.spawners.Add(NewSpawner(hazard));
            return g;
        }

        public static LevelWave NewWave(int number, HazardDefinition hazard)
        {
            var w = new LevelWave { label = $"Wave {number}", mode = WaveMode.Authored, activeSeconds = 20f, maxActive = 3 };
            w.groups.Add(NewGroup(hazard));
            return w;
        }

        /// <summary>Adds a child under the node (Spawner adds a sibling). Returns the new node, or Level if nothing was added.</summary>
        public static NodeRef Add(DeathDebtLevelDefinition l, NodeRef at, HazardDefinition defaultHazard)
        {
            NodeRef result;
            switch (at.kind)
            {
                case NodeKind.Cannon:
                    return AddCannon(l, l.cannons[at.s].hazard, false);
                case NodeKind.Level:
                    Record(l, "Add Wave");
                    l.hazards.waves.Add(NewWave(l.hazards.waves.Count + 1, defaultHazard));
                    result = new NodeRef(NodeKind.Wave, l.hazards.waves.Count - 1);
                    break;
                case NodeKind.Wave:
                {
                    if (!Valid(l, at)) return NodeRef.Level;
                    Record(l, "Add Group");
                    var groups = l.hazards.waves[at.w].groups;
                    groups.Add(NewGroup(defaultHazard));
                    result = new NodeRef(NodeKind.Group, at.w, groups.Count - 1);
                    break;
                }
                default: // Group or Spawner
                {
                    if (!Valid(l, at)) return NodeRef.Level;
                    Record(l, "Add Spawner");
                    var spawners = l.hazards.waves[at.w].groups[at.g].spawners;
                    spawners.Add(NewSpawner(defaultHazard));
                    result = new NodeRef(NodeKind.Spawner, at.w, at.g, spawners.Count - 1);
                    break;
                }
            }
            l.EnsureIds();
            NormalizeCardEvents(l, false);
            return result;
        }

        /// <summary>
        /// Adds a placed cannon. Floor: on the floor at the arena center, emerging up. Wall: on the north wall at
        /// eye height, emerging toward the arena center. Position and orientation are then edited numerically.
        /// </summary>
        public static NodeRef AddCannon(DeathDebtLevelDefinition l, HazardDefinition hazard, bool wall)
        {
            Record(l, wall ? "Add Wall Cannon" : "Add Floor Cannon");
            float r = l.arena != null ? l.arena.arenaRadius : 12.3f;
            var c = new PlacedCannon
            {
                hazard = hazard,
                family = hazard != null ? hazard.kind : HazardKind.Cube,
                label = wall ? "Wall Cannon" : "Floor Cannon",
                position = wall ? new Vector3(0f, 1.5f, r - 0.05f) : new Vector3(0f, 0f, 0f),
                mountEuler = wall ? new Vector3(-90f, 0f, 0f) : Vector3.zero,
            };
            l.cannons.Add(c);
            l.EnsureIds();
            return new NodeRef(NodeKind.Cannon, -1, -1, l.cannons.Count - 1);
        }

        /// <summary>Deep-copies the node next to itself with fresh IDs.</summary>
        public static NodeRef Clone(DeathDebtLevelDefinition l, NodeRef at)
        {
            if (!Valid(l, at) || at.kind == NodeKind.Level) return NodeRef.Level;
            Record(l, "Clone");
            NodeRef result;
            switch (at.kind)
            {
                case NodeKind.Cannon:
                {
                    var c = Copy(l.cannons[at.s]);
                    c.cannonId = "";
                    c.label += " Copy";
                    c.position += Vector3.right; // visibly offset so the clone is not hidden inside the original
                    l.cannons.Insert(at.s + 1, c);
                    result = new NodeRef(NodeKind.Cannon, -1, -1, at.s + 1);
                    break;
                }
                case NodeKind.Wave:
                {
                    var c = Copy(l.hazards.waves[at.w]);
                    c.label += " Copy";
                    c.waveId = "";
                    foreach (var g in c.groups) { g.groupId = ""; foreach (var s in g.spawners) s.spawnerId = ""; }
                    l.hazards.waves.Insert(at.w + 1, c);
                    result = new NodeRef(NodeKind.Wave, at.w + 1);
                    break;
                }
                case NodeKind.Group:
                {
                    var c = Copy(l.hazards.waves[at.w].groups[at.g]);
                    c.name += " Copy";
                    c.groupId = "";
                    foreach (var s in c.spawners) s.spawnerId = "";
                    l.hazards.waves[at.w].groups.Insert(at.g + 1, c);
                    result = new NodeRef(NodeKind.Group, at.w, at.g + 1);
                    break;
                }
                default:
                {
                    var c = Copy(l.hazards.waves[at.w].groups[at.g].spawners[at.s]);
                    c.spawnerId = "";
                    l.hazards.waves[at.w].groups[at.g].spawners.Insert(at.s + 1, c);
                    result = new NodeRef(NodeKind.Spawner, at.w, at.g, at.s + 1);
                    break;
                }
            }
            l.EnsureIds();
            NormalizeCardEvents(l, false);
            return result;
        }

        /// <summary>Flips the node's enabled flag. Returns the new state (true when the node is not toggleable).</summary>
        public static bool ToggleEnabled(DeathDebtLevelDefinition l, NodeRef at)
        {
            if (!Valid(l, at) || at.kind == NodeKind.Level) return true;
            Record(l, "Toggle Enabled");
            bool state;
            switch (at.kind)
            {
                case NodeKind.Cannon: { var c = l.cannons[at.s]; c.enabled = !c.enabled; state = c.enabled; break; }
                case NodeKind.Wave: { var w = l.hazards.waves[at.w]; w.enabled = !w.enabled; state = w.enabled; break; }
                case NodeKind.Group: { var g = l.hazards.waves[at.w].groups[at.g]; g.enabled = !g.enabled; state = g.enabled; break; }
                default: { var s = l.hazards.waves[at.w].groups[at.g].spawners[at.s]; s.enabled = !s.enabled; state = s.enabled; break; }
            }
            NormalizeCardEvents(l, false);
            return state;
        }

        /// <summary>Moves the node among its siblings by <paramref name="delta"/>. Returns the new address (unchanged when it cannot move).</summary>
        public static NodeRef Move(DeathDebtLevelDefinition l, NodeRef at, int delta)
        {
            if (!Valid(l, at) || at.kind == NodeKind.Level) return at;
            switch (at.kind)
            {
                case NodeKind.Cannon:
                {
                    int to = at.s + delta;
                    if (to < 0 || to >= l.cannons.Count) return at;
                    Record(l, "Move Cannon");
                    Swap(l.cannons, at.s, to);
                    return new NodeRef(NodeKind.Cannon, -1, -1, to);
                }
                case NodeKind.Wave:
                {
                    int to = at.w + delta;
                    if (to < 0 || to >= l.hazards.waves.Count) return at;
                    Record(l, "Move Wave");
                    Swap(l.hazards.waves, at.w, to);
                    return new NodeRef(NodeKind.Wave, to);
                }
                case NodeKind.Group:
                {
                    var list = l.hazards.waves[at.w].groups;
                    int to = at.g + delta;
                    if (to < 0 || to >= list.Count) return at;
                    Record(l, "Move Group");
                    Swap(list, at.g, to);
                    return new NodeRef(NodeKind.Group, at.w, to);
                }
                default:
                {
                    var list = l.hazards.waves[at.w].groups[at.g].spawners;
                    int to = at.s + delta;
                    if (to < 0 || to >= list.Count) return at;
                    Record(l, "Move Spawner");
                    Swap(list, at.s, to);
                    return new NodeRef(NodeKind.Spawner, at.w, at.g, to);
                }
            }
        }

        public static void Remove(DeathDebtLevelDefinition l, NodeRef at)
        {
            if (!Valid(l, at) || at.kind == NodeKind.Level) return;
            Record(l, "Remove");
            switch (at.kind)
            {
                case NodeKind.Cannon:
                {
                    // Unbind spawners that pointed at it (recorded in the same Undo step): a dangling binding would
                    // block the level, and an unbound cannon-hazard spawner simply finds another cannon of its hazard.
                    string id = l.cannons[at.s].cannonId;
                    l.cannons.RemoveAt(at.s);
                    foreach (var w in l.hazards.waves)
                        if (w != null) foreach (var g in w.groups)
                            if (g != null) foreach (var sp in g.spawners)
                                if (sp != null && sp.cannonId == id) sp.cannonId = "";
                    break;
                }
                case NodeKind.Wave: l.hazards.waves.RemoveAt(at.w); break;
                case NodeKind.Group: l.hazards.waves[at.w].groups.RemoveAt(at.g); break;
                default: l.hazards.waves[at.w].groups[at.g].spawners.RemoveAt(at.s); break;
            }
            NormalizeCardEvents(l, true);
        }

        /// <summary>Golden angle: successive shots of a converted spawner land well spread around the wall, like random entries.</summary>
        public const float ConvertedSweepDegrees = 137.5f;

        /// <summary>
        /// Switches a Random wave to Authored. If it has no spawners yet, adds a "Converted" group with one spawner per
        /// family (evenly spaced bearings, staggered starts, golden-angle sweep). Each spawner's interval is set so it
        /// keeps its family's share of the random rate, and it emits only while the wave is active. Returns the new
        /// group, or the wave.
        /// </summary>
        public static NodeRef ConvertToAuthored(DeathDebtLevelDefinition l, int wi, HazardDefinition fallbackHazard)
        {
            var wref = new NodeRef(NodeKind.Wave, wi);
            if (!Valid(l, wref) || l.hazards.waves[wi].mode != WaveMode.Random) return wref;
            Record(l, "Convert to Authored");
            var w = l.hazards.waves[wi];
            w.mode = WaveMode.Authored;
            foreach (var existing in w.groups)
                if (existing != null && existing.spawners.Count > 0) { l.EnsureIds(); return wref; }

            var families = new List<WaveSchedule.Family>();
            float total = 0f;
            foreach (var f in w.families)
                if (f != null && f.hazard != null && f.weight > 0f) { families.Add(f); total += f.weight; }
            if (families.Count == 0) { families.Add(new WaveSchedule.Family { hazard = fallbackHazard, weight = 1f }); total = 1f; }

            float step = Mathf.Max(0.1f, w.spawnInterval);
            var g = new SpawnGroup { name = "Converted" };
            for (int i = 0; i < families.Count; i++)
            {
                float delay = Mathf.Max(0f, w.firstSpawnDelay) + step * i;
                if (delay >= w.activeSeconds) break;
                g.spawners.Add(new LevelSpawner
                {
                    hazard = families[i].hazard,
                    bearingDegrees = 360f * i / families.Count,
                    angularSweepPerShot = ConvertedSweepDegrees,
                    delay = delay,
                    interval = Mathf.Max(0.05f, step * total / families[i].weight),
                    count = 0,
                    duration = Mathf.Max(0f, w.activeSeconds - delay - 0.05f),
                });
            }
            if (g.spawners.Count == 0) g.spawners.Add(NewSpawner(families[0].hazard));
            w.groups.Add(g);
            l.EnsureIds();
            return new NodeRef(NodeKind.Group, wi, w.groups.Count - 1);
        }

        /// <summary>
        /// Keeps one card event per gap between enabled waves: pads missing events; trims extras only when
        /// <paramref name="trim"/> (after a Remove), so disabling a wave never discards authored card data.
        /// </summary>
        public static void NormalizeCardEvents(DeathDebtLevelDefinition l, bool trim)
        {
            int gaps = Mathf.Max(0, l.EnabledWaves().Count - 1);
            var ev = l.powerUps.events;
            while (ev.Count < gaps) ev.Add(new CardEvent());
            if (trim) while (ev.Count > gaps) ev.RemoveAt(ev.Count - 1);
            l.EnsureIds();
        }

        public static bool Valid(DeathDebtLevelDefinition l, NodeRef at)
        {
            if (l == null) return false;
            if (at.kind == NodeKind.Level) return true;
            if (at.kind == NodeKind.Cannon) return at.s >= 0 && at.s < l.cannons.Count;
            var waves = l.hazards.waves;
            if (at.w < 0 || at.w >= waves.Count) return false;
            if (at.kind == NodeKind.Wave) return true;
            var groups = waves[at.w].groups;
            if (at.g < 0 || at.g >= groups.Count) return false;
            if (at.kind == NodeKind.Group) return true;
            return at.s >= 0 && at.s < groups[at.g].spawners.Count;
        }

        static void Swap<T>(IList<T> list, int a, int b) { var t = list[a]; list[a] = list[b]; list[b] = t; }
    }
}
