using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Dresses one character model from a <see cref="CharacterAppearancePreset"/> (Character Variations, TEMP). Visual only: it
    /// owns the body mesh, the garment SkinnedMeshRenderers ("Garment_&lt;slot&gt;", siblings of the body) and one palette
    /// material, and nothing else. It never touches the Animator, the skeleton, movement or the camera; every garment reuses the
    /// body's bones, root bone and bindposes, so whatever animates the body animates the clothes.
    /// Prefabs carry baked meshes, so nothing runs on load. <see cref="Apply(CharacterAppearancePreset)"/> rebuilds in memory
    /// (gallery inspector, tests); the builder is the only path that saves meshes to assets.
    /// </summary>
    public class CharacterAppearance : MonoBehaviour
    {
        public CharacterAppearancePreset preset;
        [Tooltip("Generated copy of the base body mesh the garments are cut from.")]
        public BodySourceData source;
        [Tooltip("Shared material settings; each character gets a copy pointing at its own palette texture.")]
        public Material materialTemplate;
        [Tooltip("The model's body SkinnedMeshRenderer. Its bones, root bone and transform are shared by every garment.")]
        public SkinnedMeshRenderer body;

        public const string GarmentPrefix = "Garment_";

        [SerializeField, HideInInspector] Bounds sourceBounds;
        [SerializeField, HideInInspector] bool hasSourceBounds;

        /// <summary>Material used by the last <see cref="Apply(CharacterAppearancePreset)"/> (the builder saves it with the meshes).</summary>
        public Material LastMaterial { get; private set; }

        readonly List<Object> generated = new List<Object>();

        /// <summary>Renderer for a slot (the body renderer for <see cref="OutfitAssembler.BodySlot"/>), or null if it does not exist.</summary>
        public SkinnedMeshRenderer Slot(string slot)
        {
            if (slot == OutfitAssembler.BodySlot) return body;
            var t = body != null ? body.transform.parent.Find(GarmentPrefix + slot) : null;
            return t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
        }

        /// <summary>True when the slot has an active renderer with a mesh.</summary>
        public bool IsWorn(string slot)
        {
            var r = Slot(slot);
            return r != null && r.gameObject.activeSelf && r.sharedMesh != null;
        }

        public OutfitAssembler.Result Apply() => Apply(preset);

        /// <summary>Skin, hairstyle and hair colour the character is currently dressed with (the preset's until an Apply).</summary>
        public (SkinTone skin, HairStyle hair, HairColor hairColor) Head =>
            appliedHead ?? (preset != null ? (preset.skin, preset.hair, preset.hairColor) : default);

        (SkinTone, HairStyle, HairColor)? appliedHead;

        /// <summary>
        /// Keeps this character's outfit and swaps only skin tone, hairstyle and hair colour (a temporary copy of <see cref="preset"/>;
        /// the asset is never changed). Does nothing when the head already matches the preset, so baked prefabs stay as loaded.
        /// </summary>
        public void ApplyHead(SkinTone skin, HairStyle hair, HairColor hairColor)
        {
            if (preset == null) return;
            if (skin == preset.skin && hair == preset.hair && hairColor == preset.hairColor && !headOverridden) return;
            var p = Instantiate(preset);
            p.skin = skin;
            p.hair = hair;
            p.hairColor = hairColor;
            Apply(p);
            if (Application.isPlaying) Destroy(p);
            else DestroyImmediate(p);
            headOverridden = true;
        }

        bool headOverridden;

        /// <summary>Rebuilds the body and every garment from <paramref name="p"/>. Slots the preset does not wear are deactivated.</summary>
        public OutfitAssembler.Result Apply(CharacterAppearancePreset p)
        {
            if (p == null || source == null || body == null || materialTemplate == null)
            {
                Debug.LogError($"[CharacterAppearance] {name}: preset, source, body and material template are all required.", this);
                return null;
            }
            ReleaseGenerated();
            appliedHead = (p.skin, p.hair, p.hairColor);
            var res = OutfitAssembler.Build(source, p);
            var mat = new Material(materialTemplate) { name = $"CV{p.id:00}_Outfit" };
            mat.SetTexture("_BaseMap", res.palette);
            LastMaterial = mat;
            generated.Add(mat);
            generated.Add(res.palette);
            generated.AddRange(res.meshes.Values);

            if (!hasSourceBounds)
            {
                sourceBounds = body.localBounds; // the model's own bounds, captured once so repeated Applies don't grow them
                hasSourceBounds = true;
            }
            var bounds = sourceBounds;
            bounds.Expand(bounds.size.magnitude * 0.3f);
            foreach (var slot in OutfitAssembler.Slots)
            {
                res.meshes.TryGetValue(slot, out var mesh);
                var r = Slot(slot);
                if (r == null)
                {
                    if (mesh == null) continue;
                    r = CreateGarment(slot);
                }
                r.sharedMesh = mesh;
                r.sharedMaterial = mat;
                if (slot != OutfitAssembler.BodySlot) r.gameObject.SetActive(mesh != null);
                r.localBounds = bounds;
            }
            return res;
        }

        SkinnedMeshRenderer CreateGarment(string slot)
        {
            var go = new GameObject(GarmentPrefix + slot);
            var t = go.transform;
            t.SetParent(body.transform.parent, false);
            t.SetLocalPositionAndRotation(body.transform.localPosition, body.transform.localRotation);
            t.localScale = body.transform.localScale;
            var r = go.AddComponent<SkinnedMeshRenderer>();
            r.bones = body.bones;
            r.rootBone = body.rootBone;
            r.quality = body.quality;
            return r;
        }

        void ReleaseGenerated()
        {
            foreach (var o in generated)
                if (o != null)
                {
                    if (Application.isPlaying) Destroy(o);
                    else DestroyImmediate(o);
                }
            generated.Clear();
        }

        /// <summary>Called by the builder once it has saved the generated objects as assets, so they are not destroyed later.</summary>
        public void ForgetGenerated() => generated.Clear();

        void OnDestroy() => ReleaseGenerated();
    }
}
