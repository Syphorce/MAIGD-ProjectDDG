using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// TNC-ENV-01. Marks decoration that hazards fly through even when the scene's <see cref="HazardRegistry"/> lets geometry
    /// block them (bushes, glass, thin rails, signage). Applies to every collider on this object and its children.
    /// Walls and props without it stay solid, so a shot never passes through real cover. No settings: add or remove it in the Inspector.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Death Debt/Hazard Pass-Through (decor)")]
    public class HazardPassThrough : MonoBehaviour
    {
    }
}
