using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-007 REF-02 / Workstream B — environmental collapse countdown boards (presentation only, collider-free). One board over
    /// the exit of every collapsing Pursuit module shows the seconds left to its escape deadline (from the stage owner's authoritative
    /// schedule) with two beacons: calm cyan before the warning, flashing amber/red from the warning on, "GONE" once collapsed.
    /// Readable in first and third person (6 m high, faces the runners); never the only cue (floor flash, banner, HUD threat line, klaxon).
    /// </summary>
    public class TncCollapseBoards
    {
        class Board { public L02Module m; public float warnAt, deadline; public GameObject root; public TextMesh text; public Renderer[] beacons; public Renderer face; }
        readonly List<Board> boards = new List<Board>();
        static Material dark, cyan, amber, red;

        static Material M(Color c, bool unlit)
        {
            var m = new Material(Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit"));
            m.SetColor("_BaseColor", c); return m;
        }

        public void Clear() { foreach (var b in boards) if (b.root != null) Object.Destroy(b.root); boards.Clear(); }

        public void Add(L02Module m, float warnAt, float deadline)
        {
            if (m == null) return;
            if (dark == null) { dark = M(new Color(0.07f, 0.07f, 0.12f), false); cyan = M(new Color(0f, 0.835f, 0.96f) * 2f, true); amber = M(new Color(1f, 0.62f, 0.1f) * 2.4f, true); red = M(new Color(1f, 0.12f, 0.15f) * 2.4f, true); }
            var root = new GameObject($"NPC007 Collapse board {m.moduleId} (runtime)");
            root.transform.SetParent(m.transform, false);
            root.transform.localPosition = new Vector3(0f, 6.2f, Mathf.Max(1f, m.length - 1.5f));
            root.transform.localRotation = Quaternion.identity;
            Cube(root.transform, new Vector3(0f, 0f, 0.2f), new Vector3(3.6f, 1.9f, 0.3f), dark);
            var face = Cube(root.transform, new Vector3(0f, -1.05f, 0.2f), new Vector3(3.8f, 0.14f, 0.32f), cyan);
            var b1 = Cube(root.transform, new Vector3(-1.3f, 1.25f, 0.2f), new Vector3(0.45f, 0.45f, 0.45f), cyan);
            var b2 = Cube(root.transform, new Vector3(1.3f, 1.25f, 0.2f), new Vector3(0.45f, 0.45f, 0.45f), cyan);
            var tgo = new GameObject("Countdown"); tgo.transform.SetParent(root.transform, false); tgo.transform.localPosition = new Vector3(0f, 0f, 0.02f);
            tgo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // TextMesh reads from -z; runners approach from -z
            var tm = tgo.AddComponent<TextMesh>(); tm.fontSize = 96; tm.characterSize = 0.13f; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.fontStyle = FontStyle.Bold;
            tm.color = new Color(1f, 0.85f, 0.25f);
            tgo.transform.localRotation = Quaternion.identity;
            boards.Add(new Board { m = m, warnAt = warnAt, deadline = deadline, root = root, text = tm, beacons = new[] { b1, b2 }, face = face });
        }

        static Renderer Cube(Transform p, Vector3 pos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(p, false); go.transform.localPosition = pos; go.transform.localScale = size;
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return r;
        }

        public void Tick(float now)
        {
            bool flash = Mathf.Repeat(Time.time * 3f, 1f) < 0.5f;
            // TNC-FINAL-001 A04: the boards are race presentation for a racing human. Once the human's race is over (qualified / digging,
            // results, shop, finale) they are hidden for the rest of the stage (collider-free: nothing physical changes).
            bool hide = TncPlayerContext.RaceConcludedForHuman;
            foreach (var b in boards)
            {
                if (b.root == null) continue;
                if (b.root.activeSelf == hide) b.root.SetActive(!hide);
                if (hide) continue;
                float left = b.deadline - now;
                bool warned = now >= b.warnAt;
                if (left <= 0f) { b.text.text = "GONE"; b.text.color = new Color(0.6f, 0.6f, 0.7f); foreach (var r in b.beacons) r.sharedMaterial = dark; continue; }
                b.text.text = Mathf.CeilToInt(left).ToString("00");
                b.text.color = warned ? (flash ? new Color(1f, 0.25f, 0.2f) : new Color(1f, 0.85f, 0.25f)) : new Color(1f, 0.85f, 0.25f);
                var bm = warned ? (flash ? red : amber) : cyan;
                foreach (var r in b.beacons) r.sharedMaterial = bm;
                b.face.sharedMaterial = warned ? amber : cyan;
            }
        }
    }
}
