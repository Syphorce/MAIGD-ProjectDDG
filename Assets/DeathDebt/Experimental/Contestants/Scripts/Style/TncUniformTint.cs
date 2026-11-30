using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-007 P06A / REF-01A, 04, 06 — distinct athletic uniform colours for contestants in the game-show style.
    /// The contestant bodies are CharacterVariations meshes textured from one palette atlas (CV*_Outfit / CV*_Palette), with the
    /// jacket and trousers as their own renderers ("Garment_Jacket", "Garment_Pants"). In GameShow mode those two renderers get a
    /// solid uniform-colour URP Lit material (one shared material per colour); skin, hair, shoes and undershirt keep the palette look.
    /// Shared assets are never modified. Presentation only; called by the Director when <see cref="TncStyleMode.Current"/> is GameShow.
    /// </summary>
    public static class TncUniformTint
    {
        /// <summary>TEMP uniform palette (HCD §4): teal is the human's; NPCs cycle the rest so neighbours differ.</summary>
        public static readonly Color[] NpcPalette =
        {
            new Color(0.835f, 0.176f, 0.282f), // red #D52D48
            new Color(0.533f, 0.239f, 0.757f), // purple #883DC1
            new Color(0.384f, 0.714f, 0.216f), // green #62B637
            new Color(0.227f, 0.435f, 0.847f), // blue
            new Color(0.949f, 0.761f, 0.188f), // yellow
            new Color(0.878f, 0.333f, 0.608f), // pink
        };
        public static readonly Color HumanTeal = new Color(0f, 0.561f, 0.588f); // #008F96

        static readonly string[] Garments = { "Garment_Jacket", "Garment_Pants", "Garment_Jacket_Shadow", "Garment_Pants_Shadow" }; // the human rig has *_Shadow twins (3P / shadow copies)
        static readonly Dictionary<Color, Material> cache = new Dictionary<Color, Material>();

        static Material MatFor(Color c, Material template)
        {
            if (cache.TryGetValue(c, out var m) && m != null) return m;
            var sh = template != null ? template.shader : Shader.Find("Universal Render Pipeline/Lit");
            m = new Material(sh) { name = $"TNC Uniform {ColorUtility.ToHtmlStringRGB(c)}" };
            m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.35f);
            cache[c] = m;
            return m;
        }

        /// <summary>Returns the number of garment renderers recoloured.</summary>
        public static int Apply(GameObject root, Color uniform)
        {
            if (root == null) return 0;
            int n = 0;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (System.Array.IndexOf(Garments, r.name) < 0) continue;
                var mats = r.sharedMaterials;
                var m = MatFor(uniform, mats.Length > 0 ? mats[0] : null);
                for (int i = 0; i < mats.Length; i++) mats[i] = m;
                r.sharedMaterials = mats;
                n++;
            }
            return n;
        }
    }
}
