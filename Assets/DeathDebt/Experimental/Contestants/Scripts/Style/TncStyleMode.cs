using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-007 P06A — the scene's visual style switch (HCD Plan Revision §3: the colourful indoor game-show look is the NPC-007
    /// target; the gritty Death Debt treatment must stay recoverable). Presentation only: no collider, rule or navigation is touched.
    /// <list type="bullet">
    /// <item><b>GameShow</b> (default): at Awake, before any course root is shown, it disables every "DD_Dressing (generated)" /
    /// "DD_ART03_Dressing (generated)" object, enables every "GS_* (generated)" object, and swaps the gritty-skinned shared L02_*
    /// materials for game-show COPIES built from <see cref="overrides"/> (the recorded original colours + palette) — the material
    /// assets themselves are never written. Studio ambient, fog and camera background are set for the session.</item>
    /// <item><b>Gritty</b>: does nothing except hide the GS dressing, so the scene looks exactly as the NPC-006 baseline.</item>
    /// </list>
    /// Built and configured by Editor/Npc007GameShowStyle (menu Death Debt ▸ TNC-NPC-007 ▸ Game-Show Style). All values TEMP.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public class TncStyleMode : MonoBehaviour
    {
        public enum Mode { GameShow = 0, Gritty = 1 }
        public Mode mode = Mode.GameShow;

        [Serializable] public struct MatOverride { public Material source; public Color color; public float smoothness; public Color emission; }
        [Tooltip("Gritty-skinned shared material → game-show colour (copies are made at runtime; assets are never modified).")]
        public List<MatOverride> overrides = new List<MatOverride>();
        [Serializable] public struct NameOverride { public string objectName; public Material material; }
        [Tooltip("GameObjects with exactly this name (course side walls 'Wall' → orange padding, REF-01/03/08) get this material (presentation only).")]
        public List<NameOverride> nameOverrides = new List<NameOverride>();
        [Tooltip("GameObjects with exactly these names are hidden in GameShow (replaced by NPC-007 presentation, e.g. the old pen sign).")]
        public List<string> hideNames = new List<string>();
        [Tooltip("Procedural studio audio (TncCompetitionAudio) + music bed in GameShow mode.")]
        public bool audio = true;
        [Tooltip("REF-10 game-show HUD layout (hides duplicate HUD panels).")]
        public bool hud = true;

        [Header("Studio atmosphere (GameShow)")]
        public Color ambient = new Color(0.46f, 0.44f, 0.62f);
        public bool fog = true;
        public Color fogColor = new Color(0.14f, 0.137f, 0.31f);
        public float fogStart = 45f, fogEnd = 98f;
        public Color cameraBackground = new Color(0.141f, 0.137f, 0.31f);

        public static Mode Current { get; private set; } = Mode.Gritty;
        static TncStyleMode active;
        public int SwappedRenderers { get; private set; }

        /// <summary>Called by Level02Controller after it applied a course's own (gritty) atmosphere: re-applies the studio look.</summary>
        public static void ApplyCourseAtmosphere(Camera cam)
        {
            if (active == null || active.mode != Mode.GameShow) return;
            active.ApplyAtmosphere();
            if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = active.cameraBackground; }
        }

        void ApplyAtmosphere()
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = ambient;
            RenderSettings.fog = fog;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = fogStart;
            RenderSettings.fogEndDistance = fogEnd;
        }

        void OnDestroy() { if (active == this) { active = null; Current = Mode.Gritty; } }

        void Awake()
        {
            Current = mode;
            active = this;
            var scene = gameObject.scene;
            var all = new List<Transform>();
            foreach (var r in scene.GetRootGameObjects()) all.AddRange(r.GetComponentsInChildren<Transform>(true));
            bool gs = mode == Mode.GameShow;
            foreach (var t in all)
            {
                if (t == null) continue;
                string n = t.name;
                if (n.StartsWith("GS_", StringComparison.Ordinal) && n.EndsWith("(generated)", StringComparison.Ordinal)) t.gameObject.SetActive(gs);
                else if (gs && n.StartsWith("DD_", StringComparison.Ordinal) && n.EndsWith("(generated)", StringComparison.Ordinal)) t.gameObject.SetActive(false);
                else if (gs && hideNames.Contains(n)) t.gameObject.SetActive(false);
            }
            if (!gs) return;
            if (audio) { var au = TncCompetitionAudio.Ensure(); if (au != null) { au.Prewarm(); TncCompetitionAudio.SetMusic(true); } }
            if (hud) TncGameShowHud.Ensure();

            var map = new Dictionary<Material, Material>();
            foreach (var o in overrides)
            {
                if (o.source == null || map.ContainsKey(o.source)) continue;
                var m = new Material(o.source) { name = o.source.name + " (GameShow)" };
                m.SetColor("_BaseColor", o.color);
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", o.smoothness);
                if (o.emission.maxColorComponent > 0f && m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", o.emission); }
                map[o.source] = m;
            }
            int swapped = 0;
            foreach (var t in all)
            {
                if (t == null) continue;
                var r = t.GetComponent<Renderer>();
                if (r == null) continue;
                bool named = false;
                foreach (var no in nameOverrides)
                    if (no.material != null && t.name == no.objectName)
                    { var arr = r.sharedMaterials; for (int k = 0; k < arr.Length; k++) arr[k] = no.material; r.sharedMaterials = arr; swapped++; named = true; break; }
                if (named) continue;
                var mats = r.sharedMaterials; bool any = false;
                for (int i = 0; i < mats.Length; i++) if (mats[i] != null && map.TryGetValue(mats[i], out var rep)) { mats[i] = rep; any = true; }
                if (any) { r.sharedMaterials = mats; swapped++; }
            }
            SwappedRenderers = swapped;
            ApplyAtmosphere();
            foreach (var cam in FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (cam.clearFlags == CameraClearFlags.SolidColor) cam.backgroundColor = cameraBackground;
            Debug.Log($"[NPC007] style GameShow: {map.Count} materials, {swapped} renderers swapped (copies; assets untouched)");
        }
    }
}
