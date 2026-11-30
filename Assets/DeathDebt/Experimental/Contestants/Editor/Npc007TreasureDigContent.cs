using System.Text;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-007 Workstream A content tool: builds the staged <b>Treasure Dig</b> arena behind the qualified pen of L02-M05 (Stage 1)
    /// and S2-M05 (Stage 2), IN PLACE in the module prefabs. Idempotent: re-running replaces what it made. The NPC-004 baseline copies and
    /// the lab are never touched. Layout (module-local, L = module length, pen z L…L+7):
    /// <list type="bullet">
    /// <item>The pen's end wall becomes two stubs with a 4.4 m lit cyan gateway and a "TREASURE DIG" sign.</item>
    /// <item>A 3 m ramp rises 1.5 m to a padded walkway ring around a 10 × 8 m field (3 layers × 0.5 m of removable blocks, generated at
    /// run time by <see cref="TreasureDig"/>), all on a solid base slab at the module floor: no hole can reach a pit or an edge rule.</item>
    /// <item>Orange padded boundary walls with yellow caps; one warm key spot over the field (no shadows).</item>
    /// </list>
    /// Presentation dressing (studio walls, cameras, crowd, host) is added by the NPC-007 game-show style pass, not here.
    /// </summary>
    public static partial class Npc003Level02Builder
    {
        const string DigTag = "TREASURE DIG (NPC-007)";
        /// <summary>Field size in metres (blocks are 1 × 0.5 × 1 m). TEMP: enlarged from 10 × 8 after the 1× run TD4 dug the 240-cell field
        /// out at ≈ 65 s with 15 diggers (late finishers would find nothing left).</summary>
        const float FW = 12f, FD = 10f;

        [MenuItem("Death Debt/TNC-NPC-007/Apply Treasure Dig Arenas (L02 + S2)", priority = 10)]
        static void DigMenu() => Debug.Log(ApplyTreasureDigArenas());

        public static string ApplyTreasureDigArenas()
        {
            var sb = new StringBuilder();
            sb.AppendLine(ApplyDigArena($"{ModulesDir}/L02_M05_DoorGauntlet.prefab", "L02"));
            sb.AppendLine(ApplyDigArena($"{ModulesDir}/S2_M05_FinalPlaza.prefab", "S2"));
            return sb.ToString();
        }

        static Material UnlitMat(string name, Color hdr)
        {
            string path = $"{MaterialsDir}/L02_{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                EnsureFolder(MaterialsDir);
                m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                m.SetColor("_BaseColor", hdr);
                AssetDatabase.CreateAsset(m, path);
            }
            return m;
        }

        static string ApplyDigArena(string path, string course) => ApplyDigArena(path, course, FW, FD, 3, 7);

        /// <summary>TNC-A7: the same arena with a configurable field (A7: 17 × 14 m, 6 layers = 2× area and 2× depth, 10 chests; TEMP).
        /// The walkway height follows the depth (layers × 0.5 m) and the access ramp keeps a ≤ ~27° climb.</summary>
        static string ApplyDigArena(string path, string course, float fw, float fd, int layers, int chests)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var m = root.GetComponent<L02Module>();
                if (m == null) return $"{path}: no L02Module";
                var t = root.transform;
                var pen = t.Find(PenTag);
                if (pen == null) return $"{path}: no qualified pen — apply the Addendum 01 content first";
                float L = m.length;
                var old = t.Find(DigTag);
                if (old != null) Object.DestroyImmediate(old.gameObject);
                var a = Empty(t, DigTag, Vector3.zero).transform;

                // materials (TEMP, game-show palette — style guide)
                var top = Mat("TD_Topsoil", new Color(0.86f, 0.69f, 0.43f), 0.1f);
                var sub = Mat("TD_Subsoil", new Color(0.66f, 0.31f, 0.21f), 0.1f);
                var deep = Mat("TD_Deep", new Color(0.31f, 0.23f, 0.25f), 0.05f);
                var gold = Mat("TD_Gold", new Color(1f, 0.78f, 0.2f), 0.75f);
                var pad = Mat("GS_Padding", new Color(1f, 0.455f, 0.098f), 0.35f);
                var floor = Mat("GS_Floor", new Color(0.325f, 0.404f, 0.541f), 0.3f);
                var steel = Mat("GS_Steel", new Color(0.208f, 0.231f, 0.298f), 0.5f);
                var cyan = UnlitMat("GS_CyanGlow", new Color(0f, 0.835f, 0.96f) * 2.2f);
                var hl = UnlitMat("TD_Highlight", new Color(1f, 0.82f, 0.23f) * 2.5f);

                // 1) open the pen's end wall into a lit gateway
                var endWall = pen.Find("PenEndWall");
                if (endWall != null) endWall.gameObject.SetActive(false);
                foreach (Transform c in pen) if (c.name == "Sign: SAFE ZONE · WAIT HERE") c.gameObject.SetActive(false);
                float zEnd = L + 7.15f;
                Box(a, "PenEndStub L", new Vector3(-3.75f, 1.2f, zEnd), new Vector3(3.1f, 2.4f, 0.3f), White);
                Box(a, "PenEndStub R", new Vector3(3.75f, 1.2f, zEnd), new Vector3(3.1f, 2.4f, 0.3f), White);
                Box(a, "Gate pillar L", new Vector3(-2.35f, 1.6f, zEnd), new Vector3(0.3f, 3.2f, 0.4f), cyan);
                Box(a, "Gate pillar R", new Vector3(2.35f, 1.6f, zEnd), new Vector3(0.3f, 3.2f, 0.4f), cyan);
                Box(a, "Gate beam", new Vector3(0f, 3.35f, zEnd), new Vector3(5.0f, 0.3f, 0.4f), cyan, false);
                Text(a, "TREASURE DIG", new Vector3(0f, 3.95f, zEnd - 0.25f), 0.2f, new Color(1f, 0.85f, 0.25f));

                // 2) base slab, ramp, walkway ring (top at 1.5 m)
                float H = layers * 0.5f, rampLen = Mathf.Max(3f, H * 2f);
                float z0 = L + 7.3f, zRampTop = z0 + rampLen, zField0 = zRampTop + 1f, zField1 = zField0 + fd, zBack = zField1 + 1f;
                float hw = fw * 0.5f, ow = hw + 1.5f; // field half width, walkway outer half width
                Box(a, "Base slab", new Vector3(0f, -0.25f, (z0 + zBack) * 0.5f), new Vector3(2f * ow + 1f, 0.5f, zBack - z0 + 0.4f), steel);
                float th = Mathf.Atan2(H, rampLen);
                var rr = Quaternion.Euler(-th * Mathf.Rad2Deg, 0f, 0f);
                float rl = Mathf.Sqrt(rampLen * rampLen + H * H);
                var rampTopCenter = new Vector3(0f, H * 0.5f, z0 + rampLen * 0.5f);
                Box(a, "Ramp", rampTopCenter - rr * Vector3.up * 0.2f, new Vector3(4.4f, 0.4f, rl + 0.1f), floor, true, rr);
                Box(a, "Ramp pad L", rampTopCenter + new Vector3(-2.35f, 0.45f, 0f), new Vector3(0.3f, 0.9f, rl), pad, true, rr);
                Box(a, "Ramp pad R", rampTopCenter + new Vector3(2.35f, 0.45f, 0f), new Vector3(0.3f, 0.9f, rl), pad, true, rr);
                for (int i = 0; i < 3; i++) Box(a, "Ramp chevron", new Vector3(0f, H * (0.2f + i * 0.3f) + 0.03f, z0 + (0.2f + i * 0.3f) * rampLen), new Vector3(0.9f, 0.02f, 0.25f), hl, false, rr * Quaternion.Euler(0f, 45f, 0f));
                Box(a, "Walk front", new Vector3(0f, H * 0.5f, (zRampTop + zField0) * 0.5f), new Vector3(2f * ow, H, 1f), floor);
                Box(a, "Walk back", new Vector3(0f, H * 0.5f, (zField1 + zBack) * 0.5f), new Vector3(2f * ow, H, 1f), floor);
                Box(a, "Walk left", new Vector3(-(hw + 0.75f), H * 0.5f, (zField0 + zField1) * 0.5f), new Vector3(1.5f, H, fd), floor);
                Box(a, "Walk right", new Vector3(hw + 0.75f, H * 0.5f, (zField0 + zField1) * 0.5f), new Vector3(1.5f, H, fd), floor);
                // padded boundary (1.1 m above the walkway), yellow caps; the front wall leaves the ramp opening
                void Wall(string n, Vector3 c, Vector3 s) { Box(a, n, c, s, pad); Box(a, n + " cap", c + new Vector3(0f, s.y * 0.5f + 0.06f, 0f), new Vector3(s.x + 0.05f, 0.12f, s.z + 0.05f), Yellow, false); }
                Wall("Pad wall L", new Vector3(-(ow + 0.25f), H + 0.55f, (zRampTop + zBack) * 0.5f), new Vector3(0.5f, 1.1f, zBack - zRampTop));
                Wall("Pad wall R", new Vector3(ow + 0.25f, H + 0.55f, (zRampTop + zBack) * 0.5f), new Vector3(0.5f, 1.1f, zBack - zRampTop));
                Wall("Pad wall back", new Vector3(0f, H + 0.55f, zBack + 0.25f), new Vector3(2f * ow + 1f, 1.1f, 0.5f));
                Wall("Pad wall front L", new Vector3(-(2.2f + ow + 0.5f) * 0.5f, H + 0.55f, zRampTop - 0.25f), new Vector3(ow + 0.5f - 2.2f, 1.1f, 0.5f));
                Wall("Pad wall front R", new Vector3((2.2f + ow + 0.5f) * 0.5f, H + 0.55f, zRampTop - 0.25f), new Vector3(ow + 0.5f - 2.2f, 1.1f, 0.5f));
                // hazard stripe trim along the field edge (no collider)
                for (int i = 0; i < (int)fw; i++)
                {
                    Box(a, "Stripe", new Vector3(-hw + 0.5f + i, H + 0.012f, zField0 - 0.12f), new Vector3(0.5f, 0.02f, 0.2f), i % 2 == 0 ? Yellow : Hazard, false);
                    Box(a, "Stripe", new Vector3(-hw + 0.5f + i, H + 0.012f, zField1 + 0.12f), new Vector3(0.5f, 0.02f, 0.2f), i % 2 == 0 ? Yellow : Hazard, false);
                }
                Text(a, "TREASURE DIG", new Vector3(0f, H + 2.6f, zBack + 0.55f), 0.26f, new Color(1f, 0.85f, 0.25f));
                Text(a, "HOLD E / [X] ON A BLOCK TO DIG  ·  HOLD AT AN OPEN CHEST TO CLAIM", new Vector3(0f, H + 1.75f, zBack + 0.55f), 0.06f, Color.white);
                SignBoards(a, steel); // CP1r1 (visual eval T-01): opaque boards behind the signs — no mirrored/doubled text from the arena side

                // 3) the field + runtime component
                var field = Empty(a, "TreasureDigField", new Vector3(-hw, 0f, zField0));
                var dig = field.AddComponent<TreasureDig>();
                dig.cols = (int)fw; dig.rows = (int)fd; dig.layers = layers; dig.chestCount = chests;
                dig.topsoil = top; dig.subsoil = sub; dig.deep = deep; dig.gold = gold; dig.coin = gold; dig.highlight = hl;
                dig.chestPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/DeathDebt/Synty - Prototype/PolygonGeneric/Prefabs/Props/SM_Gen_Prop_Chest_01.prefab");
                dig.pickaxePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/DeathDebt/Synty - Prototype/PolygonGeneric/Prefabs/Weapons/SM_Gen_Wep_Pickaxe_01.prefab");
                dig.entrancePoint = Empty(a, "Dig entrance", new Vector3(0f, 0f, z0 - 0.2f)).transform;
                dig.rampTop = Empty(a, "Dig ramp top", new Vector3(0f, H, zRampTop + 0.5f)).transform;

                // 4) light: one warm key spot over the field (no shadows; style pass adds the rest)
                var lg = Empty(a, "TD Key light", new Vector3(0f, H + 7.5f, (zField0 + zField1) * 0.5f));
                lg.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                var l = lg.AddComponent<Light>(); l.type = LightType.Spot; l.range = 16f; l.spotAngle = 105f; l.intensity = 9f; l.color = new Color(1f, 0.88f, 0.7f); l.shadows = LightShadows.None;

                PrefabUtility.SaveAsPrefabAsset(root, path);
                return $"Treasure Dig {course}: {path}: gateway at z {zEnd:0.0}, ramp z {z0:0.0}–{zRampTop:0.0}, field {fw}×{fd} m z {zField0:0.0}–{zField1:0.0} ({layers} layers, {fw * fd * layers} cells, {chests} chests TEMP), walkway top y {H}, chest {(dig.chestPrefab != null ? "Synty" : "primitive")}, pickaxe {(dig.pickaxePrefab != null ? "Synty" : "primitive")}";
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    
        /// <summary>A dark board just behind each sign of the arena (TextMesh is double-sided, so from behind it reads mirrored and
        /// overlaps the opposite sign). Sized from the generated text bounds; no collider.</summary>
        static void SignBoards(Transform a, Material m)
        {
            var signs = new System.Collections.Generic.List<Transform>();
            foreach (Transform c in a) if (c.name.StartsWith("Sign: ") && c.GetComponent<TextMesh>() != null) signs.Add(c);
            foreach (var c in signs)
            {
                var tm = c.GetComponent<TextMesh>();
                var b = c.GetComponent<MeshRenderer>().bounds;
                float w = b.size.x > 0.05f ? b.size.x : tm.text.Length * tm.characterSize * 4f, h = b.size.y > 0.02f ? b.size.y : tm.characterSize * 7f;
                var lp = c.localPosition;
                Box(a, "SignBoard " + tm.text, new Vector3(lp.x, lp.y, lp.z + 0.07f), new Vector3(w + 0.5f, h + 0.3f, 0.08f), m, false);
            }
        }
    }
}
