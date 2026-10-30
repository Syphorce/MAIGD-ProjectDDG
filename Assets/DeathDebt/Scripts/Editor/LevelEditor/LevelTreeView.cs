using System.Collections.Generic;
using UnityEngine.UIElements;

namespace DeathDebt.Editor
{
    /// <summary>Builds the Level ▸ Wave ▸ Group ▸ Spawner tree items and their labels.</summary>
    public static class LevelTreeView
    {
        public static List<TreeViewItemData<NodeRef>> BuildItems(DeathDebtLevelDefinition l)
        {
            var waves = new List<TreeViewItemData<NodeRef>>();
            for (int wi = 0; wi < l.hazards.waves.Count; wi++)
            {
                var w = l.hazards.waves[wi];
                var groups = new List<TreeViewItemData<NodeRef>>();
                if (w != null)
                    for (int gi = 0; gi < w.groups.Count; gi++)
                    {
                        var spawners = new List<TreeViewItemData<NodeRef>>();
                        if (w.groups[gi] != null)
                            for (int si = 0; si < w.groups[gi].spawners.Count; si++)
                            {
                                var r = new NodeRef(NodeKind.Spawner, wi, gi, si);
                                spawners.Add(new TreeViewItemData<NodeRef>(r.Key, r));
                            }
                        var gr = new NodeRef(NodeKind.Group, wi, gi);
                        groups.Add(new TreeViewItemData<NodeRef>(gr.Key, gr, spawners));
                    }
                var wr = new NodeRef(NodeKind.Wave, wi);
                waves.Add(new TreeViewItemData<NodeRef>(wr.Key, wr, groups));
            }
            var children = new List<TreeViewItemData<NodeRef>>();
            for (int ci = 0; ci < l.cannons.Count; ci++)
            {
                var cr = new NodeRef(NodeKind.Cannon, -1, -1, ci);
                children.Add(new TreeViewItemData<NodeRef>(cr.Key, cr));
            }
            children.AddRange(waves);
            var root = NodeRef.Level;
            return new List<TreeViewItemData<NodeRef>> { new TreeViewItemData<NodeRef>(root.Key, root, children) };
        }

        public static string Label(DeathDebtLevelDefinition l, NodeRef n, out bool enabled)
        {
            enabled = true;
            if (!LevelEditOps.Valid(l, n)) return "(missing)";
            switch (n.kind)
            {
                case NodeKind.Cannon:
                {
                    var c = l.cannons[n.s];
                    enabled = c.enabled;
                    return $"Cannon · {c.label} ({c.family})";
                }
                case NodeKind.Level:
                    return string.IsNullOrEmpty(l.displayName) ? "Level" : l.displayName;
                case NodeKind.Wave:
                {
                    var w = l.hazards.waves[n.w];
                    enabled = w.enabled;
                    return $"Wave {n.w + 1} · {w.label} ({w.mode})";
                }
                case NodeKind.Group:
                {
                    var g = l.hazards.waves[n.w].groups[n.g];
                    enabled = g.enabled;
                    return $"{g.name} @ {g.startTime:0.#}s";
                }
                default:
                {
                    var s = l.hazards.waves[n.w].groups[n.g].spawners[n.s];
                    enabled = s.enabled;
                    string hz = s.hazard != null ? s.hazard.name : "<no hazard>";
                    return $"{hz} · {s.bearingDegrees:0.#}° ×{LevelTimeline.EmissionCount(s)}";
                }
            }
        }
    }
}
