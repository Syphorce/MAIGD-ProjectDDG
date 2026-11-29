using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-004 GD-10..12 — the Death Debt environment style for the NPC experiment scene, in one Inspector asset
    /// (Experimental/Contestants/DeathDebtStyle/DD_StyleProfile.asset). The editor builder (Death Debt ▸ TNC-NPC-004 ▸ Death Debt Style)
    /// reads it to re-skin the Level 02 materials, generate module-anchored dressing inside the module prefabs, and dress the ART03
    /// arena (decals, props, banners, beacons, lights, audience). Everything it generates is decorative: no colliders, no navigation
    /// or gameplay components. All values TEMP (HCD artistic acceptance pending).
    /// </summary>
    [CreateAssetMenu(menuName = "Death Debt/TNC-NPC-004/Death Debt Style Profile", fileName = "DD_StyleProfile")]
    public class DeathDebtStyleProfile : ScriptableObject
    {
        [Serializable]
        public class MaterialTint
        {
            public string material;          // L02 material file name (without .mat)
            public Color color = Color.gray;
            [Range(0f, 1f)] public float grime = 0.8f;   // 0 = flat colour, 1 = full grime texture
            [Range(0f, 1f)] public float smoothness = 0.15f;
            public Color emission = Color.black;
        }

        [Header("Seed")]
        public int seed = 404;

        [Header("Level 02 material re-skin (originals are recorded for Revert)")]
        public List<MaterialTint> level02Materials = new List<MaterialTint>
        {
            new MaterialTint { material = "L02_Pink", color = new Color(0.40f, 0.14f, 0.13f), grime = 0.85f },
            new MaterialTint { material = "L02_Magenta", color = new Color(0.30f, 0.10f, 0.11f), grime = 0.85f },
            new MaterialTint { material = "L02_Purple", color = new Color(0.20f, 0.20f, 0.22f), grime = 0.9f, smoothness = 0.3f },
            new MaterialTint { material = "L02_DeepPurple", color = new Color(0.11f, 0.11f, 0.13f), grime = 0.9f, smoothness = 0.3f },
            new MaterialTint { material = "L02_Yellow", color = new Color(0.86f, 0.66f, 0.10f), grime = 0.5f },
            new MaterialTint { material = "L02_Orange", color = new Color(0.60f, 0.30f, 0.11f), grime = 0.8f },
            new MaterialTint { material = "L02_Blue", color = new Color(0.22f, 0.33f, 0.50f), grime = 0.7f, smoothness = 0.3f },
            new MaterialTint { material = "L02_Red", color = new Color(0.66f, 0.09f, 0.07f), grime = 0.6f },
            new MaterialTint { material = "L02_White", color = new Color(0.86f, 0.83f, 0.76f), grime = 0.5f },
            new MaterialTint { material = "L02_Disc", color = new Color(0.36f, 0.25f, 0.13f), grime = 0.9f },
            new MaterialTint { material = "L02_Abyss", color = new Color(0.02f, 0.02f, 0.03f), grime = 0f },
        };

        [Header("Dressing density (per Level 02 module)")]
        [Range(0, 60)] public int floorDecalsPerModule = 16;
        [Range(0, 20)] public int contestantTagsPerModule = 4;
        [Tooltip("Spacing (m) of beacon posts / scaffold columns along each module side.")]
        [Min(2f)] public float sideSpacing = 6f;
        [Tooltip("Fraction of collapse-floor tiles that carry a crack decal (they fall with the tile).")]
        [Range(0f, 1f)] public float collapseCrackFraction = 0.35f;

        [Header("Lights (keep few: browser target, ≤ 4 additional lights per object)")]
        public Color beaconColor = new Color(1f, 0.04f, 0.02f);
        [Min(0f)] public float beaconEmission = 2.2f;
        [Tooltip("One real red point light per module side (0 = emissive beacons only).")]
        [Min(0f)] public float beaconLightIntensity = 2.2f;
        public Color floodColor = new Color(1f, 0.92f, 0.78f);
        [Tooltip("One overhead flood spot per module (shadows off). 0 = none.")]
        [Min(0f)] public float floodIntensity = 24f;

        [Header("ART03 arena")]
        [Range(0, 80)] public int art03CatwalkSpectators = 40;
        [Range(0, 20)] public int art03GallerySpectators = 6;
        [Range(0, 60)] public int art03FloorDecals = 22;
        [Range(0, 16)] public int art03Banners = 8;
        public Color art03Ambient = new Color(0.19f, 0.19f, 0.22f);
        [Range(0, 4)] public int art03EmergencyLights = 2;

        [Header("Level 02 atmosphere (copied into the Level 02 config by Apply)")]
        public Color level02Sky = new Color(0.035f, 0.035f, 0.05f);
        public Color level02Ambient = new Color(0.26f, 0.24f, 0.28f);
        public bool level02Fog = true;
        public Color level02FogColor = new Color(0.07f, 0.05f, 0.06f);
        public float level02FogStart = 35f, level02FogEnd = 140f;
        [Min(0f)] public float level02SunIntensity = 0.55f;
    }
}
