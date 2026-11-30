using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-007 REF-04 / Workstream D — the qualification spectacle at a course's qualified pen. It is presentation only: every
    /// element is collider-free and it never changes who qualifies or when. <see cref="Level02Controller"/> is the only caller.
    /// <list type="bullet">
    /// <item>Finish arch: an orange frame with a yellow beam and lit bulbs, plus a yellow/black finish stripe at the pen mouth.</item>
    /// <item>Ribbon: a red ribbon across the mouth (no collider). Its halves swing away when the FIRST contestant qualifies, once per attempt.</item>
    /// <item>Confetti from both arch posts at every qualification event (bigger for 1st).</item>
    /// <item>Gold crown floating over the first finisher until the stage ends.</item>
    /// <item>World board: "1ST QUALIFIED #nn" and "k QUALIFIED", updated live.</item>
    /// </list>
    /// </summary>
    public class QualificationShow : MonoBehaviour
    {
        Level02Controller lv;
        Transform root, ribbonL, ribbonR, crown, crownTarget;
        /// <summary>TNC-A7 (opt-in): the first-finisher crown is not shown; TncA7Show puts a crown on the cash leader (slide 7).</summary>
        public static bool SuppressCrown;
        TextMesh boardTop, boardSub;
        float ribbonT = -1f;
        readonly List<(Transform t, Vector3 v, float life, float max)> bits = new List<(Transform, Vector3, float, float)>();
        static Material[] confettiMats;
        Material gold, red, orange, yellow, dark, cyan;

        public void ResetShow(Level02Controller owner, L02Module finish)
        {
            lv = owner;
            if (root == null) Build(finish);
            ribbonT = -1f;
            if (ribbonL != null) { ribbonL.localRotation = Quaternion.identity; ribbonR.localRotation = Quaternion.identity; ribbonL.gameObject.SetActive(true); ribbonR.gameObject.SetActive(true); }
            if (crown != null) crown.gameObject.SetActive(false);
            crownTarget = null;
            if (boardTop != null) { boardTop.text = "FINISH"; boardSub.text = "QUALIFY HERE — EVERYONE WHO FINISHES IN TIME QUALIFIES"; }
            foreach (var b in bits) if (b.t != null) Destroy(b.t.gameObject);
            bits.Clear();
        }

        public void StageEnded() { if (crown != null) crown.gameObject.SetActive(false); crownTarget = null; }

        static Material M(Color c, bool unlit)
        {
            var sh = Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
            var m = new Material(sh);
            m.SetColor("_BaseColor", c);
            return m;
        }

        void Build(L02Module finish)
        {
            gold = M(new Color(1f, 0.78f, 0.2f), false); red = M(new Color(0.84f, 0.12f, 0.2f), false); orange = M(new Color(1f, 0.455f, 0.098f), false);
            yellow = M(new Color(1f, 0.82f, 0.23f) * 1.8f, true); dark = M(new Color(0.08f, 0.08f, 0.12f), false); cyan = M(new Color(0f, 0.835f, 0.96f) * 2f, true);
            confettiMats = new[] { M(new Color(1f, 0.3f, 0.6f) * 1.5f, true), M(new Color(0.2f, 0.85f, 1f) * 1.5f, true), M(new Color(1f, 0.85f, 0.2f) * 1.5f, true), M(new Color(0.5f, 1f, 0.3f) * 1.5f, true), M(new Color(0.7f, 0.4f, 1f) * 1.5f, true) };
            root = new GameObject("NPC007 Qualification Show (runtime, no colliders)").transform;
            root.SetParent(finish.transform, false);
            float L = finish.length;
            root.localPosition = new Vector3(0f, 0f, L + 0.55f);
            float half = 3.2f;
            Box("Arch post L", new Vector3(-half, 2f, 0f), new Vector3(0.45f, 4f, 0.45f), orange);
            Box("Arch post R", new Vector3(half, 2f, 0f), new Vector3(0.45f, 4f, 0.45f), orange);
            Box("Arch beam", new Vector3(0f, 4.2f, 0f), new Vector3(2f * half + 0.6f, 0.5f, 0.5f), orange);
            for (int i = 0; i < 9; i++) Box("Bulb", new Vector3(-half + 0.4f + i * (2f * half - 0.8f) / 8f, 4.2f, -0.27f), new Vector3(0.2f, 0.2f, 0.06f), yellow);
            for (int i = 0; i < 12; i++) Box("Finish stripe", new Vector3(-half + 0.27f + i * 0.53f, 0.02f, 0f), new Vector3(0.5f, 0.02f, 0.35f), i % 2 == 0 ? yellow : dark);
            ribbonL = new GameObject("Ribbon L pivot").transform; ribbonL.SetParent(root, false); ribbonL.localPosition = new Vector3(-half, 1.1f, 0f);
            ribbonR = new GameObject("Ribbon R pivot").transform; ribbonR.SetParent(root, false); ribbonR.localPosition = new Vector3(half, 1.1f, 0f);
            BoxUnder(ribbonL, new Vector3(half * 0.5f, 0f, 0f), new Vector3(half, 0.22f, 0.03f), red);
            BoxUnder(ribbonR, new Vector3(-half * 0.5f, 0f, 0f), new Vector3(half, 0.22f, 0.03f), red);
            // board above the arch, facing the runners (TextMesh is readable from -z)
            var board = Box("Board", new Vector3(0f, 6.1f, 0.1f), new Vector3(6.4f, 1.9f, 0.2f), dark);
            Box("Board frame top", new Vector3(0f, 7.1f, 0f), new Vector3(6.6f, 0.12f, 0.24f), cyan);
            Box("Board frame bottom", new Vector3(0f, 5.1f, 0f), new Vector3(6.6f, 0.12f, 0.24f), cyan);
            boardTop = Text("Board title", new Vector3(0f, 6.45f, -0.05f), 0.2f, new Color(1f, 0.85f, 0.25f));
            boardSub = Text("Board sub", new Vector3(0f, 5.7f, -0.05f), 0.07f, Color.white);
            // crown (primitives, gold)
            crown = new GameObject("Leader crown").transform;
            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder); Destroy(ring.GetComponent<Collider>());
            ring.transform.SetParent(crown, false); ring.transform.localScale = new Vector3(0.42f, 0.08f, 0.42f); ring.GetComponent<MeshRenderer>().sharedMaterial = gold;
            for (int i = 0; i < 5; i++)
            {
                var sp = GameObject.CreatePrimitive(PrimitiveType.Cube); Destroy(sp.GetComponent<Collider>());
                float a = i / 5f * Mathf.PI * 2f;
                sp.transform.SetParent(crown, false); sp.transform.localPosition = new Vector3(Mathf.Sin(a) * 0.18f, 0.14f, Mathf.Cos(a) * 0.18f);
                sp.transform.localRotation = Quaternion.Euler(0f, a * Mathf.Rad2Deg, 45f); sp.transform.localScale = new Vector3(0.09f, 0.16f, 0.04f);
                sp.GetComponent<MeshRenderer>().sharedMaterial = gold;
            }
            crown.gameObject.SetActive(false);
        }

        GameObject Box(string n, Vector3 p, Vector3 s, Material m) => BoxUnder(root, p, s, m, n);
        GameObject BoxUnder(Transform parent, Vector3 p, Vector3 s, Material m, string n = "Ribbon")
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); Destroy(go.GetComponent<Collider>());
            go.name = n; go.transform.SetParent(parent, false); go.transform.localPosition = p; go.transform.localScale = s;
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }
        TextMesh Text(string n, Vector3 p, float size, Color c)
        {
            var go = new GameObject(n); go.transform.SetParent(root, false); go.transform.localPosition = p;
            var tm = go.AddComponent<TextMesh>(); tm.fontSize = 64; tm.characterSize = size; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.color = c; tm.fontStyle = FontStyle.Bold;
            return tm;
        }

        /// <summary>Owner: someone qualified (authoritative event). <paramref name="body"/> = the qualifier's transform.</summary>
        public void Qualified(string who, int position, Transform body, int total)
        {
            if (root == null) return;
            string name = who == Level02Controller.HumanId ? "YOU" : who;
            if (position == 1)
            {
                ribbonT = 0f;
                crownTarget = SuppressCrown ? null : body; crown.gameObject.SetActive(!SuppressCrown && body != null); // TNC-A7: the crown follows the CASH leader instead
                boardTop.text = $"1ST QUALIFIED  {name}";
            }
            boardSub.text = $"{total} QUALIFIED  ·  LATEST #{position} {name}  ·  TREASURE DIG >>";
            Confetti(position == 1 ? 70 : 24);
        }

        void Confetti(int n)
        {
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < n / 2; i++)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(go.GetComponent<Collider>());
                    go.name = "Confetti"; go.transform.SetParent(root, false);
                    go.transform.localPosition = new Vector3(side * 3.2f, 4.3f, 0f);
                    go.transform.localScale = Vector3.one * Random.Range(0.08f, 0.16f);
                    go.transform.rotation = Random.rotation;
                    var mr = go.GetComponent<MeshRenderer>(); mr.sharedMaterial = confettiMats[Random.Range(0, confettiMats.Length)]; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    var v = root.rotation * new Vector3(-side * Random.Range(0.5f, 3.5f), Random.Range(3f, 6.5f), Random.Range(-2.5f, 1.5f));
                    bits.Add((go.transform, v, 0f, Random.Range(2f, 3.2f)));
                }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (ribbonT >= 0f && ribbonT < 1f)
            {
                ribbonT = Mathf.Min(1f, ribbonT + dt / 0.6f);
                float a = Mathf.SmoothStep(0f, 1f, ribbonT);
                ribbonL.localRotation = Quaternion.Euler(0f, -95f * a, -25f * a);
                ribbonR.localRotation = Quaternion.Euler(0f, 95f * a, 25f * a);
            }
            if (crownTarget != null && crown.gameObject.activeSelf)
            {
                crown.position = crownTarget.position + Vector3.up * (2.15f + 0.06f * Mathf.Sin(Time.time * 3f));
                crown.rotation = Quaternion.Euler(0f, Time.time * 60f, 0f);
            }
            for (int i = bits.Count - 1; i >= 0; i--)
            {
                var b = bits[i];
                if (b.t == null) { bits.RemoveAt(i); continue; }
                b.life += dt;
                b.v += Physics.gravity * 0.35f * dt; b.v *= 1f - 1.2f * dt;   // light paper: low gravity, high drag
                b.t.position += b.v * dt; b.t.Rotate(220f * dt, 160f * dt, 90f * dt, Space.Self);
                if (b.life >= b.max) { Destroy(b.t.gameObject); bits.RemoveAt(i); continue; }
                bits[i] = b;
            }
        }
    }
}
