using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental.Editor
{
    /// <summary>
    /// Image capture for the Character Lab gallery (PNGs are written outside the repo).
    /// <see cref="CaptureGallery"/> runs in Play Mode in the Character Lab scene, so the real Animator drives every pose:
    /// per candidate front/side/rear views, a four-frame idle strip, and first-person look-downs through the real
    /// PlayerCamera with the candidate worn under Player/PlayerBody. <see cref="Survey"/> is an edit-mode bind-pose overview.
    /// </summary>
    public static class CharacterLabCapture
    {
        public static void RenderToPng(Camera cam, string path, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            var request = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, request))
                RenderPipeline.SubmitRenderRequest(cam, request);
            else
            {
                cam.targetTexture = rt;
                cam.Render();
                cam.targetTexture = null;
            }
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        static Camera TempCamera(float fov)
        {
            var cam = new GameObject("CaptureCamera").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.11f, 0.13f);
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.05f;
            return cam;
        }

        static void PoseIdle(Animator a, float normalizedTime)
        {
            a.Play("Idle", 0, normalizedTime);
            a.Update(0f);
        }

        /// <summary>Facing from the shoulder line: cross(right − left shoulder, up). 1 = same as the player, −1 = backwards.</summary>
        public static Vector3 BodyForward(Animator a)
        {
            var l = a.GetBoneTransform(HumanBodyBones.LeftUpperArm).position;
            var r = a.GetBoneTransform(HumanBodyBones.RightUpperArm).position;
            return Vector3.Cross(r - l, Vector3.up).normalized;
        }

        static void SetVisible(GameObject go, bool visible)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.enabled = visible;
        }

        /// <summary>Play Mode only. Returns a per-candidate report of the first-person head treatment.</summary>
        public static string CaptureGallery(string outDir, float[] pitchesDown)
        {
            if (!EditorApplication.isPlaying) return "ERROR: enter Play Mode in the Character Lab scene first.";
            var report = new StringBuilder();
            var lineup = GameObject.Find("Lineup").transform;
            var cam = TempCamera(28f);

            for (int i = 0; i < lineup.childCount; i++)
            {
                var c = lineup.GetChild(i);
                string id = c.name.Split('_')[0];
                for (int j = 0; j < lineup.childCount; j++) SetVisible(lineup.GetChild(j).gameObject, j == i);
                var a = c.GetComponentInChildren<Animator>();
                PoseIdle(a, 0f);
                var p = c.position;
                (string view, Vector3 dir)[] views = { ("front", c.forward), ("side", c.right), ("rear", -c.forward) };
                foreach (var (view, dir) in views)
                {
                    cam.transform.position = p + dir * 4.2f + Vector3.up * 0.95f;
                    cam.transform.LookAt(p + Vector3.up * 0.9f);
                    RenderToPng(cam, Path.Combine(outDir, $"{id}_{view}.png"), 600, 900);
                }
                for (int k = 0; k < 4; k++)
                {
                    PoseIdle(a, k / 4f);
                    cam.transform.position = p + c.right * 2.4f + Vector3.up * 1.2f;
                    cam.transform.LookAt(p + Vector3.up * 1.0f);
                    RenderToPng(cam, Path.Combine(outDir, $"{id}_idle{k}.png"), 400, 500);
                }
            }
            for (int j = 0; j < lineup.childCount; j++) SetVisible(lineup.GetChild(j).gameObject, true);
            cam.fieldOfView = 50f;
            cam.transform.position = new Vector3(0f, 1.2f, -9.5f);
            cam.transform.LookAt(new Vector3(0f, 0.9f, 3f));
            foreach (Transform c in lineup) PoseIdle(c.GetComponentInChildren<Animator>(), 0.3f);
            RenderToPng(cam, Path.Combine(outDir, "lineup.png"), 2400, 900);
            Object.Destroy(cam.gameObject);

            // First person: the lineup is hidden and each candidate is worn in turn under Player/PlayerBody.
            SetVisible(lineup.gameObject, false);
            var lab = Object.FindFirstObjectByType<CharacterLabController>();
            var rig = Object.FindFirstObjectByType<CameraComfortController>();
            var playerCam = rig.GetComponent<Camera>();
            for (int i = 0; i < lab.candidates.Length; i++)
            {
                lab.Wear(i);
                var body = lab.Current;
                body.EnableFirstPerson(); // Start() would do this next frame
                PoseIdle(body.animator, 0f);
                string id = lab.candidateIds[i].Split(' ')[0];
                foreach (float down in pitchesDown)
                {
                    rig.transform.localRotation = Quaternion.Euler(down, 0f, 0f); // same pose CameraComfortController applies
                    RenderToPng(playerCam, Path.Combine(outDir, $"{id}_fp_down{down:0}.png"), 1280, 720);
                }
                var smrs = body.animator.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var head = body.animator.GetBoneTransform(HumanBodyBones.Head);
                report.AppendLine($"{id}: headProxy={body.HeadProxy != null} shadowCopies={body.ShadowCopyCount} " +
                    $"visibleShadowOff={smrs.Count(s => s.shadowCastingMode == ShadowCastingMode.Off)} " +
                    $"shadowsOnly={smrs.Count(s => s.shadowCastingMode == ShadowCastingMode.ShadowsOnly)} " +
                    $"headBoneY={head.position.y:0.00} eyeY={rig.transform.position.y:0.00} fitScale={body.FitScale:0.00} " +
                    $"fittedHeight={CharacterLabBuilder.TargetHeight * body.FitScale:0.00}m " +
                    $"bodyFwdDot={Vector3.Dot(BodyForward(body.animator), lab.bodySlot.forward):0.00}");
            }
            lab.Wear(0);
            SetVisible(lineup.gameObject, true);
            return report.ToString();
        }

        /// <summary>Edit-mode overview of imported models in bind pose, for candidate curation.</summary>
        public static void Survey(string outPath, (string model, string texture)[] entries, float spacing = 1.1f)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var key = new GameObject("Key").AddComponent<Light>();
            key.type = LightType.Directional;
            key.transform.rotation = Quaternion.Euler(35f, 160f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);
            for (int i = 0; i < entries.Length; i++)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(entries[i].model));
                float h = CharacterLabBuilder.MeasureHeight(go);
                go.transform.localScale = Vector3.one * (CharacterLabBuilder.TargetHeight / h);
                go.transform.SetPositionAndRotation(new Vector3((i - (entries.Length - 1) * 0.5f) * spacing, 0f, 0f), Quaternion.Euler(0f, 180f, 0f));
                var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(entries[i].texture));
                foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>()) r.sharedMaterial = m;
            }
            var cam = TempCamera(20f);
            float width = entries.Length * spacing;
            cam.transform.position = new Vector3(0f, 0.95f, -(width * 0.5f) / Mathf.Tan(10f * Mathf.Deg2Rad) * 0.62f);
            cam.transform.LookAt(new Vector3(0f, 0.9f, 0f));
            RenderToPng(cam, outPath, 2400, 700);
        }
    }
}
