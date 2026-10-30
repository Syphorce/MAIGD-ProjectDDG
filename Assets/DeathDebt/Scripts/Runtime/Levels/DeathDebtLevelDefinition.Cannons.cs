using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    public partial class DeathDebtLevelDefinition
    {
        [Tooltip("Placed cannons (WP2). Authored spawners bind to one by cannonId; Random waves pick among the enabled ones of a family. Empty = legacy wall emitters.")]
        public List<PlacedCannon> cannons = new List<PlacedCannon>();

        /// <summary>Is there an enabled placed cannon that fires <paramref name="h"/> (its own hazard, or a legacy cannon of its family)?</summary>
        public bool HasCannonFor(HazardDefinition h)
        {
            if (h == null || cannons == null) return false;
            foreach (var c in cannons)
                if (c != null && c.enabled && (c.hazard == h || (c.hazard == null && c.family == h.kind))) return true;
            return false;
        }

        public PlacedCannon FindCannon(string id)
        {
            if (string.IsNullOrEmpty(id) || cannons == null) return null;
            foreach (var c in cannons) if (c != null && c.cannonId == id) return c;
            return null;
        }
    }
}
