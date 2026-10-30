using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    public partial class DeathDebtLevelDefinition
    {
        [Tooltip("Placed cannons (WP2). Authored spawners bind to one by cannonId; Random waves pick among the enabled ones of a family. Empty = legacy wall emitters.")]
        public List<PlacedCannon> cannons = new List<PlacedCannon>();

        public PlacedCannon FindCannon(string id)
        {
            if (string.IsNullOrEmpty(id) || cannons == null) return null;
            foreach (var c in cannons) if (c != null && c.cannonId == id) return c;
            return null;
        }
    }
}
