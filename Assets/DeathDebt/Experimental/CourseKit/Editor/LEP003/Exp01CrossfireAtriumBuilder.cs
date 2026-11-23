// TNC-LEP-003 S04/S05 — EXP-01 Crossfire Atrium builder (M07 module + H10 Pulse Floor + Linear Cannon lane).
// Editor-only (assembly DeathDebt.Experimental.CourseKit.Lep003.Editor). Implements the orchestrator's ILep003ExperimentBuilder.
// All numbers are TEMP (not HCD approved). Layout: Exp01CrossfireAtriumLayout.cs. Report: method\drafts\S04_EXP01\REPORT.md.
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
using Object = UnityEngine.Object;

namespace DeathDebt.Experimental.CourseKit.Lep003Editor
{
    public sealed class Exp01CrossfireAtriumBuilder : ILep003ExperimentBuilder
    {
        public string ExperimentId { get { return Exp01Layout.ExperimentId; } }
        public string ModuleId { get { return Exp01Layout.ModuleId; } }
        public string DisplayName { get { return Exp01Layout.DisplayName; } }

        const string H10PieceId = "H10-EXP01";
        const string MaterialPrefix = "LEP003_EXP01_";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // =========================================================================================================
        // Module prefab (hazard-free)
        // =========================================================================================================

        public GameObject BuildModulePrefab(string prefabFolder, StringBuilder log)
        {
            if (string.IsNullOrEmpty(prefabFolder)) prefabFolder = "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003";
            EnsureFolder(prefabFolder);
            var mats = new Materials(prefabFolder + "/Materials", log);
            string path = prefabFolder + "/" + Exp01Layout.ModuleName + ".prefab";

            // Built in a preview scene so the open lab scene is never touched by the temporary hierarchy. If the editor refuses
            // that (not verified in Unity by this lane), the same build runs once in the active scene and is destroyed afterwards.
            GameObject prefab = null;
            Scene preview = EditorSceneManager.NewPreviewScene();
            try { prefab = BuildAndSave(path, mats, log, preview); }
            catch (Exception e)
            {
                if (log != null) log.AppendLine("[EXP-01] preview-scene build failed (" + e.Message + "); retrying in the active scene");
            }
            finally { EditorSceneManager.ClosePreviewScene(preview); }
            if (prefab == null) prefab = BuildAndSave(path, mats, log, default(Scene));
            if (log != null) log.AppendLine("[EXP-01] module prefab saved: " + path + " (GUID " + AssetDatabase.AssetPathToGUID(path) + ")");
            return prefab;
        }

        static GameObject BuildAndSave(string path, Materials mats, StringBuilder log, Scene scene)
        {
            var root = new GameObject(Exp01Layout.ModuleName);
            if (scene.IsValid()) SceneManager.MoveGameObjectToScene(root, scene);
            try
            {
                BuildModuleHierarchy(root.transform, mats, log);
                bool ok;
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, path, out ok);
                if (!ok || prefab == null) throw new InvalidOperationException("EXP-01: could not save " + path);
                return prefab;
            }
            finally { Object.DestroyImmediate(root); }
        }

        static void BuildModuleHierarchy(Transform root, Materials mats, StringBuilder log)
        {
            var geo = Group(root, "Geometry");
            foreach (var b in Exp01Layout.Boxes) MakeBox(geo, b, mats);
            var grille = geo.Find("M07.BAY.Grille");
            grille.gameObject.AddComponent<HazardPassThrough>();
            BuildGrilleBars(grille, mats);

            // sockets and mount
            var sockets = Group(root, "Sockets");
            var entry = Marker(sockets, "M07.S.Entry", Exp01Layout.EntrySocket, 0f);
            var exit = Marker(sockets, "M07.S.Exit", Exp01Layout.ExitSocket, 0f);
            Marker(sockets, "M07.S.ExitDoor (room exit doorway, informational)", Exp01Layout.ExitDoor, 0f);
            var mount = Marker(root, "M07.MNT.C1 (Linear Cannon mount, floor level)", Exp01Layout.Mount, Exp01Layout.MountYaw);

            // course pieces (owned by the selection's CourseRun: run.pieceRoots = [Course])
            var course = Group(root, "CoursePieces");
            var cp = MakeCheckpoint(course);
            var finish = MakeFinishZone(course, mats);
            var fall = MakeFallZone(course);

            var module = root.gameObject.AddComponent<CourseModule>();
            module.moduleId = Exp01Layout.ModuleName;
            module.displayName = "M07 Crossfire Atrium";
            module.revision = Exp01Layout.Version;
            module.order = 0;
            module.isStart = true;
            module.isFinish = true;
            module.boundsCenter = Exp01Layout.BoundsCenterWorld;   // world at the bay placement; recaptured per instance
            module.boundsSize = Exp01Layout.BoundsSize;
            module.entry = entry;
            module.exit = exit;
            module.checkpoint = cp;
            module.requiredAbilities = CourseAbility.Walk;          // flat floor, 3 m doorways, no jump / crouch / slide needed
            module.pieces = new CoursePiece[] { cp, finish, fall };   // no start zone (D-LAB-06, see Exp01Layout)
            module.sphere = SphereFeasibility.Unknown;
            module.sphereNote = "Bonus sphere excluded this milestone (work order).";
            module.designNotes =
                "EXP-01 v0.1.0-draft (TNC-LEP-003 S04). Hazard-free M07: H10 Pulse Floor and the Linear Cannon are added by the " +
                "Composition package. Rev 3.1 Gate 4: back wall at z>=0 (no overlap with the entry pad), walls 3.5 m, bay window " +
                "z 6-13 (exit landing out of the cannon's reach), Rev B: P1 on C1 so the real 0.59 m shot reaches ~33 % of the floor, " +
                "pylons 3.5 m, protected cover route with one 3.9 m hop (Exp01CannonLane). " +
                "CP.01 gate 2.0 m deep; no start zone (D-LAB-06: no race clock / countdown lock); finish = practice exit marker. TEMP.";
            module.hcdApproval = "PENDING";

            var lane = root.gameObject.AddComponent<Exp01CannonLane>();
            lane.laneId = Exp01Layout.LaneId;
            lane.mount = mount;
            lane.muzzleHeight = Exp01Layout.MuzzleHeight;
            lane.muzzleHeightMin = Exp01Layout.MuzzleHeightMin;
            lane.muzzleHeightMax = Exp01Layout.MuzzleHeightMax;
            lane.muzzleRadius = Exp01Layout.MuzzleRadius;
            lane.fanYawMin = Exp01Layout.FanYawMin;
            lane.fanYawMax = Exp01Layout.FanYawMax;
            lane.maxFlightMetres = Exp01Layout.MaxFlight;
            lane.barrelSide = Exp01Layout.BarrelSide;
            lane.barrelForward = Exp01Layout.BarrelForward;
            lane.geometryHalfExtent = Exp01Layout.GeometryHalf;
            lane.hitDistance = Exp01Layout.HitDistance;
            lane.gridOriginLocal = new Vector3(0f, 0f, Exp01Layout.GridZ0);
            lane.blockedCells = (string[])Exp01Layout.BlockedCells.Clone();
            lane.protectedCells = (string[])Exp01Layout.ProtectedCells.Clone();
            lane.standardRouteLocal = (Vector3[])Exp01Layout.StandardRoute.Clone();
            lane.coverRouteLocal = (Vector3[])Exp01Layout.CoverRoute.Clone();
            lane.coverRouteExposedSegment = Exp01Layout.CoverRouteExposedSegment;
            lane.stagingIndex = Exp01Layout.StagingIndex;
            lane.cover = new[]
            {
                geo.Find("M07.COV.P1").GetComponent<Collider>(), geo.Find("M07.COV.P2").GetComponent<Collider>(),
                geo.Find("M07.COV.BAF").GetComponent<Collider>()
            };
            if (log != null) log.AppendLine("[EXP-01] M07 hierarchy: " + Exp01Layout.Boxes.Length + " boxes, 3 course pieces (CP.01, finish, fall zone; no start zone), lane " + lane.laneId);
        }

        static void BuildGrilleBars(Transform grille, Materials mats)
        {
            // visual only: vertical bars every 0.4 m + top and bottom rails (no colliders: the parent's box blocks the player)
            var bars = Group(grille, "Bars (visual only)");
            float x = -6.625f;
            for (float z = Exp01Layout.WindowZ0 + 0.2f; z < Exp01Layout.WindowZ1 - 0.1f; z += 0.4f)
                VisualCube(bars, "Bar", new Vector3(x, Exp01Layout.WallHeight * 0.5f, z), new Vector3(0.06f, Exp01Layout.WallHeight, 0.06f), mats.Get("Grille"));
            float mid = (Exp01Layout.WindowZ0 + Exp01Layout.WindowZ1) * 0.5f, len = Exp01Layout.WindowZ1 - Exp01Layout.WindowZ0;
            VisualCube(bars, "Rail.Top", new Vector3(x, Exp01Layout.WallHeight - 0.05f, mid), new Vector3(0.1f, 0.1f, len), mats.Get("Grille"));
            VisualCube(bars, "Rail.Bottom", new Vector3(x, 0.05f, mid), new Vector3(0.1f, 0.1f, len), mats.Get("Grille"));
        }

        static CourseCheckpoint MakeCheckpoint(Transform parent)
        {
            var go = new GameObject("M07.CP.01 (checkpoint gate)");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Exp01Layout.CheckpointPos;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, Exp01Layout.CheckpointTriggerSize.y * 0.5f, 0f);
            box.size = Exp01Layout.CheckpointTriggerSize;
            var cp = go.AddComponent<CourseCheckpoint>();
            cp.pieceId = "M07.CP.01";
            cp.displayName = "M07 Entry";
            cp.order = 1;
            var respawn = new GameObject("Respawn (feet, facing +Z)");
            respawn.transform.SetParent(go.transform, false);
            respawn.transform.localPosition = Exp01Layout.RespawnPos - Exp01Layout.CheckpointPos;
            respawn.transform.localRotation = Quaternion.identity;
            cp.respawnPoint = respawn.transform;
            return cp;
        }

        static CourseFinishZone MakeFinishZone(Transform parent, Materials mats)
        {
            var go = new GameObject("M07.FINISH (finish zone)");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Exp01Layout.FinishZonePos;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, Exp01Layout.FinishZoneSize.y * 0.5f, 0f);
            box.size = Exp01Layout.FinishZoneSize;
            var zone = go.AddComponent<CourseFinishZone>();
            zone.pieceId = "M07.FINISH";
            FlatQuad(go.transform, "FinishLine", new Vector3(0f, 0.02f, -Exp01Layout.FinishZoneSize.z * 0.5f), new Vector2(Exp01Layout.FinishZoneSize.x, 0.3f), mats.Get("Exit"));
            return zone;
        }

        static CourseFallZone MakeFallZone(Transform parent)
        {
            var go = new GameObject("M07.FZ.SAFETY (fall zone, player only)");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Exp01Layout.FallZonePos;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = Exp01Layout.FallZoneSize;
            var zone = go.AddComponent<CourseFallZone>();
            zone.pieceId = "M07.FZ.SAFETY";
            zone.message = "Fell out of the Crossfire Atrium";
            zone.carryablesAreLost = false;
            return zone;
        }

        // =========================================================================================================
        // Packages
        // =========================================================================================================

        public void BuildModuleSolo(Lep003BuildContext ctx, GameObject modulePrefab)
        {
            var module = PlaceModule(ctx, modulePrefab);
            SetAnchors(ctx, false);
            Note(ctx, "MODE ModuleSolo: no hazards, no cannon (README §7.4 C-6).");
            LogModule(ctx, module);
        }

        public void BuildComposition(Lep003BuildContext ctx, GameObject modulePrefab)
        {
            var module = PlaceModule(ctx, modulePrefab);
            SetAnchors(ctx, false);
            LogModule(ctx, module);

            // H10 Pulse Floor on the M07 grid (E1 + cannon = the README §8 ladder rung "E1+C")
            var pf = MakePulseFloor(ctx, Lep003Bay.ToWorld(new Vector3(0f, 0f, Exp01Layout.GridZ0)), forModule: true);

            // Linear Cannon: the parallel cannon lane owns the cannon; this lane owns its mount pose and firing lane.
            var lane = module.GetComponent<Exp01CannonLane>();
            GameObject cannon = null;
            var hook = Lep003Hooks.PlaceLinearCannon;
            if (hook != null)
            {
                try { cannon = hook(ctx, Exp01Layout.Mount, Exp01Layout.MountYaw, Exp01Layout.LaneId); }
                catch (Exception e)
                {
                    ctx.Warnings.Add("EXP-01: Lep003Hooks.PlaceLinearCannon threw " + e.GetType().Name + ": " + e.Message + " — inert placeholder used instead.");
                    Debug.LogException(e);
                    cannon = null;
                }
            }
            bool placeholder = cannon == null;
            if (placeholder)
            {
                cannon = MakeCannonPlaceholder(ctx);
                ctx.Warnings.Add("EXP-01 [B-7 BLOCKER]: no Linear Cannon was placed (Lep003Hooks.PlaceLinearCannon " +
                                 (hook == null ? "is null" : "returned null") + "). An INERT placeholder stands at M07.MNT.C1 (" +
                                 V3(Lep003Bay.ToWorld(Exp01Layout.Mount)) + " world, yaw " + F(Exp01Layout.MountYaw) +
                                 "). EXP-01 is NOT complete without the functioning Linear Cannon.");
            }
            if (lane != null)
            {
                lane.cannonRoot = cannon;
                lane.cannonIsPlaceholder = placeholder;
                if (!placeholder) MeasureMuzzles(ctx, lane, cannon);
                PrefabUtility.RecordPrefabInstancePropertyModifications(lane);
            }
            Note(ctx, "EXP01.CANNON | " + (placeholder ? "PLACEHOLDER (inert)" : "cannon lane root '" + cannon.name + "'") +
                      " | world " + V3(Lep003Bay.ToWorld(Exp01Layout.Mount)) + " yaw " + F(Exp01Layout.MountYaw) +
                      " | lane " + Exp01Layout.LaneId + ", muzzle " + F(Exp01Layout.MuzzleHeight) + " m (allowed " +
                      F(Exp01Layout.MuzzleHeightMin) + "-" + F(Exp01Layout.MuzzleHeightMax) + "), fan yaw " +
                      F(Exp01Layout.FanYawMin) + "-" + F(Exp01Layout.FanYawMax) + ", max flight " + F(Exp01Layout.MaxFlight) + " m");

            ctx.Warnings.Add("EXP-01 OPEN HCD QUESTION: README §6.7/§7.1 proposes forcing H10 to Light while the cannon is on (no double " +
                             "Health charge before a unified impact policy). NOT implemented: H10 stays Medium (TEMP 10 HP, HCD B-6); the " +
                             "cannon lane must show one health effect per projectile hit.");
            ctx.Warnings.Add("EXP-01: E1 pockets with pylons C1/E3 (G1 hot: B1 C2 D2 D3) accepted via SR-5 " +
                             "(quiet window " + F(pf != null ? QuietSeconds(pf) : 0f) + " s >= 1.79 s). See REPORT §4.");
            SelfCheckCover(ctx, lane);
        }

        public void BuildHazardSolo(Lep003BuildContext ctx)
        {
            var mats = new Materials((string.IsNullOrEmpty(ctx.PrefabFolder) ? "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003" : ctx.PrefabFolder) + "/Materials", null);
            var fixture = Fresh(ctx.Course, "H10_SoloFixture (12 x 12 m deck)");
            foreach (var b in Exp01Layout.SoloBoxes)
            {
                // solo boxes are authored in WORLD coordinates around LAB.SOLO.Origin; the fixture root sits at the world origin
                MakeBox(fixture, b, mats);
                Note(ctx, b.id + " | world " + V3(b.Center) + " | size " + V3(b.Size) + " | " + b.note);
            }
            var pf = MakePulseFloor(ctx, Exp01Layout.SoloGridOrigin, forModule: false);
            SetAnchors(ctx, true);
            Note(ctx, "MODE HazardSolo: H10 L1 Stripes, Medium (TEMP), no module, no cannon (C-6). Solo origin " + V3(Lep003Bay.SoloOrigin) +
                      ", grid z " + F(Exp01Layout.SoloGridOrigin.z) + "-" + F(Exp01Layout.SoloGridOrigin.z + 10f) + ".");
            if (pf == null) ctx.Warnings.Add("EXP-01 Hazard Solo: H10 piece missing.");
        }

        // ---- package helpers ----------------------------------------------------------------------------------

        static CourseModule PlaceModule(Lep003BuildContext ctx, GameObject modulePrefab)
        {
            if (modulePrefab == null) throw new ArgumentNullException("modulePrefab", "EXP-01: BuildModulePrefab must run first");
            RemoveChild(ctx.Course, Exp01Layout.ModuleName);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(modulePrefab, ctx.Course);
            inst.name = Exp01Layout.ModuleName;
            inst.transform.SetPositionAndRotation(Lep003Bay.Origin, Quaternion.identity);
            inst.transform.localScale = Vector3.one;

            var module = inst.GetComponent<CourseModule>();
            module.CaptureBounds();
            PrefabUtility.RecordPrefabInstancePropertyModifications(module);

            if (ctx.Run != null)
            {
                var cp = inst.GetComponentInChildren<CourseCheckpoint>(true);
                ctx.Run.checkpoints = cp != null ? new[] { cp } : new CourseCheckpoint[0];
                ctx.Run.startZone = null;   // D-LAB-06: no race clock, so no dwell/countdown movement lock (matches EXP-02)
                ctx.Run.finishZone = inst.GetComponentInChildren<CourseFinishZone>(true);
                EditorUtility.SetDirty(ctx.Run);
            }
            else ctx.Warnings.Add("EXP-01 " + ctx.Kind + ": ctx.Run is null — checkpoint, finish and fall return have no run.");
            ctx.Warnings.Add("D-LAB-06 open: M07 has no CourseStartZone (no race clock, no countdown lock; CP.01 respawn is free). " +
                             "M07.FINISH is a practice exit marker only. Add a start zone only with an HCD race-clock decision and a respawn outside it.");
            return module;
        }

        static void SetAnchors(Lep003BuildContext ctx, bool solo)
        {
            if (ctx.StartAnchor != null)
            {
                // Module Solo / Composition: LAB.ANCHOR.BayEntry on the permanent pad (cannon-shadowed by the baffle).
                // Hazard Solo: LAB.ANCHOR.SoloStand (design 04 §4.3), outside every H10 hit volume at phase 0.
                ctx.StartAnchor.SetPositionAndRotation(solo ? Lep003Bay.SoloStand : Lep003Bay.EntryAnchor, Quaternion.identity);
                Note(ctx, "ANCHOR.Start | world " + V3(ctx.StartAnchor.position) + " yaw 0 | " + (solo ? "LAB.ANCHOR.SoloStand" : "LAB.ANCHOR.BayEntry"));
            }
            if (ctx.ObserverAnchor != null)
            {
                Vector3 p = solo ? Exp01Layout.SoloObserverWorld : Exp01Layout.ObserverWorld;
                Vector3 look = solo ? Exp01Layout.SoloObserverLookAtWorld : Exp01Layout.ObserverLookAtWorld;
                ctx.ObserverAnchor.SetPositionAndRotation(p, Quaternion.LookRotation(look - p, Vector3.up));
                Note(ctx, "ANCHOR.Observer | world " + V3(p) + " looking at " + V3(look) + " | " + (solo ? "LAB.CAM.SoloClose" : "EXP-01 overview (grid + cannon bay)"));
            }
        }

        static PulseFloorPiece MakePulseFloor(Lep003BuildContext ctx, Vector3 worldGridOrigin, bool forModule)
        {
            var go = Fresh(ctx.Hazards, forModule ? "H10_PulseFloor (EXP-01 Composition)" : "H10_PulseFloor (Hazard Solo)");
            go.transform.SetPositionAndRotation(worldGridOrigin, Quaternion.identity);
            var pf = go.gameObject.AddComponent<PulseFloorPiece>();   // edit mode: no Awake; the fields below are the authored state
            pf.pieceId = H10PieceId;
            pf.columns = 6; pf.rows = 5; pf.tileSize = 2f;
            pf.severity = PulseFloorSeverity.Medium;                  // HCD B-6 baseline, TEMP 10 HP
            pf.seed = 1;
            pf.order = PulseFloorOrder.SeededPermutationPerCycle;
            pf.autoRun = true;
            pf.singleFloorCollider = false;                           // the module / deck provides one continuous floor collider
            pf.buildLandings = false;
            if (forModule)
            {
                pf.blockedCells = (string[])Exp01Layout.BlockedCells.Clone();
                pf.ApplyPatternPreset(PulseFloorPattern.E1_Diagonal);   // README §8: the cannon layer goes with E1 (never L1)
                pf.sideOverhang = 0.15f;                              // walls 0.5 m outside the grid − capsule radius 0.35
                pf.landingDepth = 3f;                                 // entry / exit landings are 3 m deep
            }
            else
            {
                pf.blockedCells = new string[0];
                pf.ApplyPatternPreset(PulseFloorPattern.L1_Stripes);  // learnable setup in Hazard Solo
                pf.sideOverhang = 0f;                                 // rails stand on the grid edge
                pf.landingDepth = 2f;                                 // deck margins are 1 m; the push target stays within ~0.45 m
            }
            pf.BuildProxyGeometry();
            string err = pf.ValidateConfiguration();
            if (err != null) ctx.Warnings.Add("EXP-01 " + ctx.Kind + ": H10 configuration refused by its own rules: " + err);
            Note(ctx, "H10.PulseFloor | world " + V3(worldGridOrigin) + " (grid near edge, row A) | 6 x 5 x 2.0 m | " + pf.pattern +
                      ", " + pf.severity + " (TEMP), seed 1, stride " + F(pf.strideSeconds) + " rest " + F(pf.restSeconds) +
                      ", blocked " + string.Join(",", pf.blockedCells) + ", quiet window " + F(QuietSeconds(pf)) + " s" +
                      (err == null ? "" : " | INVALID: " + err));
            return pf;
        }

        /// <summary>Configured quiet window per cycle (s) = stride + rest − Warning − Active (the piece's own property needs Play Mode).</summary>
        static float QuietSeconds(PulseFloorPiece pf) { return pf.strideSeconds + pf.restSeconds - pf.warningSeconds - pf.activeSeconds; }

        static GameObject MakeCannonPlaceholder(Lep003BuildContext ctx)
        {
            var root = Fresh(ctx.Hazards, "EXP01_LinearCannon_PLACEHOLDER (inert, no gameplay - waiting for the S05 cannon lane)");
            root.SetPositionAndRotation(Lep003Bay.ToWorld(Exp01Layout.Mount), Quaternion.Euler(0f, Exp01Layout.MountYaw, 0f));
            var mats = new Materials((string.IsNullOrEmpty(ctx.PrefabFolder) ? "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003" : ctx.PrefabFolder) + "/Materials", null);
            var m = mats.Get("Placeholder");
            LocalVisualCube(root, "Body (visual only)", new Vector3(0f, 0.45f, 0f), new Vector3(0.9f, 0.9f, 0.9f), m);
            LocalVisualCube(root, "Barrel (visual only, points along the rest aim)", new Vector3(0f, Exp01Layout.MuzzleHeight, 0.6f), new Vector3(0.2f, 0.2f, 0.8f), m);
            return root.gameObject;
        }

        /// <summary>Reads the placed cannon's muzzles (S05 Lep003LinearCannon) and checks them against the lane envelope the cover
        /// analysis assumed: height in [min, max] above the mount floor, sideways offset from the aim line ≤ muzzleRadius.</summary>
        static void MeasureMuzzles(Lep003BuildContext ctx, Exp01CannonLane lane, GameObject cannon)
        {
            var lc = cannon.GetComponent<Lep003LinearCannon>();
            if (lc == null || lc.muzzles == null || lc.muzzles.Length == 0)
            {
                ctx.Warnings.Add("EXP-01: the placed cannon exposes no muzzles; lane muzzle height stays " + F(lane.muzzleHeight) + " m (not measured).");
                return;
            }
            float h = 0f, side = 0f, fwd = 0f;
            int n = 0;
            foreach (var m in lc.muzzles)
            {
                if (m == null) continue;
                Vector3 l = cannon.transform.InverseTransformPoint(m.position);
                h = Mathf.Max(h, l.y); side = Mathf.Max(side, Mathf.Abs(l.x)); fwd = Mathf.Max(fwd, l.z); n++;
            }
            if (n == 0) return;
            lane.muzzleHeight = h;
            lane.barrelSide = side;      // the swept-box threat metric uses the real barrel tips
            lane.barrelForward = fwd;
            bool ok = h >= lane.muzzleHeightMin && h <= lane.muzzleHeightMax && side <= lane.muzzleRadius;
            Note(ctx, "EXP01.CANNON muzzles | " + n + " muzzle(s), height " + F(h) + " m, sideways offset " + F(side) + " m | lane envelope height " +
                      F(lane.muzzleHeightMin) + "-" + F(lane.muzzleHeightMax) + " m, offset <= " + F(lane.muzzleRadius) + " m | " + (ok ? "INSIDE" : "OUTSIDE"));
            if (!ok)
                ctx.Warnings.Add("EXP-01: the placed cannon's muzzles (height " + F(h) + " m, offset " + F(side) + " m) are OUTSIDE the cover envelope " +
                                 "(height " + F(lane.muzzleHeightMin) + "-" + F(lane.muzzleHeightMax) + " m, offset <= " + F(lane.muzzleRadius) +
                                 " m): the protected-cell proof does not cover them. Re-run the offline geometry check.");
        }

        /// <summary>Build-time self-check (edit-mode physics): each protected cell centre must be shadowed. Warnings only; EXP01_06 is the test.</summary>
        static void SelfCheckCover(Lep003BuildContext ctx, Exp01CannonLane lane)
        {
            if (lane == null) { ctx.Warnings.Add("EXP-01: Exp01CannonLane missing on the module instance."); return; }
            // Use the lab's real blocking rule (read only): geometryBlocksHazards must be ON and the mask is registry.blockingLayers.
            var registry = Object.FindFirstObjectByType<HazardRegistry>(FindObjectsInactive.Include);
            if (lane.SyncFromRegistry(registry))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(lane);
                Note(ctx, "SELFCHECK registry | geometryBlocksHazards ON | blockingLayers 0x" + lane.blockingLayers.value.ToString("X"));
            }
            else
                ctx.Warnings.Add("EXP-01 [COVER VOID]: " + (registry == null ? "no HazardRegistry in the scene" : "HazardRegistry.geometryBlocksHazards is OFF") +
                                 " — no geometry stops a Linear Cannon shot, so M07 has no cover. Self-check uses the lane default mask 0x" +
                                 lane.blockingLayers.value.ToString("X") + ".");
            Physics.SyncTransforms();
            // 1) protected cells (cell centres): thin rays from the muzzle disc AND the swept box from both barrels are blocked
            var bad = new List<string>();
            foreach (var cell in lane.protectedCells)
            {
                Vector3 local;
                if (!lane.TryCellCenterLocal(cell, out local)) { bad.Add(cell + "(?)"); continue; }
                Vector3 w = lane.LocalToWorld(local);
                if (!lane.IsShadowed(w, lane.muzzleHeight) || lane.BarrelsReaching(w) > 0) bad.Add(cell);
            }
            // 2) control: both barrels reach the centre of the exposed control cell with the real projectile box
            Vector3 c;
            bool controlOk = lane.TryCellCenterLocal(Exp01Layout.ExposedControlCell, out c) && lane.BarrelsReaching(lane.LocalToWorld(c)) == 2;
            // 3) threat level: swept-box reach (both barrels) over the standable grid, 0.5 m samples
            int total = 0, both = 0, any = 0;
            for (float x = -6f; x <= 6.001f; x += 0.5f)
                for (float z = Exp01Layout.GridZ0; z <= Exp01Layout.GridZ1 + 0.001f; z += 0.5f)
                {
                    Vector3 w = lane.LocalToWorld(new Vector3(x, 0f, z));
                    if (Physics.CheckCapsule(w + Vector3.up * 0.4f, w + Vector3.up * 1.65f, 0.34f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    total++;
                    int k = lane.BarrelsReaching(w);
                    if (k == 2) both++;
                    if (k > 0) any++;
                }
            float frac = total > 0 ? both / (float)total : 0f;
            Note(ctx, "SELFCHECK cover | protected cells " + string.Join(",", lane.protectedCells) + " | " +
                      (bad.Count == 0 ? "all blocked (thin ray + swept box)" : "NOT blocked: " + string.Join(",", bad.ToArray())) +
                      " | control " + Exp01Layout.ExposedControlCell + " reached by both barrels: " + controlOk +
                      " | swept-box reach " + both + "/" + total + " both barrels (" + F(100f * frac) + " %), " + any + " any barrel (offline 32.7 % / 43.4 %)");
            if (bad.Count > 0 || !controlOk || frac < Exp01Layout.ReachMin || frac > Exp01Layout.ReachMax)
                ctx.Warnings.Add("EXP-01 cover self-check failed (edit-mode physics): " + (bad.Count > 0 ? "not blocked " + string.Join(",", bad.ToArray()) + "; " : "") +
                                 (controlOk ? "" : "control cell " + Exp01Layout.ExposedControlCell + " not reached by both barrels; ") +
                                 "both-barrel reach " + F(100f * frac) + " % (expected " + F(100f * Exp01Layout.ReachMin) + "-" + F(100f * Exp01Layout.ReachMax) + " %)");
        }

        static void LogModule(Lep003BuildContext ctx, CourseModule module)
        {
            Note(ctx, "M07 | world " + V3(module.transform.position) + " | module-local origin = entry socket | bounds " + V3(module.boundsCenter) +
                      " size " + V3(module.boundsSize) + " | requiredAbilities " + module.requiredAbilities + " | hcdApproval " + module.hcdApproval);
            foreach (var b in Exp01Layout.Boxes)
                Note(ctx, b.id + " | world " + V3(Lep003Bay.ToWorld(b.Center)) + " | size " + V3(b.Size) + " | " + b.part + " | " + b.note);
            Note(ctx, "M07.CP.01 | respawn world " + V3(Lep003Bay.ToWorld(Exp01Layout.RespawnPos)) + " yaw 0 | gate centre " +
                      V3(Lep003Bay.ToWorld(Exp01Layout.CheckpointPos)) + " size " + V3(Exp01Layout.CheckpointTriggerSize) + " (2.0 m deep along travel)");
            Note(ctx, "M07.START | none (D-LAB-06): no dwell / countdown lock");
            Note(ctx, "M07.FINISH | world " + V3(Lep003Bay.ToWorld(Exp01Layout.FinishZonePos)) + " | size " + V3(Exp01Layout.FinishZoneSize));
            Note(ctx, "M07.FZ.SAFETY | world " + V3(Lep003Bay.ToWorld(Exp01Layout.FallZonePos)) + " | size " + V3(Exp01Layout.FallZoneSize) + " | player only");
            Note(ctx, "M07.S.Entry " + V3(Lep003Bay.ToWorld(Exp01Layout.EntrySocket)) + " | M07.S.Exit " + V3(Lep003Bay.ToWorld(Exp01Layout.ExitSocket)) + " (exit apron)");
        }

        // =========================================================================================================
        // Small helpers
        // =========================================================================================================

        sealed class Materials
        {
            readonly string folder;
            readonly StringBuilder log;
            readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
            // Existing project materials are reused first (no new asset); only the cover colour is new. TEMP greybox (cue sheet 06 §1.1).
            static readonly Dictionary<string, string> Existing = new Dictionary<string, string>
            {
                { "Structure", "Assets/DeathDebt/Experimental/CourseKit/Materials/CK_HelperStep_Lit.mat" },     // GUID 6565072772781554e9f036f9f955f881
                { "Floor", "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003/LEP003_Shell.mat" },          // GUID d71158e75e328034489498e351a59d68
                { "GridBase", "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003/LEP003_Shell.mat" },
                { "Grille", "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003/LEP003_Shell.mat" },
                { "Placeholder", "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003/LEP003_Shell.mat" },
                { "Exit", "Assets/DeathDebt/Experimental/CourseKit/Materials/CK_Finish_Unlit.mat" },              // GUID 17163e92eb926e84a8ddeb5b5dec6d07
            };
            static readonly Dictionary<string, Color> Fallback = new Dictionary<string, Color>
            {
                { "Cover", new Color(0.30f, 0.28f, 0.38f) },     // darker than the neutral structure: reads as cover, never as a hazard
                { "Structure", new Color(0.55f, 0.55f, 0.6f) },
                { "Floor", new Color(0.32f, 0.33f, 0.36f) },
                { "GridBase", new Color(0.32f, 0.33f, 0.36f) },
                { "Grille", new Color(0.32f, 0.33f, 0.36f) },
                { "Placeholder", new Color(0.32f, 0.33f, 0.36f) },
                { "Exit", new Color(1f, 0.82f, 0.25f) },
            };

            public Materials(string folder, StringBuilder log) { this.folder = folder; this.log = log; }

            public Material Get(string key)
            {
                if (string.IsNullOrEmpty(key)) return null;
                Material m;
                if (cache.TryGetValue(key, out m)) return m;
                string existing;
                if (Existing.TryGetValue(key, out existing)) m = AssetDatabase.LoadAssetAtPath<Material>(existing);
                if (m == null)
                {
                    string path = folder + "/" + MaterialPrefix + key + ".mat";
                    m = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (m == null)   // created once; an existing asset is never overwritten
                    {
                        EnsureFolder(folder);
                        var shader = Shader.Find("Universal Render Pipeline/Lit");
                        if (shader == null) shader = Shader.Find("Standard");
                        m = new Material(shader) { name = MaterialPrefix + key };
                        Color c = Fallback.ContainsKey(key) ? Fallback[key] : Color.gray;
                        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
                        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
                        AssetDatabase.CreateAsset(m, path);
                        if (log != null) log.AppendLine("[EXP-01] material created: " + path + " (GUID " + AssetDatabase.AssetPathToGUID(path) + ")");
                    }
                }
                cache[key] = m;
                return m;
            }
        }

        static void MakeBox(Transform parent, Exp01Box b, Materials mats)
        {
            GameObject go;
            if (b.part == Exp01Part.Collision || b.part == Exp01Part.PassThrough)
            {
                go = new GameObject(b.id);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = b.Center;
                var box = go.AddComponent<BoxCollider>();
                box.size = b.Size;
                box.isTrigger = false;
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = b.id;
                go.transform.SetParent(parent, false);
                go.transform.localPosition = b.Center;
                go.transform.localScale = b.Size;
                if (b.part == Exp01Part.Visual) Object.DestroyImmediate(go.GetComponent<Collider>());
                var r = go.GetComponent<MeshRenderer>();
                var m = mats.Get(b.material);
                if (r != null && m != null) r.sharedMaterial = m;
            }
            go.layer = 0;   // Default (shared brief: all geometry on Default)
            go.isStatic = false;
        }

        static void VisualCube(Transform parent, string name, Vector3 localPos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            // parent is a module-space group at the module origin; positions are module-local
            go.transform.position = parent.root.TransformPoint(localPos);
            go.transform.localScale = size;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            if (m != null) go.GetComponent<MeshRenderer>().sharedMaterial = m;
        }

        static void LocalVisualCube(Transform parent, string name, Vector3 localPos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = size;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            if (m != null) go.GetComponent<MeshRenderer>().sharedMaterial = m;
        }

        static GameObject FlatQuad(Transform parent, string name, Vector3 localPos, Vector2 sizeXZ, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            go.transform.localScale = new Vector3(sizeXZ.x, sizeXZ.y, 1f);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            if (m != null) go.GetComponent<MeshRenderer>().sharedMaterial = m;
            return go;
        }

        static Transform Group(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        static Transform Marker(Transform parent, string name, Vector3 localPos, float yaw)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return go.transform;
        }

        /// <summary>Idempotent: removes an older child of the same name, then creates an empty one.</summary>
        static Transform Fresh(Transform parent, string name)
        {
            RemoveChild(parent, name);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            // children are placed in world space by the callers; the group itself sits at the parent's origin
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;
            return go.transform;
        }

        static void RemoveChild(Transform parent, string name)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
                if (parent.GetChild(i).name == name) Object.DestroyImmediate(parent.GetChild(i).gameObject);
        }

        static void EnsureFolder(string assetFolder)
        {
            assetFolder = assetFolder.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(assetFolder)) return;
            string parent = Path.GetDirectoryName(assetFolder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(assetFolder));
        }

        static void Note(Lep003BuildContext ctx, string line) { ctx.Note("[EXP-01] " + line); }
        static string F(float v) { return v.ToString("0.###", Inv); }
        static string V3(Vector3 v) { return "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ")"; }
    }
}
