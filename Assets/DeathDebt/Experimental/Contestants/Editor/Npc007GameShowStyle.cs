using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeathDebt.Experimental.Contestants;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-007 P06A — game-show studio presentation for the NPC experiment scene (HCD Plan Revision §4, §6, §16).
    /// <list type="bullet">
    /// <item>Generates "GS_GameShow_Dressing (generated)" under the Stage 1 (NPC003_Level02) and Stage 2 (NPC005_Stage02) course roots
    /// and "GS_ART03_Dressing (generated)" under Environment: faceted indigo/purple studio walls with cyan light strips, overhead
    /// trusses with floodlight fixtures (Synty) + a few warm key spot lights (no shadows), broadcast cameras (Synty). Decorative only:
    /// every collider is removed; nothing gameplay-relevant is added or moved.</item>
    /// <item>Creates/updates the scene's <see cref="TncStyleMode"/> ("GS_StyleMode") with game-show colours for the gritty-skinned
    /// L02_* materials, built from the recorded originals (DeathDebtStyle/Generated/originals.json) — material assets are not changed.</item>
    /// <item>Idempotent: re-running replaces what it made. Gritty look = Set Mode ▸ Gritty (or remove the GS objects).</item>
    /// </list>
    /// </summary>
    public static partial class Npc003Level02Builder
    {
        const string GsTag = "GS_GameShow_Dressing (generated)";
        const string GsArtTag = "GS_ART03_Dressing (generated)";
        const string StudioProps = "Assets/DeathDebt/The Next Contestant Synty Export/Props/Prop Studio/";

        [MenuItem("Death Debt/TNC-NPC-007/Game-Show Style ▸ Apply (scene, saves)", priority = 20)]
        static void GsApplyMenu() => Debug.Log(ApplyGameShowStyle(true));
        [MenuItem("Death Debt/TNC-NPC-007/Game-Show Style ▸ Set Mode Gritty (saves)", priority = 21)]
        static void GsGrittyMenu() => Debug.Log(SetStyleMode(TncStyleMode.Mode.Gritty));
        [MenuItem("Death Debt/TNC-NPC-007/Game-Show Style ▸ Set Mode GameShow (saves)", priority = 22)]
        static void GsShowMenu() => Debug.Log(SetStyleMode(TncStyleMode.Mode.GameShow));

        static Material GsMat(string name, Color c, float smooth = 0.3f) => Mat("GS_" + name, c, smooth);
        static Color Hex(string h) { ColorUtility.TryParseHtmlString(h, out var c); return c; }

        public static string SetStyleMode(TncStyleMode.Mode mode)
        {
            var scene = EditorSceneManager.GetActiveScene();
            var sm = Object.FindFirstObjectByType<TncStyleMode>(FindObjectsInactive.Include);
            if (sm == null) return "[NPC007] no TncStyleMode in the scene — run Apply first";
            Undo.RecordObject(sm, "style mode"); sm.mode = mode; EditorUtility.SetDirty(sm);
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            return $"[NPC007] style mode = {mode} (scene saved)";
        }

        /// <summary>CP1r1 (visual eval L-01 / §6.4): world titles that stack in the start sightline. The HUD and the stage intro carry
        /// the stage name in the game-show profile; module names and the "?" door cues stay (wayfinding / gameplay). Gritty unchanged.</summary>
        public static readonly string[] ExtraHiddenSigns =
        {
            "Sign: LEVEL 2 · MODULAR SURVIVAL", "Sign: NEXT LEVEL OPENING!", "Sign: FINAL AREA",
            "Sign: STAGE 2 · THE OBSTACLE TRACK", "Sign: GET READY!",
        };

        public static string ApplyGameShowStyle(bool save)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != Npc001SceneBuilder.ScenePath) return $"[NPC007] REFUSED: active scene is '{scene.path}'.";
            if (EditorApplication.isPlaying) return "[NPC007] REFUSED: exit Play Mode first.";
            var sb = new StringBuilder("[NPC007] Game-Show Style\n");
            var indigo = GsMat("Indigo", Hex("#24234F"), 0.2f);
            var purple = GsMat("Purple", Hex("#483787"), 0.2f);
            var steel = GsMat("Steel", Hex("#353B4C"), 0.55f);
            var cyan = UnlitMat("GS_CyanGlow", new Color(0f, 0.835f, 0.96f) * 2.2f);
            var warm = UnlitMat("GS_WarmGlow", new Color(1f, 0.86f, 0.62f) * 2.6f);
            var spot = AssetDatabase.LoadAssetAtPath<GameObject>(StudioProps + "SM_Prop_Spotlight_01 Variant.prefab");
            var cam1 = AssetDatabase.LoadAssetAtPath<GameObject>(StudioProps + "SM_Prop_Camera_01 Variant.prefab");
            var cam3 = AssetDatabase.LoadAssetAtPath<GameObject>(StudioProps + "SM_Prop_Camera_03 Variant.prefab");
            sb.AppendLine($"  props: spotlight {(spot != null)}, camera01 {(cam1 != null)}, camera03 {(cam3 != null)}");

            foreach (var rootName in new[] { "NPC003_Level02", "NPC005_Stage02", "NPC008_Race1", "NPC008_Race2", "NPC008_Race3" }) // TNC-A7: + the A7 races
            {
                var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == rootName);
                if (root == null) { sb.AppendLine($"  {rootName}: not in scene"); continue; }
                var old = root.transform.Find(GsTag);
                if (old != null) Object.DestroyImmediate(old.gameObject);
                // gameplay bounds: renderers above the pit floor, excluding audience and earlier dressing
                Bounds b = default; bool any = false;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.bounds.max.y < -2f) continue;
                    string p = PathOf(r.transform);
                    if (p.Contains("Audience") || p.Contains("DD_Dressing") || p.Contains("GS_")) continue;
                    if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
                }
                if (!any) continue;
                var g = new GameObject(GsTag).transform;
                g.SetParent(root.transform, false); g.position = Vector3.zero;
                bool adaptive = rootName.StartsWith("NPC008"); // TNC-A7: raised courses (45° ramp crest 25.8 m): walls and trusses clear the local top; older roots unchanged
                float x0 = b.min.x - 10f, x1 = b.max.x + 10f, z0 = b.min.z - 22f, z1 = b.max.z + 10f, y0 = -16f, y1 = adaptive ? Mathf.Max(22f, b.max.y + 8f) : 22f; // start wall well behind the start pad (overview and 3P cameras)
                // faceted side walls (6 m panels, alternating ±8° yaw and colour) + two cyan strips
                foreach (float side in new[] { -1f, 1f })
                {
                    float x = side < 0 ? x0 : x1;
                    int i = 0;
                    for (float z = z0; z < z1; z += 6f, i++)
                    {
                        var w = Box(g, "Studio wall", new Vector3(x, (y0 + y1) * 0.5f, z + 3f), new Vector3(0.6f, y1 - y0, 6.1f), i % 2 == 0 ? indigo : purple, false, Quaternion.Euler(0f, (i % 2 == 0 ? 8f : -8f), 0f));
                        w.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    }
                    foreach (float y in new[] { 6f, 13f })
                        Box(g, "Cyan strip", new Vector3(x - side * 0.4f, y, (z0 + z1) * 0.5f), new Vector3(0.12f, 0.25f, z1 - z0), cyan, false);
                    for (float z = z0 + 9f; z < z1; z += 18f)
                        Box(g, "Cyan chevron", new Vector3(x - side * 0.4f, 9.5f, z), new Vector3(0.12f, 1.6f, 1.6f), cyan, false, Quaternion.Euler(45f, 0f, 0f));
                }
                foreach (float z in new[] { z0, z1 })
                    for (int i = 0; i < Mathf.CeilToInt((x1 - x0) / 6f); i++)
                        Box(g, "Studio wall (end)", new Vector3(x0 + 3f + i * 6f, (y0 + y1) * 0.5f, z), new Vector3(6.1f, y1 - y0, 0.6f), i % 2 == 0 ? purple : indigo, false);
                // trusses every 24 m with fixtures and one warm key spot each
                float cx = b.center.x; int lights = 0, fixtures = 0;
                for (float z = b.min.z + 8f; z < b.max.z; z += 24f)
                {
                    float ty = adaptive ? Mathf.Max(20f, LocalTop(root, z, 12f) + 6f) : 20f;
                    var tr = Empty(g, "Truss", new Vector3(cx, ty, z)).transform;
                    float span = (b.max.x - b.min.x) + 10f;
                    Box(tr, "Chord top", new Vector3(0f, 0.35f, 0f), new Vector3(span, 0.18f, 0.18f), steel, false);
                    Box(tr, "Chord bottom", new Vector3(0f, -0.35f, 0f), new Vector3(span, 0.18f, 0.18f), steel, false);
                    for (float sx = -span * 0.5f; sx < span * 0.5f; sx += 1.2f)
                        Box(tr, "Lattice", new Vector3(sx + 0.3f, 0f, 0f), new Vector3(0.08f, 0.9f, 0.08f), steel, false, Quaternion.Euler(0f, 0f, 35f));
                    Box(tr, "Light bar", new Vector3(0f, -0.5f, 0f), new Vector3(span * 0.9f, 0.06f, 0.12f), cyan, false);
                    for (int k = -2; k <= 2; k++)
                    {
                        var fx = spot != null ? (GameObject)PrefabUtility.InstantiatePrefab(spot, tr) : null;
                        if (fx == null) { fx = Box(tr, "Fixture", Vector3.zero, new Vector3(0.6f, 0.6f, 0.8f), steel, false); }
                        fx.transform.localPosition = new Vector3(k * span * 0.18f, -0.9f, 0f);
                        fx.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                        foreach (var c in fx.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                        Box(fx.transform, "Lens glow", new Vector3(0f, 0f, 0.45f), new Vector3(0.45f, 0.45f, 0.05f), warm, false);
                        fixtures++;
                    }
                    var lg = Empty(tr, "Key spot (warm)", new Vector3(0f, -1f, 0f));
                    lg.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    var l = lg.AddComponent<Light>(); l.type = LightType.Spot; l.range = 36f + (ty - 20f); l.spotAngle = 80f; l.intensity = 18f; l.color = Hex("#FFE3B8"); l.shadows = LightShadows.None;
                    lights++;
                }
                // broadcast cameras along the sides (between the stands), facing the course
                int cams = 0;
                for (float z = b.min.z + 14f; z < b.max.z - 6f; z += 30f, cams++)
                {
                    float side = cams % 2 == 0 ? -1f : 1f;
                    var pf = cams % 2 == 0 ? cam1 : cam3;
                    var pos = new Vector3(cx + side * ((b.max.x - b.min.x) * 0.5f + 2.5f), 0f, z);
                    var c = pf != null ? (GameObject)PrefabUtility.InstantiatePrefab(pf, g) : Box(g, "Camera (primitive)", Vector3.zero, new Vector3(0.6f, 0.6f, 1f), steel, false);
                    c.transform.position = pos; c.transform.rotation = Quaternion.LookRotation(new Vector3(-side, 0f, 0.3f));
                    foreach (var col in c.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
                }
                foreach (var col in g.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
                sb.AppendLine($"  {rootName}: walls x {x0:0}–{x1:0}, z {z0:0}–{z1:0}; {lights} key spots, {fixtures} fixtures, {cams} cameras");
            }

            // ART03 (Stage 3 arena at the origin): ring truss with fixtures, 4 cameras, cyan ring
            var env = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Environment");
            if (env != null)
            {
                var old = env.transform.Find(GsArtTag); if (old != null) Object.DestroyImmediate(old.gameObject);
                var a = new GameObject(GsArtTag).transform; a.SetParent(env.transform, false);
                const float R = 11.5f, Y = 11.8f;
                for (int i = 0; i < 12; i++)
                {
                    float a0 = i / 12f * Mathf.PI * 2f, a1 = (i + 1) / 12f * Mathf.PI * 2f;
                    var p0 = new Vector3(Mathf.Sin(a0), 0f, Mathf.Cos(a0)) * R; var p1 = new Vector3(Mathf.Sin(a1), 0f, Mathf.Cos(a1)) * R;
                    var mid = (p0 + p1) * 0.5f + Vector3.up * Y; var dir = p1 - p0;
                    Box(a, "Ring truss", mid, new Vector3(0.3f, 0.3f, dir.magnitude), steel, false, Quaternion.LookRotation(dir));
                    Box(a, "Ring light bar", mid - Vector3.up * 0.25f, new Vector3(0.08f, 0.06f, dir.magnitude), cyan, false, Quaternion.LookRotation(dir));
                    if (i % 2 == 0 && spot != null)
                    {
                        var fx = (GameObject)PrefabUtility.InstantiatePrefab(spot, a);
                        fx.transform.position = mid - Vector3.up * 0.6f; fx.transform.rotation = Quaternion.LookRotation((Vector3.zero - mid).normalized);
                        foreach (var c in fx.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                    }
                }
                for (int i = 0; i < 4; i++)
                {
                    var pf = i % 2 == 0 ? cam1 : cam3; if (pf == null) continue;
                    float ang = (45f + i * 90f) * Mathf.Deg2Rad;
                    var c = (GameObject)PrefabUtility.InstantiatePrefab(pf, a);
                    c.transform.position = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * 12.4f;
                    c.transform.rotation = Quaternion.LookRotation(-c.transform.position);
                    foreach (var col in c.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
                }
                // studio panels covering the dark brick arena wall (inside face, collider-free), with two cyan strips
                for (int i = 0; i < 24; i++)
                {
                    float ang = (i + 0.5f) / 24f * Mathf.PI * 2f;
                    var p = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * 12.75f;
                    var rot = Quaternion.LookRotation(-p.normalized) * Quaternion.Euler(0f, i % 2 == 0 ? 6f : -6f, 0f);
                    var w = Box(a, "Studio panel", p + Vector3.up * 3.6f, new Vector3(3.5f, 7.2f, 0.12f), i % 2 == 0 ? indigo : purple, false, rot);
                    w.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    foreach (float y in new[] { 2.4f, 6.2f })
                        Box(a, "Cyan strip", p * 0.992f + Vector3.up * y, new Vector3(3.5f, 0.12f, 0.05f), cyan, false, rot);
                }
                var key = Empty(a, "ART03 key spot (warm)", new Vector3(0f, 14f, 0f));
                key.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                var kl = key.AddComponent<Light>(); kl.type = LightType.Spot; kl.range = 30f; kl.spotAngle = 110f; kl.intensity = 14f; kl.color = Hex("#FFE3B8"); kl.shadows = LightShadows.None;
                foreach (var col in a.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
                sb.AppendLine("  ART03: ring truss r 11.5 m at y 11.8 with fixtures + cyan ring, 4 broadcast cameras, 1 warm key spot");
            }

            // style switch with material overrides from the recorded originals
            var smGo = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "GS_StyleMode");
            if (smGo == null) { smGo = new GameObject("GS_StyleMode"); SceneManager_Move(smGo, scene); }
            var sm = smGo.GetComponent<TncStyleMode>() ?? smGo.AddComponent<TncStyleMode>();
            sm.overrides = BuildOverrides(out int nOv);
            sm.nameOverrides = new List<TncStyleMode.NameOverride> { new TncStyleMode.NameOverride { objectName = "Wall", material = GsMat("Padding", Hex("#FF7419"), 0.35f) } };
            sm.hideNames = new List<string> { "Sign: QUALIFIED" };
            sm.hideNames.AddRange(ExtraHiddenSigns);
            sm.mode = TncStyleMode.Mode.GameShow;
            EditorUtility.SetDirty(sm);
            sb.AppendLine($"  GS_StyleMode: mode GameShow, {nOv} material overrides (from originals.json + palette)");
            EditorSceneManager.MarkSceneDirty(scene);
            if (save) { EditorSceneManager.SaveScene(scene); sb.AppendLine("  scene saved"); }
            return sb.ToString();
        }

        static void SceneManager_Move(GameObject go, UnityEngine.SceneManagement.Scene s) => UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, s);

        [System.Serializable] class OrigItem { public string material; public Color color; public string baseMap; public float smoothness; }
        [System.Serializable] class OrigFile { public List<OrigItem> items = new List<OrigItem>(); }

        /// <summary>Original (pre-gritty) colours, nudged toward the HCD palette for the studio surfaces (TEMP).</summary>
        static List<TncStyleMode.MatOverride> BuildOverrides(out int n)
        {
            var list = new List<TncStyleMode.MatOverride>();
            var path = "Assets/DeathDebt/Experimental/Contestants/DeathDebtStyle/Generated/originals.json";
            var f = File.Exists(path) ? JsonUtility.FromJson<OrigFile>(File.ReadAllText(path)) : null;
            var palette = new Dictionary<string, Color>
            {
                { "L02_Orange", Hex("#FF7419") }, { "L02_Yellow", Hex("#FFD13B") }, { "L02_DeepPurple", Hex("#483787") },
                { "L02_Purple", Hex("#7A55D0") }, { "L02_Blue", Hex("#3A8DFF") }, { "L02_White", Hex("#EDEFF6") },
                { "L02_Abyss", Hex("#1B1A3C") }, { "L02_Red", Hex("#D52D48") },
            };
            if (f != null)
                foreach (var o in f.items)
                {
                    var m = AssetDatabase.LoadAssetAtPath<Material>(MaterialsDir + "/" + o.material + ".mat");
                    if (m == null) continue;
                    var c = palette.TryGetValue(o.material, out var pc) ? pc : o.color;
                    list.Add(new TncStyleMode.MatOverride { source = m, color = c, smoothness = Mathf.Max(o.smoothness, 0.3f) });
                }
            n = list.Count;
            return list;
        }

        /// <summary>TNC-A7: highest gameplay renderer top within ±<paramref name="halfZ"/> of <paramref name="z"/> (audience and dressing excluded).</summary>
        static float LocalTop(GameObject root, float z, float halfZ)
        {
            float top = 0f;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.bounds.max.z < z - halfZ || r.bounds.min.z > z + halfZ) continue;
                string p = PathOf(r.transform);
                if (p.Contains("Audience") || p.Contains("DD_Dressing") || p.Contains("GS_")) continue;
                top = Mathf.Max(top, r.bounds.max.y);
            }
            return top;
        }

        static string PathOf(Transform t) { var s = t.name; while (t.parent != null) { t = t.parent; s = t.name + "/" + s; } return s; }
    }
}
