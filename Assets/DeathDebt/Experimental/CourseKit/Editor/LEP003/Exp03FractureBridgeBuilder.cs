// TNC-LEP-003 S04 — EXP-03 Fracture Bridge builder (M09 module + H15 Crumblewalk + nonlethal fall / checkpoints).
// Implements the orchestrator's ILep003ExperimentBuilder contract (Lep003BuildContract.cs, unchanged). Editor-only.
// Every coordinate comes from Exp03FractureBridgeLayout (module-local; world = Lep003Bay.Origin + local, no rotation).
// All values TEMP unless an HCD decision says otherwise.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using DeathDebt.Experimental.CourseKit.Hazards;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using L = DeathDebt.Experimental.CourseKit.Lep003Editor.Exp03FractureBridgeLayout;
using Object = UnityEngine.Object;

namespace DeathDebt.Experimental.CourseKit.Lep003Editor
{
    /// <summary>
    /// EXP-03 Fracture Bridge. <b>Module (M09, hazard-free prefab):</b> pads P0/P1/P2, a 2.5 m enclosure (west, east, north
    /// backstop, south beside the entry pad) that reaches down to the fall-zone bottom, checkpoints CP.01–CP.03 with respawn
    /// points, fall zone FZ.01 (carryablesAreLost = false) over the whole frame, exit zone (CourseFinishZone), sockets, H15 tile
    /// mount markers and the route waypoint polyline. <b>Module Solo:</b> the prefab + plain static tile stand-ins (route testable).
    /// <b>Composition:</b> the prefab + two CourseCrumblewalk groups (H15_Core 4 tiles, H15_Finale 2 tiles) under ctx.Hazards
    /// (K10). <b>Hazard Solo:</b> the H15 package's CourseCrumblewalkSoloFixture at Lep003Bay.SoloOrigin under ctx.Hazards.
    /// Falls are handled only by the package's externally owned CourseRun (B-4): CourseFallZone → CourseRun.NotifyFall →
    /// CourseActor.Respawn at the active checkpoint; no Health path is involved.
    /// </summary>
    public sealed class Exp03FractureBridgeBuilder : ILep003ExperimentBuilder
    {
        public const string DefaultPrefabFolder = "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003";
        const string MatRoot = "Assets/DeathDebt/Experimental/CourseKit/Materials/";
        // existing CourseKit materials (no new assets): pads/structure, walls, tile stand-ins, checkpoint markers, exit marker, fall pit
        const string MatPad = "CK_HelperStep_Lit", MatWall = "CK_Door_Lit", MatStandIn = "CK_Sphere_Lit",
                     MatCheckpoint = "CK_StartGlow_Unlit", MatExit = "CK_Finish_Unlit", MatPit = "CK_BouncePad_Lit";

        public const string CoreGroupName = "H15_Core", FinaleGroupName = "H15_Finale";
        public const string StandInRootName = "M09_StandIns", StandInPrefix = "SI_";
        public const string SoloFixtureName = "H15_SoloFixture";
        public const string MountPrefix = "MNT_H15_";

        public Exp03FractureBridgeBuilder() { }

        public string ExperimentId { get { return "EXP-03"; } }
        public string ModuleId { get { return "M09"; } }
        public string DisplayName { get { return "Fracture Bridge"; } }

        // =====================================================================================================================
        // Module prefab
        // =====================================================================================================================
        public GameObject BuildModulePrefab(string prefabFolder, StringBuilder log)
        {
            if (string.IsNullOrEmpty(prefabFolder)) prefabFolder = DefaultPrefabFolder;
            EnsureFolder(prefabFolder);
            string path = prefabFolder + "/" + L.ModuleName + ".prefab";
            var missing = new List<string>();

            var k = new StringBuilder();
            var failures = L.CheckConstraints(k);
            Log(log, "[EXP-03] M09 layout " + L.Revision + " — K1–K9 constraint check: " + (failures.Count == 0 ? "PASS" : failures.Count + " FAIL"));
            foreach (var f in failures) Log(log, "[EXP-03] K-FAIL " + f);

            var preview = EditorSceneManager.NewPreviewScene();   // never dirties CharacterLab while authoring the prefab
            GameObject root = null;
            try
            {
                root = new GameObject(L.ModuleName);
                SceneManager.MoveGameObjectToScene(root, preview);
                BuildModuleContent(root.transform, missing, log);
                bool ok;
                var asset = PrefabUtility.SaveAsPrefabAsset(root, path, out ok);
                if (!ok || asset == null) throw new InvalidOperationException("[EXP-03] SaveAsPrefabAsset failed: " + path);
                foreach (var m in missing) Log(log, "[EXP-03] WARNING material " + MatRoot + m + ".mat not found; primitive default kept");
                Log(log, "[EXP-03] saved " + path + " (guid " + AssetDatabase.AssetPathToGUID(path) + ")");
                return asset;
            }
            finally
            {
                if (root != null) Object.DestroyImmediate(root);
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        static void BuildModuleContent(Transform root, List<string> missing, StringBuilder log)
        {
            var pad = Mat(MatPad, missing);
            var wall = Mat(MatWall, missing);
            var cpMat = Mat(MatCheckpoint, missing);
            var exitMat = Mat(MatExit, missing);
            var pitMat = Mat(MatPit, missing);

            // ---- geometry: pads + enclosure (all on layer Default, axis-aligned, vertical faces) ----
            var geo = Go("Geometry", root);
            foreach (var p in L.Pads()) Cube(p.id, geo, p, pad);
            foreach (var w in L.Walls()) Cube(w.id, geo, w, wall);

            // ---- sockets ----
            var sockets = Go("Sockets", root);
            var entry = Point(L.EntrySocket.id, sockets, L.EntrySocket);
            var exit = Point(L.ExitSocket.id, sockets, L.ExitSocket);

            // ---- course pieces (owned by the package's external CourseRun via run.pieceRoots = [Course]) ----
            var course = Go("CoursePieces", root);
            var cp1 = Checkpoint(course, L.GateCP01, L.RP01, "M09.CP.01", "Fracture Bridge start", 1);
            var cp2 = Checkpoint(course, L.GateCP02, L.RP02, "M09.CP.02", "Fracture Bridge turn", 2);
            var cp3 = Checkpoint(course, L.GateCP03, L.RP03, "M09.CP.03", "Fracture Bridge exit pad", 3);

            var fzBox = L.FallZone;
            var fzGo = Trigger(fzBox.id, course, fzBox);
            var fz = fzGo.AddComponent<CourseFallZone>();
            fz.pieceId = fzBox.id;
            fz.message = "Fell from the Fracture Bridge";
            fz.carryablesAreLost = false;                  // player-only return (no sphere in LEP-002/003)
            FlatMarker("Visual_RecoverablePit", fzGo.transform, new Vector3(0f, 0.5f * (float)fzBox.SY, 0f),
                       new Vector2((float)fzBox.SX, (float)fzBox.SZ), pitMat, false);

            var exBox = L.ExitZone;
            var exGo = Trigger(exBox.id, course, exBox);   // BoxCollider first: CourseFinishZone RequireComponent(BoxCollider)
            var exitZone = exGo.AddComponent<CourseFinishZone>();
            exitZone.pieceId = exBox.id;
            FlatMarker("Visual_Exit", exGo.transform, new Vector3(0f, -0.5f * (float)exBox.SY + 0.012f, 0f),
                       new Vector2((float)exBox.SX, (float)exBox.SZ), exitMat, false);

            // respawn markers (collider-free, flat)
            foreach (var cp in new[] { cp1, cp2, cp3 })
                FlatMarker("Visual_Respawn", cp.respawnPoint, new Vector3(0f, 0.011f, 0f), new Vector2(1f, 1f), cpMat, false);

            // ---- H15 mount markers (empty transforms: where the Composition's tiles go; tops at y 0) ----
            var mounts = Go("H15_Mounts", root);
            foreach (var t in L.Tiles())
            {
                var mt = Go(MountPrefix + t.id, mounts);
                mt.localPosition = new Vector3((float)t.CX, (float)t.Top, (float)t.CZ);
                mt.localRotation = Quaternion.Euler(0f, (float)t.yaw, 0f);
            }

            // ---- authored route polyline (capsule sweep in the PlayMode tests) ----
            var route = Go("Route", root);
            foreach (var wp in L.RouteWaypoints()) Point(wp.id, route, wp);

            // ---- CourseModule metadata ----
            var module = root.gameObject.AddComponent<CourseModule>();
            module.moduleId = L.ModuleName;
            module.displayName = "Fracture Bridge";
            module.revision = L.Revision;
            module.order = 0;
            module.isStart = false;
            module.isFinish = false;
            var b = L.Bounds;
            module.boundsCenter = new Vector3((float)b.CX, (float)b.CY, (float)b.CZ);   // prefab-local; instances re-set it in world space
            module.boundsSize = new Vector3((float)b.SX, (float)b.SY, (float)b.SZ);
            module.entry = entry;
            module.exit = exit;
            module.checkpoint = cp1;
            module.requiredAbilities = CourseAbility.Walk | CourseAbility.Jump;   // minimum route: walking jumps over 3.0 m gaps
            module.pieces = new CoursePiece[] { cp1, cp2, cp3, fz, exitZone };
            module.sphere = SphereFeasibility.Unknown;
            module.sphereNote = "Bonus sphere excluded for LEP-002/003 (HCD).";
            module.designNotes =
                "TNC-LEP-003 Gate 4 Movement_V2 relayout (" + L.Revision + ", TEMP). Route: entry pad -> P0 -> core C1-C4 (+Z, " +
                "4 tiles 2.0x3.0, 3.0 m gaps; C1 Cracking 0.9 s learning tile) -> P1 (CP.02) -> finale F1-F2 (+X) -> P2 exit zone (CP.03). " +
                "Core cannot be skipped under V2 walk/sprint/slide-jump (4 contacts; theoretical worst case 2). " +
                "Fits the 30x40 frame; the 2.5 m north backstop closes the 4 m exit apron (terminal module in the lab). " +
                "Hazard-free prefab: the H15 tiles are added by the Composition under the host's hazardRoots (K10); MNT_H15_* mark their tops. " +
                "Sprint is optional and overshoots 3.0 m tiles (risk, not a shortcut). No crouch/slide needed.";
            module.hcdApproval = "PENDING";

            Log(log, "[EXP-03] module content: 3 pads, 5 walls, 3 checkpoints, FZ.01, EXIT, " + L.Tiles().Length + " mounts, " +
                     L.RouteWaypoints().Length + " waypoints");
        }

        // =====================================================================================================================
        // Packages
        // =====================================================================================================================
        public void BuildHazardSolo(Lep003BuildContext ctx)
        {
            Require(ctx, false);
            // The whole H15-owned fixture goes under ctx.Hazards: its H15_Crumblewalk child must stay a child of the fixture
            // (BuildFixtureGeometry re-finds it by name in Awake) and must be under the host's hazardRoots (K10 analogue).
            Remove(ctx.Hazards, SoloFixtureName);
            var go = new GameObject(SoloFixtureName);
            Adopt(go, ctx.Hazards);
            go.transform.SetPositionAndRotation(Lep003Bay.SoloOrigin, Quaternion.identity);
            var fx = go.AddComponent<CourseCrumblewalkSoloFixture>();
            fx.BuildFixtureGeometry();                      // idempotent; deck 12x12, pit 4x8 with a 1.0 m catch deck (accepted deviation)
            if (fx.Crumblewalk != null)
            {
                fx.Crumblewalk.actor = ctx.Actor;
                string v = fx.Crumblewalk.ValidateConfiguration();
                if (v != null) ctx.Warnings.Add("EXP-03 Hazard Solo: " + v);
            }
            else ctx.Warnings.Add("EXP-03 Hazard Solo: the solo fixture did not create its Crumblewalk");

            SetAnchor(ctx.StartAnchor, Lep003Bay.SoloStand, 0f);
            SetObserver(ctx.ObserverAnchor, new Vector3(7f, 3.5f, 20f), new Vector3(0f, 1f, 24f));   // LAB.CAM.SoloClose
            ctx.Note(Line("H15.SOLO.Fixture", Lep003Bay.SoloOrigin, new Vector3(12f, 1.5f, 12f), "CourseCrumblewalkSoloFixture, pit 4x8, catch deck -1.0 (S03 deviation, pending HCD)"));
            ctx.Note(Line("LAB.ANCHOR.SoloStand", Lep003Bay.SoloStand, Vector3.zero, "start"));
            ctx.Note(Line("LAB.CAM.SoloClose", new Vector3(7f, 3.5f, 20f), Vector3.zero, "observer"));
            ctx.Warnings.Add("EXP-03 Hazard Solo: shallow 1.0 m pit instead of design 04's fall zone + -6 catch deck (S03 deviation, accepted pending HCD); no CourseRun.");
        }

        public void BuildModuleSolo(Lep003BuildContext ctx, GameObject modulePrefab)
        {
            Require(ctx, true);
            InstantiateModule(ctx, modulePrefab);
            // Hazard-free: plain static stand-ins at the tile footprints so the route stays testable (not CoursePieces).
            var missing = new List<string>();
            var mat = Mat(MatStandIn, missing);
            Remove(ctx.Course, StandInRootName);
            var siRoot = new GameObject(StandInRootName);
            Adopt(siRoot, ctx.Course);
            siRoot.transform.SetPositionAndRotation(Lep003Bay.Origin, Quaternion.identity);
            foreach (var t in L.Tiles())
            {
                Cube(StandInPrefix + t.id, siRoot.transform, t, mat);
                ctx.Note(Line(StandInPrefix + t.id, Lep003Bay.ToWorld(new Vector3((float)t.CX, (float)t.CY, (float)t.CZ)),
                              new Vector3((float)t.SX, (float)t.SY, (float)t.SZ), "Module Solo static stand-in for H15 tile " + t.id));
            }
            foreach (var m in missing) ctx.Warnings.Add("EXP-03: material " + m + " not found");
            SetModuleAnchors(ctx);
            NoteModule(ctx);
            ctx.Warnings.Add("EXP-03 Module Solo: H15 tiles replaced by static stand-ins (SI_*); falls still return to the active checkpoint.");
        }

        public void BuildComposition(Lep003BuildContext ctx, GameObject modulePrefab)
        {
            Require(ctx, true);
            InstantiateModule(ctx, modulePrefab);
            var core = Group(ctx, CoreGroupName, "M09.H15.CORE", L.CoreGroupOrigin, L.CoreTileCount, L.CoreIds, L.GroupCore);
            var fin = Group(ctx, FinaleGroupName, "M09.H15.FINALE", L.FinaleGroupOrigin, L.FinaleTileCount, L.FinaleIds, L.GroupFinale);
            // K10: tiles never under run.pieceRoots (= ctx.Course)
            foreach (var c in new[] { core, fin })
                if (c != null && ctx.Course != null && c.transform.IsChildOf(ctx.Course))
                    ctx.Warnings.Add("EXP-03 K10 FAIL: " + c.name + " is under the run's piece root");
            SetModuleAnchors(ctx);
            NoteModule(ctx);
            ctx.Warnings.Add("EXP-03: C1 Cracking 0.9 s (README §4 learning tile; HCD open decision 3), others 0.6 s — TEMP.");
            ctx.Warnings.Add("EXP-03: exit = CourseFinishZone practice finish on P2 (HCD open decision 6); exit apron closed by the module's 2.5 m backstop (Gate 4 short-apron fix).");
        }

        // =====================================================================================================================
        // Helpers — packages
        // =====================================================================================================================
        static void Require(Lep003BuildContext ctx, bool needsCourse)
        {
            if (ctx == null) throw new ArgumentNullException("ctx");
            if (ctx.Hazards == null) throw new ArgumentException("[EXP-03] ctx.Hazards is null");
            if (needsCourse && ctx.Course == null) throw new ArgumentException("[EXP-03] ctx.Course is null");
        }

        static GameObject InstantiateModule(Lep003BuildContext ctx, GameObject prefab)
        {
            if (prefab == null) throw new ArgumentNullException("modulePrefab", "[EXP-03] BuildModulePrefab returned no prefab");
            Remove(ctx.Course, L.ModuleName);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, ctx.Course);
            go.name = L.ModuleName;
            ctx.PlaceLocal(go.transform, Vector3.zero, 0f);
            var module = go.GetComponent<CourseModule>();
            if (module != null)
            {
                var b = L.Bounds;
                module.boundsCenter = Lep003Bay.ToWorld(new Vector3((float)b.CX, (float)b.CY, (float)b.CZ));   // CourseModule bounds are world space
                module.boundsSize = new Vector3((float)b.SX, (float)b.SY, (float)b.SZ);
                PrefabUtility.RecordPrefabInstancePropertyModifications(module);
            }
            var failures = L.CheckConstraints();
            foreach (var f in failures) ctx.Warnings.Add("EXP-03 K-FAIL " + f);
            return go;
        }

        /// <summary>
        /// One H15 group: placed at its take-off pad edge, filled by CourseCrumblewalk.GenerateStraightLayout (V2 standard core:
        /// 2.0 x 3.0 tiles, 3.0 m gaps), renamed to the layout ids, per-tile Cracking override from the layout, then
        /// BuildProxyGeometry. Every generated tile top is checked against the layout table (± 1 cm).
        /// </summary>
        static CourseCrumblewalk Group(Lep003BuildContext ctx, string name, string pieceId, Exp03Point origin, int count, string[] ids, string group)
        {
            Remove(ctx.Hazards, name);
            var go = new GameObject(name);
            Adopt(go, ctx.Hazards);
            ctx.PlaceLocal(go.transform, new Vector3((float)origin.x, (float)origin.y, (float)origin.z), (float)origin.yaw);
            var c = go.AddComponent<CourseCrumblewalk>();
            c.pieceId = pieceId;
            c.tiles = new CrumbleTileSpec[0];
            c.tileThickness = (float)L.TileThickness;
            c.layoutCount = count;
            c.layoutTileSize = new Vector2((float)L.TileWidth, (float)L.TileLength);
            c.layoutGap = (float)L.Gap;
            c.crackTime = (float)L.CrackStandard;
            c.absentTime = (float)L.AbsentTime;
            c.restoreTime = (float)L.RestoreTime;
            c.triggerMode = CourseCrumblewalk.TriggerMode.Contact;
            c.contactRiseFilter = 0f;      // H15 P11 deviation (no hop-without-crack)
            c.contactInset = 0f;           // H15 P12 deviation (no rim standing)
            c.sequenceMode = false;
            c.restoreOnPlayerRespawn = false;   // H15 P18 default (HCD decision 4)
            c.actor = ctx.Actor;
            c.GenerateStraightLayout();

            var expected = L.TilesOf(group);
            for (int i = 0; i < c.tiles.Length && i < ids.Length; i++)
            {
                c.tiles[i].id = ids[i];
                c.tiles[i].crackTimeOverride = Math.Abs(expected[i].crack - L.CrackStandard) > 1e-6 ? (float)expected[i].crack : 0f;
            }
            c.BuildProxyGeometry();

            for (int i = 0; i < c.tiles.Length; i++)
            {
                Vector3 got = go.transform.TransformPoint(c.tiles[i].localTop);
                Vector3 want = Lep003Bay.ToWorld(new Vector3((float)expected[i].CX, (float)expected[i].Top, (float)expected[i].CZ));
                if ((got - want).magnitude > 0.01f)
                    ctx.Warnings.Add("EXP-03 tile " + c.tiles[i].id + " generated at " + got + " but the layout says " + want);
                ctx.Note(Line("H15." + c.tiles[i].id, got, new Vector3((float)expected[i].SX, (float)L.TileThickness, (float)expected[i].SZ),
                              name + " tile top, yaw " + expected[i].yaw + ", crack " + expected[i].crack.ToString("0.0", CultureInfo.InvariantCulture) + " s (TEMP)"));
            }
            string v = c.ValidateConfiguration();
            if (v != null) ctx.Warnings.Add("EXP-03 " + name + ": " + v);
            return c;
        }

        static void SetModuleAnchors(Lep003BuildContext ctx)
        {
            SetAnchor(ctx.StartAnchor, Lep003Bay.EntryAnchor, 0f);
            var o = L.ObserverLocal;
            Vector3 eye = Lep003Bay.ToWorld(new Vector3((float)o.x, (float)o.y, (float)o.z));
            SetObserver(ctx.ObserverAnchor, eye, new Vector3(0f, 0f, eye.z));   // design 04 §4.4 BaySideEast, looking -X
        }

        static void NoteModule(Lep003BuildContext ctx)
        {
            foreach (var p in L.Pads())
                ctx.Note(Line(p.id, W(p), S(p), "solid pad, top 0"));
            foreach (var w in L.Walls())
                ctx.Note(Line(w.id, W(w), S(w), "enclosure wall, top 2.5, bottom -4.4"));
            foreach (var t in L.Triggers())
                ctx.Note(Line(t.id, W(t), S(t), "trigger"));
            foreach (var rp in L.RespawnPoints())
                ctx.Note(Line(rp.id, Lep003Bay.ToWorld(new Vector3((float)rp.x, (float)rp.y, (float)rp.z)), Vector3.zero, "respawn yaw " + rp.yaw));
            ctx.Note(Line("LAB.ANCHOR.BayEntry", Lep003Bay.EntryAnchor, Vector3.zero, "start"));
            var o = L.ObserverLocal;
            ctx.Note(Line("LAB.CAM.BaySideEast", Lep003Bay.ToWorld(new Vector3((float)o.x, (float)o.y, (float)o.z)), Vector3.zero, "observer, looks -X"));
        }

        static void SetAnchor(Transform t, Vector3 world, float yaw)
        {
            if (t == null) return;
            t.SetPositionAndRotation(world, Quaternion.Euler(0f, yaw, 0f));
        }

        static void SetObserver(Transform t, Vector3 eye, Vector3 lookAt)
        {
            if (t == null) return;
            t.SetPositionAndRotation(eye, Quaternion.LookRotation(lookAt - eye, Vector3.up));
        }

        // =====================================================================================================================
        // Helpers — geometry
        // =====================================================================================================================
        static CourseCheckpoint Checkpoint(Transform parent, Exp03Box gate, Exp03Point rp, string id, string label, int order)
        {
            var go = Trigger(id, parent, gate);
            var cp = go.AddComponent<CourseCheckpoint>();
            cp.pieceId = id;
            cp.displayName = label;
            cp.order = order;
            var r = Go("Respawn", go.transform);
            r.position = go.transform.parent.TransformPoint(new Vector3((float)rp.x, (float)rp.y, (float)rp.z));
            r.rotation = Quaternion.Euler(0f, (float)rp.yaw, 0f);
            cp.respawnPoint = r;
            return cp;
        }

        /// <summary>An unscaled GameObject at the box centre with a trigger BoxCollider of the box size.</summary>
        static GameObject Trigger(string name, Transform parent, Exp03Box b)
        {
            var t = Go(name, parent);
            t.localPosition = new Vector3((float)b.CX, (float)b.CY, (float)b.CZ);
            t.localRotation = Quaternion.identity;
            var box = t.gameObject.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = Vector3.zero;
            box.size = new Vector3((float)b.SX, (float)b.SY, (float)b.SZ);
            return t.gameObject;
        }

        /// <summary>A scaled cube primitive (BoxCollider kept, non-trigger) filling the axis-aligned box.</summary>
        static GameObject Cube(string name, Transform parent, Exp03Box b, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Adopt(go, parent);
            go.transform.localPosition = new Vector3((float)b.CX, (float)b.CY, (float)b.CZ);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3((float)b.SX, (float)b.SY, (float)b.SZ);
            var r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            return go;
        }

        /// <summary>A flat, collider-free quad facing up (visual only — never a K5 surface).</summary>
        static void FlatMarker(string name, Transform parent, Vector3 localPos, Vector2 sizeXZ, Material mat, bool shadows)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var col = q.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
            q.name = name;
            Adopt(q, parent);
            q.transform.localPosition = localPos;
            q.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            q.transform.localScale = new Vector3(sizeXZ.x, sizeXZ.y, 1f);
            var r = q.GetComponent<Renderer>();
            if (r != null)
            {
                if (mat != null) r.sharedMaterial = mat;
                r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
        }

        static Transform Point(string name, Transform parent, Exp03Point p)
        {
            var t = Go(name, parent);
            t.localPosition = new Vector3((float)p.x, (float)p.y, (float)p.z);
            t.localRotation = Quaternion.Euler(0f, (float)p.yaw, 0f);
            return t;
        }

        static Transform Go(string name, Transform parent)
        {
            var go = new GameObject(name);
            Adopt(go, parent);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        /// <summary>New objects are created in the active scene; move them to the parent's scene (e.g. the prefab preview scene).</summary>
        static void Adopt(GameObject go, Transform parent)
        {
            if (parent == null) return;
            var scene = parent.gameObject.scene;
            if (go.transform.parent == null && go.scene != scene && scene.IsValid()) SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetParent(parent, false);
            go.layer = 0;   // Default
        }

        static void Remove(Transform parent, string name)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var c = parent.GetChild(i);
                if (c.name == name) Object.DestroyImmediate(c.gameObject);
            }
        }

        static Material Mat(string file, List<string> missing)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatRoot + file + ".mat");
            if (m == null && !missing.Contains(file)) missing.Add(file);
            return m;
        }

        static void EnsureFolder(string assetFolder)
        {
            if (AssetDatabase.IsValidFolder(assetFolder)) return;
            string parent = Path.GetDirectoryName(assetFolder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(assetFolder));
        }

        static Vector3 W(Exp03Box b) { return Lep003Bay.ToWorld(new Vector3((float)b.CX, (float)b.CY, (float)b.CZ)); }
        static Vector3 S(Exp03Box b) { return new Vector3((float)b.SX, (float)b.SY, (float)b.SZ); }

        static string Line(string id, Vector3 world, Vector3 size, string notes)
        {
            return "EXP-03 | " + id + " | world " + V3(world) + " | size " + V3(size) + " | " + notes;
        }

        static string V3(Vector3 v)
        {
            return "(" + v.x.ToString("0.###", CultureInfo.InvariantCulture) + ", " + v.y.ToString("0.###", CultureInfo.InvariantCulture) + ", " +
                   v.z.ToString("0.###", CultureInfo.InvariantCulture) + ")";
        }

        static void Log(StringBuilder log, string line)
        {
            if (log != null) log.AppendLine(line);
        }
    }
}
