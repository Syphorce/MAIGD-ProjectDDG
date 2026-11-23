using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// H15 proxy geometry (approved PBX-04 crumble tile = Unity primitives built in code) and the visual telegraph.
    /// Per tile: <c>H15_Tile_&lt;id&gt;</c> (BoxCollider = the ONLY collider; it never moves) with
    /// <c>Visual</c> { Slab, Trim_0..3 (edge trim), Chevron_0..1 (">" toward +Z), Crack_0..2 }, <c>Ghost</c> { Dash_0..7 } and
    /// <c>BlockedMarker</c>. Every visual part has its collider removed at creation, so debris / ghosts can never collide.
    /// Colours (cue sheet 06 §1.1): yellow #FFD23F trim + chevrons = unstable/crossable; danger red #E5484D for Cracking; white
    /// dashed ghost = not solid; amber marker = restore waiting (occupied); neutral #8A86A8 slab. Runtime materials only
    /// (URP/Lit via Shader.Find, DontSave): a baked prefab stores geometry, never generated material assets.
    /// </summary>
    public sealed partial class CourseCrumblewalk
    {
        static readonly Color Neutral = new Color(0.541f, 0.525f, 0.659f);   // #8A86A8
        static readonly Color Yellow = new Color(1f, 0.824f, 0.247f);         // #FFD23F
        static readonly Color Red = new Color(0.898f, 0.282f, 0.302f);        // #E5484D
        static readonly Color GhostWhite = new Color(0.92f, 0.95f, 1f);
        static readonly Color Amber = new Color(1f, 0.69f, 0.125f);
        static readonly Color CrackDark = new Color(0.08f, 0.07f, 0.09f);

        Material matSlab, matTrim, matChevron, matCrack, matGhost, matRestoring, matBlocked;
        MaterialPropertyBlock mpb;
        ComfortSettingsService comfort;
        bool comfortSearched;

        /// <summary>
        /// Fills <see cref="tiles"/> with a straight row along local +Z from the Layout fields (TEMP V2 standard core):
        /// tile i top centre at z = gap + L/2 + i·(L + gap), so the row starts one gap after the local origin (= the take-off pad edge).
        /// </summary>
        [ContextMenu("H15/Generate Straight Layout (overwrites Tiles)")]
        public void GenerateStraightLayout()
        {
            int n = Mathf.Clamp(layoutCount, 1, 12);
            float W = Mathf.Max(1f, layoutTileSize.x), L = Mathf.Max(1f, layoutTileSize.y), g = Mathf.Clamp(layoutGap, 0.5f, 3.8f);
            tiles = new CrumbleTileSpec[n];
            for (int i = 0; i < n; i++)
                tiles[i] = new CrumbleTileSpec { id = "T" + i, localTop = new Vector3(0f, 0f, g + 0.5f * L + i * (L + g)), size = new Vector2(W, L) };
        }

        /// <summary>
        /// Idempotent: creates the tile primitives for every <see cref="tiles"/> entry if missing and (re)applies their transforms
        /// and collider sizes from the parameters. Works on existing children (baked prefab). Tiles no longer in the list are
        /// deactivated (not destroyed: prefab instances cannot lose children). Callable in Edit Mode from an Editor command.
        /// </summary>
        [ContextMenu("H15/Build Proxy Geometry")]
        public void BuildProxyGeometry()
        {
            if (tiles == null || tiles.Length == 0) GenerateStraightLayout();
            float T = Mathf.Clamp(tileThickness, 0.2f, 1f);
            var used = new HashSet<Transform>();
            for (int i = 0; i < tiles.Length; i++)
            {
                if (tiles[i] == null) tiles[i] = new CrumbleTileSpec();
                var spec = tiles[i];
                if (string.IsNullOrEmpty(spec.id)) spec.id = "T" + i;
                float W = Mathf.Max(0.5f, spec.size.x), L = Mathf.Max(0.5f, spec.size.y);

                var root = Child(transform, TilePrefix + spec.id);
                used.Add(root);
                if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
                root.localPosition = spec.localTop - new Vector3(0f, 0.5f * T, 0f);
                root.localRotation = Quaternion.Euler(0f, spec.yaw, 0f);
                root.localScale = Vector3.one;
                var box = root.GetComponent<BoxCollider>();
                if (box == null) box = root.gameObject.AddComponent<BoxCollider>();
                box.isTrigger = false;
                box.center = Vector3.zero;
                box.size = new Vector3(W, T, L);

                var visual = Child(root, "Visual");
                visual.localPosition = Vector3.zero;
                visual.localRotation = Quaternion.identity;
                visual.localScale = Vector3.one;
                Part(visual, "Slab", Vector3.zero, new Vector3(W, T, L), 0f);

                float y = 0.5f * T + 0.02f, bar = 0.12f, bh = 0.04f;
                Part(visual, "Trim_0", new Vector3(0f, y, 0.5f * L - 0.5f * bar), new Vector3(W, bh, bar), 0f);
                Part(visual, "Trim_1", new Vector3(0f, y, -0.5f * L + 0.5f * bar), new Vector3(W, bh, bar), 0f);
                Part(visual, "Trim_2", new Vector3(0.5f * W - 0.5f * bar, y, 0f), new Vector3(bar, bh, L), 0f);
                Part(visual, "Trim_3", new Vector3(-0.5f * W + 0.5f * bar, y, 0f), new Vector3(bar, bh, L), 0f);

                // ">" chevron pointing +Z: apex ahead of the centre, arms going back at ±45°
                float arm = 0.45f * Mathf.Min(W, L), k = 0.70710678f;
                var apex = new Vector3(0f, y, 0.5f * arm * k);
                Part(visual, "Chevron_0", apex + new Vector3(k, 0f, -k) * (0.5f * arm), new Vector3(0.15f, bh, arm), 135f);
                Part(visual, "Chevron_1", apex + new Vector3(-k, 0f, -k) * (0.5f * arm), new Vector3(0.15f, bh, arm), -135f);

                float cl = 0.7f * Mathf.Min(W, L), cy = 0.5f * T + 0.025f;
                Part(visual, "Crack_0", new Vector3(-0.15f * W, cy, 0.10f * L), new Vector3(0.05f, 0.02f, cl), 20f);
                Part(visual, "Crack_1", new Vector3(0.20f * W, cy, -0.15f * L), new Vector3(0.05f, 0.02f, 0.8f * cl), -35f);
                Part(visual, "Crack_2", new Vector3(0f, cy, -0.05f * L), new Vector3(0.05f, 0.02f, 0.9f * cl), 70f);

                var ghost = Child(root, "Ghost");
                ghost.localPosition = Vector3.zero; ghost.localRotation = Quaternion.identity; ghost.localScale = Vector3.one;
                float gy = 0.5f * T, dw = 0.06f, dh = 0.03f, dxl = 0.35f * W, dzl = 0.35f * L;
                Part(ghost, "Dash_0", new Vector3(-0.25f * W, gy, 0.5f * L), new Vector3(dxl, dh, dw), 0f);
                Part(ghost, "Dash_1", new Vector3(0.25f * W, gy, 0.5f * L), new Vector3(dxl, dh, dw), 0f);
                Part(ghost, "Dash_2", new Vector3(-0.25f * W, gy, -0.5f * L), new Vector3(dxl, dh, dw), 0f);
                Part(ghost, "Dash_3", new Vector3(0.25f * W, gy, -0.5f * L), new Vector3(dxl, dh, dw), 0f);
                Part(ghost, "Dash_4", new Vector3(0.5f * W, gy, -0.25f * L), new Vector3(dw, dh, dzl), 0f);
                Part(ghost, "Dash_5", new Vector3(0.5f * W, gy, 0.25f * L), new Vector3(dw, dh, dzl), 0f);
                Part(ghost, "Dash_6", new Vector3(-0.5f * W, gy, -0.25f * L), new Vector3(dw, dh, dzl), 0f);
                Part(ghost, "Dash_7", new Vector3(-0.5f * W, gy, 0.25f * L), new Vector3(dw, dh, dzl), 0f);

                Part(root, "BlockedMarker", new Vector3(0f, 0.5f * T + 1.2f, 0f), new Vector3(0.3f, 0.3f, 0.3f), 45f);
            }
            for (int c = 0; c < transform.childCount; c++)
            {
                var ch = transform.GetChild(c);
                if (!ch.name.StartsWith(TilePrefix) || used.Contains(ch)) continue;
                if (ch.gameObject.activeSelf)
                {
                    ch.gameObject.SetActive(false);
                    Debug.LogWarning("[H15] " + name + ": " + ch.name + " is not in the tile list any more; deactivated (delete it in the prefab).", this);
                }
            }
        }

        static Transform Child(Transform parent, string childName)
        {
            var t = parent.Find(childName);
            if (t != null) return t;
            var go = new GameObject(childName);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        /// <summary>A cube primitive WITHOUT collider (visual only), found or created, placed in parent space.</summary>
        static Transform Part(Transform parent, string partName, Vector3 localPos, Vector3 localScale, float yaw)
        {
            var t = parent.Find(partName);
            if (t == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = partName;
                var col = go.GetComponent<Collider>();
                if (col != null) DestroyImmediate(col);   // immediate: a visual part must never exist with a collider, not even for a frame
                go.transform.SetParent(parent, false);
                t = go.transform;
            }
            else
            {
                var stray = t.GetComponent<Collider>();
                if (stray != null) DestroyImmediate(stray);
            }
            t.localPosition = localPos;
            t.localRotation = Quaternion.Euler(0f, yaw, 0f);
            t.localScale = localScale;
            return t;
        }

        void CacheRuntime()
        {
            var list = new List<TileRt>();
            for (int i = 0; i < tiles.Length; i++)
            {
                var spec = tiles[i];
                var root = transform.Find(TilePrefix + spec.id);
                if (root == null) continue;
                var t = new TileRt { index = list.Count, spec = spec, root = root, body = root.GetComponent<BoxCollider>() };
                t.visual = root.Find("Visual");
                t.slab = R(t.visual, "Slab");
                t.trim = new[] { R(t.visual, "Trim_0"), R(t.visual, "Trim_1"), R(t.visual, "Trim_2"), R(t.visual, "Trim_3") };
                t.chevrons = new[] { R(t.visual, "Chevron_0"), R(t.visual, "Chevron_1") };
                t.cracks = new[] { R(t.visual, "Crack_0"), R(t.visual, "Crack_1"), R(t.visual, "Crack_2") };
                var g = root.Find("Ghost");
                t.ghost = g != null ? g.gameObject : null;
                var b = root.Find("BlockedMarker");
                t.blockedMarker = b != null ? b.gameObject : null;
                if (t.body != null) t.body.enabled = true;
                list.Add(t);
            }
            rt = list.ToArray();
        }

        static Renderer R(Transform parent, string n)
        {
            if (parent == null) return null;
            var t = parent.Find(n);
            return t != null ? t.GetComponent<Renderer>() : null;
        }

        // ------------------------------------------------------------------ materials
        static Material MakeMaterial(string matName, Color c, bool emissive, float alpha = 1f)
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) return null;
            var m = new Material(sh) { name = matName, hideFlags = HideFlags.DontSave };
            c.a = alpha;
            m.SetColor("_BaseColor", c);
            if (emissive)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", new Color(c.r, c.g, c.b) * 0.9f);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            if (alpha < 1f)
            {
                // URP Lit transparent (alpha blend): not walkable-looking ghost fill
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)RenderQueue.Transparent;
            }
            return m;
        }

        void CreateRuntimeMaterials()
        {
            if (matSlab != null) return;
            mpb = new MaterialPropertyBlock();
            matSlab = MakeMaterial("H15_Slab (runtime)", Neutral, false);
            matTrim = MakeMaterial("H15_Trim (runtime)", Yellow, true);
            matChevron = MakeMaterial("H15_Chevron (runtime)", Yellow, true);
            matCrack = MakeMaterial("H15_Crack (runtime)", CrackDark, false);
            matGhost = MakeMaterial("H15_Ghost (runtime)", GhostWhite, true);
            matRestoring = MakeMaterial("H15_Restoring (runtime)", GhostWhite, true, 0.3f);
            matBlocked = MakeMaterial("H15_Blocked (runtime)", Amber, true);
            for (int i = 0; i < rt.Length; i++)
            {
                var t = rt[i];
                Set(t.slab, matSlab);
                foreach (var r in t.trim) Set(r, matTrim);
                foreach (var r in t.chevrons) Set(r, matChevron);
                foreach (var r in t.cracks) Set(r, matCrack);
                if (t.ghost != null) foreach (var r in t.ghost.GetComponentsInChildren<Renderer>(true)) Set(r, matGhost);
                if (t.blockedMarker != null) Set(t.blockedMarker.GetComponent<Renderer>(), matBlocked);
            }
        }

        static void Set(Renderer r, Material m)
        {
            if (r == null || m == null) return;
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }

        void DestroyRuntimeMaterials()
        {
            foreach (var m in new[] { matSlab, matTrim, matChevron, matCrack, matGhost, matRestoring, matBlocked })
                if (m != null) Destroy(m);
            matSlab = matTrim = matChevron = matCrack = matGhost = matRestoring = matBlocked = null;
        }

        // ------------------------------------------------------------------ telegraph
        static void Show(Renderer r, bool on) { if (r != null && r.gameObject.activeSelf != on) r.gameObject.SetActive(on); }
        static void Show(GameObject g, bool on) { if (g != null && g.activeSelf != on) g.SetActive(on); }

        /// <summary>Discrete per-state visual. The "solid visual" (slab with the opaque material + trim + chevrons) exists iff the collider does.</summary>
        void ApplyVisual(TileRt t)
        {
            var s = t.m.State;
            bool solid = t.m.Solid;
            float T = Mathf.Clamp(tileThickness, 0.2f, 1f);
            Show(t.slab, solid || s == CrumbleTileState.Restoring);
            if (t.slab != null)
            {
                if (solid && matSlab != null && t.slab.sharedMaterial != matSlab) t.slab.sharedMaterial = matSlab;
                if (!solid && matRestoring != null && t.slab.sharedMaterial != matRestoring) t.slab.sharedMaterial = matRestoring;
                var sc = t.slab.transform.localScale;
                t.slab.transform.localScale = new Vector3(sc.x, solid ? T : Mathf.Max(0.04f, T * (float)t.m.Progress), sc.z);
            }
            foreach (var r in t.trim) Show(r, solid);
            foreach (var r in t.chevrons) Show(r, solid);
            for (int i = 0; i < t.cracks.Length; i++) Show(t.cracks[i], s == CrumbleTileState.Cracking && i == 0);
            Show(t.ghost, !solid);
            Show(t.blockedMarker, s == CrumbleTileState.Blocked);
            if (s != CrumbleTileState.Cracking && t.visual != null) t.visual.localRotation = Quaternion.identity;
            TintTrim(t, s == CrumbleTileState.Cracking ? Color.Lerp(Yellow, Red, (float)t.m.Progress) : Yellow);
            t.visualSolid = solid;
        }

        void TintTrim(TileRt t, Color c)
        {
            if (mpb == null) return;
            mpb.SetColor("_BaseColor", c);
            mpb.SetColor("_EmissionColor", c * 0.9f);
            foreach (var r in t.trim) if (r != null) r.SetPropertyBlock(mpb);
        }

        bool ReduceMotion()
        {
            if (!comfortSearched) { comfortSearched = true; comfort = FindAnyObjectByType<ComfortSettingsService>(); }
            return comfort != null && comfort.ReduceMotion;
        }

        /// <summary>Continuous cues: trim yellow→red ramp, crack lines in 3 stages, wobble (visual only, ≤ 2 Hz), restoring fill.</summary>
        void AnimateVisuals()
        {
            bool wobble = crackWobble && !paused && !ReduceMotion();
            float T = Mathf.Clamp(tileThickness, 0.2f, 1f);
            for (int i = 0; i < rt.Length; i++)
            {
                var t = rt[i];
                float p = (float)t.m.Progress;
                if (t.m.State == CrumbleTileState.Cracking)
                {
                    TintTrim(t, Color.Lerp(Yellow, Red, p));
                    int stage = p < 0.33f ? 1 : p < 0.66f ? 2 : 3;
                    for (int c = 0; c < t.cracks.Length; c++) Show(t.cracks[c], c < stage);
                    if (t.visual != null)
                    {
                        float a = wobble ? Mathf.Clamp(wobbleDegrees, 0f, 3f) * Mathf.Sin(2f * Mathf.PI * Mathf.Clamp(wobbleHz, 0.5f, 2f) * Time.time) : 0f;
                        t.visual.localRotation = Quaternion.Euler(a, 0f, 0.6f * a);
                    }
                }
                else if (t.m.State == CrumbleTileState.Restoring && t.slab != null)
                {
                    var sc = t.slab.transform.localScale;
                    t.slab.transform.localScale = new Vector3(sc.x, Mathf.Max(0.04f, T * p), sc.z);
                }
            }
        }

        // ------------------------------------------------------------------ gizmos (H15.P15)
        void OnDrawGizmos()
        {
            if (!drawGizmos || tiles == null) return;
            float T = Mathf.Clamp(tileThickness, 0.2f, 1f);
            float below = Mathf.Clamp(occupancyBelow, 0.4f, 3f), above = Mathf.Clamp(occupancyHeight, 2.1f, 3.5f);
            float margin = Mathf.Clamp(occupancyMargin, 0.05f, 0.3f), slab = Mathf.Clamp(contactSlabHeight, 0.2f, 0.5f);
            for (int i = 0; i < tiles.Length; i++)
            {
                var s = tiles[i];
                if (s == null) continue;
                bool solid = true;
                if (runtimeReady && i < rt.Length) solid = rt[i].m.Solid;
                Gizmos.matrix = transform.localToWorldMatrix * Matrix4x4.TRS(s.localTop - new Vector3(0f, 0.5f * T, 0f), Quaternion.Euler(0f, s.yaw, 0f), Vector3.one);
                Gizmos.color = solid ? new Color(0.1f, 0.9f, 0.2f, 0.9f) : new Color(0.95f, 0.15f, 0.1f, 0.9f);
                Gizmos.DrawWireCube(Vector3.zero, new Vector3(s.size.x, T, s.size.y));
                Gizmos.color = new Color(1f, 0.82f, 0.25f, 0.5f);
                Gizmos.DrawWireCube(new Vector3(0f, 0.5f * T + 0.5f * (slab - 0.05f), 0f), new Vector3(s.size.x, slab + 0.05f, s.size.y));
                Gizmos.color = solid ? new Color(0.13f, 0.83f, 0.93f, 0.15f) : new Color(0.13f, 0.83f, 0.93f, 0.8f);
                float bottom = -0.5f * T - below, top = 0.5f * T + above;
                Gizmos.DrawWireCube(new Vector3(0f, 0.5f * (bottom + top), 0f), new Vector3(s.size.x + 2f * margin, top - bottom, s.size.y + 2f * margin));
            }
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
