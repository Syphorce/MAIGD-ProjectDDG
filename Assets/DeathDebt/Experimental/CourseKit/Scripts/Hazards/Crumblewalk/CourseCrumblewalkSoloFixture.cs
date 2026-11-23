using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// TNC-LEP-003 S03 — the H15 <b>Hazard Solo fixture</b> owned by the hazard package (design 04 §2.2): a 12 × 12 m solid deck
    /// with a 4 m (X) × 8 m (Z) pit, a SHALLOW catch deck 1.0 m below the deck top, two standard H15 tiles (2.0 × 3.0 × 0.4 m)
    /// spanning the pit, a 2.0 m perimeter wall on three sides (south side open toward the bay transit pad), and the Solo start /
    /// observer anchors. Origin = <c>LAB.SOLO.Origin</c> (fixture centre at deck-top height), +Z = travel.
    /// <para><b>Why a shallow pit, no fall zone:</b> Hazard Solo has no CourseRun, so a CourseFallZone would be inert (CourseFallZone
    /// requires Run). A 1.0 m catch deck is (a) self-rescuing — Movement_V2 raises the feet 1.34 m (measured), so the player jumps
    /// back out without Reset — and (b) the <b>no-embedding test bed</b>: a standing 2.0 m capsule on the catch deck reaches 1.0 m
    /// above the deck top, through the hole of an Absent tile, so that tile MUST stay Blocked until the player leaves.
    /// The player can never get under an Intact tile (a 0.9 m slide capsule on the catch deck reaches −0.1 m, above the tile
    /// underside at −0.4 m, so the slab's side face blocks it) — no ceiling trap.</para>
    /// <para><see cref="BuildFixtureGeometry"/> is idempotent and callable in Edit Mode (prefab baking); geometry only, runtime
    /// colours are applied in Play Mode.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CourseCrumblewalkSoloFixture : MonoBehaviour
    {
        [Tooltip("Deck footprint X × Z (m). TEMP 12 × 12 (design 04 §2.2).")]
        public Vector2 deckSize = new Vector2(12f, 12f);
        [Tooltip("Pit footprint X × Z (m), centred. TEMP 4 × 8 (design 04 §2.2).")]
        public Vector2 pitSize = new Vector2(4f, 8f);
        [Tooltip("Catch deck depth below the deck top (m). TEMP 1.0. Range 0.6–1.1: must stay below the V2 measured feet rise " +
                 "(1.34 m) with ≥ 0.2 m margin so the player can jump out; ≥ 0.6 so a standing capsule below an Absent tile still " +
                 "overlaps the tile slab (no-embedding test).")]
        [Range(0.6f, 1.1f)] public float pitDepth = 1.0f;
        [Tooltip("Perimeter wall height (m) on the W / E / N deck edges. TEMP 2.0 ≥ 1.4 m jump apex + 0.3 m step + 0.3 m margin. 0 = none.")]
        [Range(0f, 4f)] public float wallHeight = 2.0f;
        [Tooltip("Edge-to-edge gap between the two solo tiles (m). TEMP 1.0: wider than the 0.70 m capsule, so a missed hop drops into the pit.")]
        [Range(0.5f, 2f)] public float tileGap = 1.0f;

        const string Prefix = "SF_";

        public CourseCrumblewalk Crumblewalk { get; private set; }
        public Transform StartAnchor { get; private set; }
        public Transform ObserverAnchor { get; private set; }

        void Awake()
        {
            BuildFixtureGeometry();
            if (Application.isPlaying) Colour();
        }

        /// <summary>Idempotent: creates missing fixture parts and re-applies sizes from the fields. Also builds the H15 tiles.</summary>
        [ContextMenu("H15/Build Solo Fixture Geometry")]
        public void BuildFixtureGeometry()
        {
            float dx = Mathf.Max(6f, deckSize.x), dz = Mathf.Max(8f, deckSize.y);
            float px = Mathf.Clamp(pitSize.x, 2.5f, dx - 2f), pz = Mathf.Clamp(pitSize.y, 4f, dz - 2f);
            float depth = Mathf.Clamp(pitDepth, 0.6f, 1.1f);
            float deckBottom = -(depth + 0.5f);                 // deck blocks reach below the catch deck top: solid pit walls
            float deckH = -deckBottom;
            float sideW = 0.5f * (dx - px), endD = 0.5f * (dz - pz);

            Box("Deck_W", new Vector3(-0.5f * (px + sideW), 0.5f * deckBottom, 0f), new Vector3(sideW, deckH, dz));
            Box("Deck_E", new Vector3(0.5f * (px + sideW), 0.5f * deckBottom, 0f), new Vector3(sideW, deckH, dz));
            Box("Deck_S", new Vector3(0f, 0.5f * deckBottom, -0.5f * (pz + endD)), new Vector3(px, deckH, endD));
            Box("Deck_N", new Vector3(0f, 0.5f * deckBottom, 0.5f * (pz + endD)), new Vector3(px, deckH, endD));
            Box("PitCatchDeck", new Vector3(0f, -depth - 0.25f, 0f), new Vector3(px, 0.5f, pz));

            float wh = Mathf.Max(0f, wallHeight), wt = 0.3f;
            SetActive(Box("Wall_W", new Vector3(-0.5f * dx - 0.5f * wt, 0.5f * wh, 0f), new Vector3(wt, Mathf.Max(0.01f, wh), dz + 2f * wt)), wh > 0f);
            SetActive(Box("Wall_E", new Vector3(0.5f * dx + 0.5f * wt, 0.5f * wh, 0f), new Vector3(wt, Mathf.Max(0.01f, wh), dz + 2f * wt)), wh > 0f);
            SetActive(Box("Wall_N", new Vector3(0f, 0.5f * wh, 0.5f * dz + 0.5f * wt), new Vector3(dx, Mathf.Max(0.01f, wh), wt)), wh > 0f);

            StartAnchor = Anchor("StartAnchor", new Vector3(0f, 0f, -0.5f * dz + 0.5f), 0f);                  // LAB.ANCHOR.SoloStand
            ObserverAnchor = Anchor("ObserverAnchor", new Vector3(7f, 3.5f, -4f), 0f);                        // LAB.CAM.SoloClose
            ObserverAnchor.localRotation = Quaternion.LookRotation(new Vector3(0f, 1f, 0f) - ObserverAnchor.localPosition);

            // H15 group: two standard tiles centred in the pit along Z
            var ct = transform.Find("H15_Crumblewalk");
            if (ct == null)
            {
                var go = new GameObject("H15_Crumblewalk");
                go.transform.SetParent(transform, false);
                ct = go.transform;
            }
            ct.localPosition = Vector3.zero;
            ct.localRotation = Quaternion.identity;
            Crumblewalk = ct.GetComponent<CourseCrumblewalk>();
            if (Crumblewalk == null)
            {
                Crumblewalk = ct.gameObject.AddComponent<CourseCrumblewalk>();
                Crumblewalk.pieceId = "H15-SOLO";
            }
            float L = 3f, W = 2f, g = Mathf.Clamp(tileGap, 0.5f, 2f);
            float zc = 0.5f * (L + g);
            if (Crumblewalk.tiles == null || Crumblewalk.tiles.Length != 2)
            {
                Crumblewalk.tiles = new[]
                {
                    new CrumbleTileSpec { id = "S0", localTop = new Vector3(0f, 0f, -zc), size = new Vector2(W, L) },
                    new CrumbleTileSpec { id = "S1", localTop = new Vector3(0f, 0f, zc), size = new Vector2(W, L) }
                };
            }
            else
            {
                Crumblewalk.tiles[0].localTop = new Vector3(0f, 0f, -zc);
                Crumblewalk.tiles[1].localTop = new Vector3(0f, 0f, zc);
            }
            Crumblewalk.BuildProxyGeometry();
        }

        Transform Box(string n, Vector3 localCentre, Vector3 size)
        {
            var t = transform.Find(Prefix + n);
            if (t == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = Prefix + n;
                go.transform.SetParent(transform, false);
                t = go.transform;
            }
            t.localPosition = localCentre;
            t.localRotation = Quaternion.identity;
            t.localScale = size;
            return t;
        }

        Transform Anchor(string n, Vector3 localPos, float yaw)
        {
            var t = transform.Find(Prefix + n);
            if (t == null)
            {
                t = new GameObject(Prefix + n).transform;
                t.SetParent(transform, false);
            }
            t.localPosition = localPos;
            t.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return t;
        }

        static void SetActive(Transform t, bool on) { if (t != null && t.gameObject.activeSelf != on) t.gameObject.SetActive(on); }

        Material deckMat, pitMat;

        void Colour()
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) return;
            deckMat = new Material(sh) { name = "H15_SoloDeck (runtime)", hideFlags = HideFlags.DontSave };
            deckMat.SetColor("_BaseColor", new Color(0.36f, 0.33f, 0.45f));   // dark structure, branding-purple tint (never a hazard colour)
            pitMat = new Material(sh) { name = "H15_SoloPit (runtime)", hideFlags = HideFlags.DontSave };
            var cyan = new Color(0.133f, 0.827f, 0.933f);                       // #22D3EE recoverable-fall cyan
            pitMat.SetColor("_BaseColor", cyan * 0.6f);
            pitMat.EnableKeyword("_EMISSION");
            pitMat.SetColor("_EmissionColor", cyan * 0.35f);
            foreach (var n in new[] { "Deck_W", "Deck_E", "Deck_S", "Deck_N", "Wall_W", "Wall_E", "Wall_N" })
            {
                var t = transform.Find(Prefix + n);
                var r = t != null ? t.GetComponent<Renderer>() : null;
                if (r != null) r.sharedMaterial = deckMat;
            }
            var p = transform.Find(Prefix + "PitCatchDeck");
            var pr = p != null ? p.GetComponent<Renderer>() : null;
            if (pr != null) pr.sharedMaterial = pitMat;
        }

        void OnDestroy()
        {
            if (deckMat != null) Destroy(deckMat);
            if (pitMat != null) Destroy(pitMat);
        }
    }
}
