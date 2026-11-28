using System;
using UnityEngine;

namespace DeathDebt.Experimental.StyleKit
{
    /// <summary>Round 3: which particle material/behaviour a preset layer uses (consumed by TncVfxBindings.BuildLayers).</summary>
    public enum TncVfxLook { Dust = 0, Debris = 1, Spark = 2, Confetti = 3 }

    /// <summary>
    /// TNC-A6: one Inspector-editable effect layer. Presets sharing an id prefix play together:
    /// playing "VFX_CRUSH" plays "VFX_CRUSH" and "VFX_CRUSH.ring". Presentation data only; no gameplay meaning.
    /// TNC-A6-R02 WP-03 adds <see cref="sizeScale"/>, <see cref="offset"/> and <see cref="lightFlash"/> (all consumed by
    /// TncVfxBindings.Emit / PlayAt).
    /// </summary>
    [Serializable]
    public class TncVfxPreset
    {
        [Tooltip("Effect identifier (TNC_VFX_Event_Catalog.json). A '.suffix' marks an extra layer of the same effect.")]
        public string id = "VFX_NEW";
        public bool enabled = true;
        public Color colorA = Color.white;
        public Color colorB = new Color(0.54f, 0.53f, 0.66f);
        [Range(0, 64)] public int count = 10;
        public Vector2 size = new Vector2(0.05f, 0.1f);
        public Vector2 speed = new Vector2(1f, 2.5f);
        public Vector2 lifetime = new Vector2(0.4f, 0.8f);
        [Tooltip("Gravity modifier; negative values rise (vapour / motes).")]
        [Range(-1f, 2f)] public float gravity = 0.8f;
        [Tooltip("0 = random sphere directions, 1 = straight up.")]
        [Range(0f, 1f)] public float upBias = 0.4f;
        [Tooltip("Spawn jitter radius around the event position (m).")]
        [Range(0f, 1f)] public float jitter = 0.12f;
        [Tooltip("Emit as a flat outward ring (impact / compression read) instead of a burst.")]
        public bool ring;
        [Range(0.05f, 1.5f)] public float ringRadius = 0.3f;
        [Tooltip("Skip this layer entirely when reduced effects are on (rings / flash-like layers).")]
        public bool skipWhenReduced;
        [Tooltip("Particle count multiplier when reduced effects are on.")]
        [Range(0f, 1f)] public float reducedScale = 0.6f;

        [Header("TNC-A6-R02 WP-03")]
        [Tooltip("Multiplies particle start size, spawn jitter and ring radius (0.25..4).")]
        [Range(0.25f, 4f)] public float sizeScale = 1f;
        [Tooltip("Spawn offset in the event's local frame (e.g. +Z = muzzle forward); world axes when the event has no frame.")]
        public Vector3 offset = Vector3.zero;
        [Tooltip("Peak intensity of ONE short warm light flash (≤ 0.15 s, decays to 0) at the effect position; 0 = none. Skipped when reduced.")]
        [Range(0f, 8f)] public float lightFlash = 0f;

        [Header("TNC-A6-R02 WP-03 round 3")]
        [Tooltip("Particle look: Dust = soft round alpha-blended puff (fades, grows), Debris = alpha-cut shard (falls, shrinks), " +
                 "Spark = small soft additive glint, Confetti = the existing opaque particle material.")]
        public TncVfxLook look = TncVfxLook.Dust;
        [Tooltip("Emit at the floor under the event (the player's feet height when the event concerns the player), never at chest height.")]
        public bool groundSnap;

        /// <summary>Clamps the WP-03 fields to their documented ranges (manifest read-back).</summary>
        public void Clamp()
        {
            sizeScale = Mathf.Clamp(sizeScale, 0.25f, 4f);
            lightFlash = Mathf.Clamp(lightFlash, 0f, 8f);
        }
    }
}
