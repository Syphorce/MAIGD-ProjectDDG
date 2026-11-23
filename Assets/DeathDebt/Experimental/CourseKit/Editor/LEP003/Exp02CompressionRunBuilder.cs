// TNC-LEP-003 S04 — EXP-02 Compression Run (module M08 + hazard H09 Piston Crusher: jaws, slide slot and ceiling pistons).
// Editor-only builder discovered by Lep003BayBuilder through TypeCache (public parameterless constructor).
// Geometry, gate positions, presets and the solo fixture all come from Exp02Layout (Logic assembly), the same table the
// EditMode and LabPlayMode tests read. Every value is TEMP / PROPOSED (not HCD approved). hcdApproval stays "PENDING".
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using DeathDebt.Experimental.CourseKit.Hazards;
using DeathDebt.Experimental.CourseKit.Lep003;
using Object = UnityEngine.Object;

namespace DeathDebt.Experimental.CourseKit.Lep003Editor
{
    public sealed class Exp02CompressionRunBuilder : ILep003ExperimentBuilder
    {
        // Existing project materials only (no new assets besides the module prefab). GUIDs are listed in the S04 EXP-02 report.
        public const string MatStructurePath = "Assets/DeathDebt/Experimental/CourseKit/Materials/CK_HelperStep_Lit.mat";   // grey walls
        public const string MatFloorPath = "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003/LEP003_Shell.mat";        // integrator's shell grey
        public const string MatCheckpointPath = "Assets/DeathDebt/Experimental/CourseKit/Materials/CK_StartGlow_Unlit.mat";  // green floor line
        public const string MatRoutePath = "Assets/DeathDebt/Experimental/CourseKit/Materials/CK_Finish_Unlit.mat";          // yellow route/objective line (06 §1.1)

        /// <summary>Preset written into the Composition package (TEMP). The HCD rule from the S01 package: E1 only after L is accepted.
        /// The Exp02WaveConfig component in the built package can switch it in the Inspector without a rebuild.</summary>
        public static Exp02WaveConfig.Preset CompositionPreset = Exp02WaveConfig.Preset.GreenWaveL;

        public string ExperimentId { get { return Exp02Layout.ExperimentId; } }
        public string ModuleId { get { return Exp02Layout.ModuleId; } }
        public string DisplayName { get { return Exp02Layout.DisplayName; } }

        // =====================================================================================================================
        // Module prefab (hazard-free)
        // =====================================================================================================================

        public GameObject BuildModulePrefab(string prefabFolder, StringBuilder log)
        {
            EnsureFolder(prefabFolder);
            string path = prefabFolder + "/" + Exp02Layout.PrefabName + ".prefab";
            var root = new GameObject(Exp02Layout.PrefabName);
            try
            {
                BuildModuleContent(root.transform, log);
                bool ok;
                var asset = PrefabUtility.SaveAsPrefabAsset(root, path, out ok);
                if (!ok || asset == null) throw new System.InvalidOperationException("SaveAsPrefabAsset failed for " + path);
                log.AppendLine("M08 prefab saved: " + path + " guid=" + AssetDatabase.AssetPathToGUID(path));
                return asset;
            }
            finally { Object.DestroyImmediate(root); }
        }

        static void BuildModuleContent(Transform root, StringBuilder log)
        {
            var matStructure = LoadMat(MatStructurePath, log);
            var matFloor = LoadMat(MatFloorPath, log);
            var matCp = LoadMat(MatCheckpointPath, log);
            var matRoute = LoadMat(MatRoutePath, log);

            var module = root.gameObject.AddComponent<CourseModule>();

            // ---- static geometry (floor, pocket walls with alcoves, gate-bay back walls) ----
            var geo = Child(root, "Geometry");
            var boxes = Exp02Layout.StaticBoxes();
            foreach (var b in boxes)
            {
                Box(geo, b, b.id == "M08.Floor" ? matFloor : matStructure);
                log.AppendLine("  box " + b);
            }

            // ---- sockets ----
            var sockets = Child(root, "Sockets");
            var entry = Point(sockets, "M08.S.Entry", 0.0, 0.0);
            var exit = Point(sockets, "M08.S.Exit", 0.0, Exp02Layout.ModuleLength);

            // ---- checkpoints (B-4: live through the package's externally owned CourseRun) ----
            var cps = Child(root, "Checkpoints");
            var cpList = new List<CourseCheckpoint>();
            foreach (var c in Exp02Layout.Checkpoints)
            {
                var go = new GameObject(c.id);
                go.transform.SetParent(cps, false);
                go.transform.localPosition = new Vector3(0f, 0f, (float)c.z);
                var box = go.AddComponent<BoxCollider>();                  // before the piece (gate volume)
                box.isTrigger = true;
                box.center = new Vector3(0f, (float)Exp02Layout.CheckpointHeight * 0.5f, 0f);
                box.size = new Vector3((float)Exp02Layout.LaneWidth, (float)Exp02Layout.CheckpointHeight, (float)Exp02Layout.CheckpointDepth);
                var cp = go.AddComponent<CourseCheckpoint>();
                cp.pieceId = c.id;
                cp.displayName = c.label;
                cp.order = c.order;
                var respawn = new GameObject("Respawn (feet, yaw 0)").transform;
                respawn.SetParent(go.transform, false);
                respawn.localPosition = Vector3.zero;
                respawn.localRotation = Quaternion.identity;
                cp.respawnPoint = respawn;
                cpList.Add(cp);
                log.AppendLine($"  checkpoint {c.id} order {c.order} z {c.z:0.##} respawn (0,0,{c.z:0.##})");
            }

            // ---- safety catch: nonlethal fall return (B-4). M08 has no fall on its route; this nets the exit-apron edges. ----
            var safety = Child(root, "Safety");
            var fc = Exp02Layout.FallCatch;
            var fz = new GameObject(fc.id);
            fz.transform.SetParent(safety, false);
            fz.transform.localPosition = new Vector3((float)fc.cx, (float)fc.cy, (float)fc.cz);
            var fzBox = fz.AddComponent<BoxCollider>();                     // before the piece: RequireComponent would add a solid box
            fzBox.isTrigger = true;
            fzBox.size = new Vector3((float)fc.sx, (float)fc.sy, (float)fc.sz);
            var fall = fz.AddComponent<CourseFallZone>();
            fall.pieceId = fc.id;
            fall.message = "Fell off the Compression Run";
            fall.carryablesAreLost = false;
            log.AppendLine("  fall catch " + fc + " (trigger, carryablesAreLost=false)");

            // ---- floor lines (visual only, no colliders) ----
            var markers = Child(root, "Markers");
            foreach (var c in Exp02Layout.Checkpoints) FloorLine(markers, "Mark " + c.id, c.z, 0.15f, matCp);
            FloorLine(markers, "Mark G4 latest slide start", Exp02Layout.SlotSlideMarkerZ, 0.2f, matRoute);
            FloorLine(markers, "Mark C1 be low by here", Exp02Layout.CeilingLowMarkerZ, 0.2f, matRoute);
            FloorLine(markers, "Mark exit", Exp02Layout.ExitMarkerZ, 0.2f, matRoute);

            // ---- authored route (design 04 §2.3 capsule sweep probe; feet, x = 0) ----
            var route = Child(root, "Route");
            for (int i = 0; i < Exp02Layout.RouteZ.Length; i++) Point(route, $"WP_{i:00} z={Exp02Layout.RouteZ[i]:0.##}", 0.0, Exp02Layout.RouteZ[i]);

            // ---- CourseModule metadata ----
            double minY = boxes.Min(b => b.MinY), maxY = boxes.Max(b => b.MaxY);
            double minX = boxes.Min(b => b.MinX), maxX = boxes.Max(b => b.MaxX);
            double minZ = boxes.Min(b => b.MinZ), maxZ = boxes.Max(b => b.MaxZ);
            module.moduleId = Exp02Layout.CourseModuleId;
            module.displayName = "M08 " + Exp02Layout.DisplayName;
            module.revision = Exp02Layout.Revision;
            module.order = 0;
            module.isStart = true;
            module.isFinish = true;
            module.boundsCenter = new Vector3((float)((minX + maxX) * 0.5), (float)((minY + maxY) * 0.5), (float)((minZ + maxZ) * 0.5));
            module.boundsSize = new Vector3((float)(maxX - minX), (float)(maxY - minY), (float)(maxZ - minZ));
            module.entry = entry;
            module.exit = exit;
            module.checkpoint = cpList.Count > 0 ? cpList[0] : null;
            // Real minimum route = Walk: every gate has a standing open window (jaws/slot 2.20 s, ceiling 2.745 s per 3.96 s) longer
            // than the walking exposure 2.8 m / 6.5 m/s = 0.431 s, and no gap, step or ledge needs a jump. Crouch, Slide and Sprint are
            // OPTIONAL: crouch/slide make the ceiling lane timing-free, slide passes the closed G4 slot. See the S04 EXP-02 report §3.
            module.requiredAbilities = CourseAbility.Walk;
            var pieces = new List<CoursePiece>(cpList.Cast<CoursePiece>()) { fall };
            module.pieces = pieces.ToArray();
            module.sphere = SphereFeasibility.Unknown;
            module.sphereNote = "Bonus sphere excluded by WO Rev 2 (separately authorised future test).";
            module.designNotes =
                "EXP-02 v0.1 Rev3.1 (S04, Movement_V2): 3 jaw gates G1-G3, slide slot G4 (underside 1.15), ceiling-piston lane C1-C2 " +
                "(H09 Ceiling, Dwell underside 1.60; crouch/slide pass at any phase, standing passes only while it is up). Pitch 5.0 m " +
                "(2.0 m gate + 3.0 m pocket), pockets never swept, alcoves A1-A3, checkpoints every 10 m, exit run to the bay apron. " +
                "requiredAbilities = Walk (minimum route); Crouch/Slide/Sprint optional. Crouch passes the ceilings at any phase but NOT the jaws; " +
                "under the CLOSED slot G4 a crouch fits only within ±0.09 m of the lane centre (rounded capsule top; off-centre it is stopped) " +
                "- HCD decision open: accept, or G4 jawStroke 1.35 (gap 0.30) to remove the band. Checkpoint triggers 2.0 m deep (frame-skip safe " +
                "at walking speed). Hazard-free prefab: H09 gates are added by the " +
                "Composition package into the 0.05 m-clearance bays. All values TEMP.";
            module.hcdApproval = "PENDING";
            log.AppendLine($"  CourseModule {module.moduleId} rev {module.revision} bounds c{module.boundsCenter} s{module.boundsSize} requiredAbilities={module.requiredAbilities} hcdApproval={module.hcdApproval}");
        }

        // =====================================================================================================================
        // Packages
        // =====================================================================================================================

        public void BuildHazardSolo(Lep003BuildContext ctx)
        {
            var mat = LoadMat(MatStructurePath, null);
            var floorMat = LoadMat(MatFloorPath, null);
            var fixture = new GameObject("H09_SoloFixture").transform;
            fixture.SetParent(ctx.Course, false);
            Vector3 o = Lep003Bay.SoloOrigin;
            foreach (var b in Exp02Layout.SoloStaticBoxes())
            {
                var go = Box(fixture, b, b.id == "H09.SOLO.Deck" ? floorMat : mat);
                go.transform.position = o + new Vector3((float)b.cx, (float)b.cy, (float)b.cz);
                ctx.Note($"{b.id} | world {V(go.transform.position)} | size {V(go.transform.localScale)} | solo fixture (design 04 §2.2)");
            }

            var jaws = MakeGate(ctx, ctx.Hazards, Exp02Layout.SoloJaws, o + new Vector3((float)Exp02Layout.SoloJawX, 0f, 0f), 0f);
            var ceil = MakeGate(ctx, ctx.Hazards, Exp02Layout.SoloCeiling, o + new Vector3((float)Exp02Layout.SoloCeilingX, 0f, 0f), 0f);

            ctx.StartAnchor.position = Lep003Bay.SoloStand;
            ctx.StartAnchor.rotation = Quaternion.identity;
            SetObserver(ctx.ObserverAnchor, new Vector3(7f, 3.5f, 20f), new Vector3(0f, 1f, 24f));   // design 04 §4.4 LAB.CAM.SoloClose
            ctx.Note($"start LAB.ANCHOR.SoloStand {V(ctx.StartAnchor.position)} yaw 0 | 5.5 m south of both gate footprints (z 23–25)");
            ctx.Note($"observer LAB.CAM.SoloClose {V(ctx.ObserverAnchor.position)} → (0,1,24)");
            ctx.Warnings.Add("Hazard Solo has no Squeeze Dummy prop (S01 package): the S03 H09 tests build their own kinematic dummy.");
            if (jaws == null || ceil == null) ctx.Warnings.Add("H09 solo gates missing");
        }

        public void BuildModuleSolo(Lep003BuildContext ctx, GameObject modulePrefab)
        {
            var module = PlaceModule(ctx, modulePrefab);
            SetModuleAnchors(ctx);
            NoteModule(ctx, module);
            ctx.Warnings.Add("D-LAB-06 open: M08 has no CourseStartZone/CourseFinishZone (a start zone would start a countdown that locks " +
                             "movement). Exit = the player on the exit apron (world z ≥ 58).");
        }

        public void BuildComposition(Lep003BuildContext ctx, GameObject modulePrefab)
        {
            var module = PlaceModule(ctx, modulePrefab);
            SetModuleAnchors(ctx);
            NoteModule(ctx, module);

            var gates = new List<H09PistonCrusher>();
            var green = new List<float>();
            var reverse = new List<float>();
            foreach (var g in Exp02Layout.Gates)
            {
                var p = MakeGate(ctx, ctx.Hazards, g, Lep003Bay.ToWorld(new Vector3(0f, 0f, (float)g.z)), (float)g.delayGreenWave);
                gates.Add(p);
                green.Add((float)g.delayGreenWave);
                reverse.Add((float)g.delayReverseWave);
            }

            var waveGo = new GameObject("EXP02_WaveConfig (H09.P10)");
            waveGo.transform.SetParent(ctx.Hazards, false);
            var wave = waveGo.AddComponent<Exp02WaveConfig>();
            wave.gates = gates.ToArray();
            wave.greenWaveDelays = green.ToArray();
            wave.reverseWaveDelays = reverse.ToArray();
            wave.preset = CompositionPreset;
            int written = wave.Apply();
            ctx.Note($"EXP02_WaveConfig preset={wave.preset} gates={written} L=[{string.Join(", ", green.Select(d => d.ToString("0.###")))}] " +
                     $"E1=[{string.Join(", ", reverse.Select(d => d.ToString("0.###")))}] (s, H09 rounds to 0.02 s steps)");

            if (module != null)
            {
                var all = new List<CoursePiece>();
                if (module.pieces != null) all.AddRange(module.pieces.Where(x => x != null));
                all.AddRange(gates);
                module.pieces = all.ToArray();
                PrefabUtility.RecordPrefabInstancePropertyModifications(module);
            }
            ctx.Note($"defeat auto-reset {ctx.DefeatAutoResetSeconds:0.##} s (B-5, TEMP, framework default)");
            ctx.Warnings.Add("D-LAB-06 open: no CourseStartZone/CourseFinishZone (no race clock or countdown lock). Exit = exit apron.");
            ctx.Warnings.Add("Preset " + CompositionPreset + " applied (TEMP). E1 is selectable on EXP02_WaveConfig; HCD rule: E1 only after L is accepted.");
        }

        // =====================================================================================================================
        // Helpers
        // =====================================================================================================================

        static CourseModule PlaceModule(Lep003BuildContext ctx, GameObject modulePrefab)
        {
            if (modulePrefab == null) throw new System.ArgumentNullException(nameof(modulePrefab));
            var go = (GameObject)PrefabUtility.InstantiatePrefab(modulePrefab, ctx.Course);
            go.name = Exp02Layout.PrefabName;
            ctx.PlaceLocal(go.transform, Vector3.zero, 0f);              // entry socket on O_bay, translation only (design 04 §4.2)
            var module = go.GetComponent<CourseModule>();
            if (module != null)
            {
                // CourseModule bounds are world space: shift the prefab's (origin-relative) bounds by the bay origin.
                module.boundsCenter = Lep003Bay.ToWorld(modulePrefab.GetComponent<CourseModule>().boundsCenter);
                PrefabUtility.RecordPrefabInstancePropertyModifications(module);
            }
            else ctx.Warnings.Add("module prefab has no CourseModule");
            return module;
        }

        static void SetModuleAnchors(Lep003BuildContext ctx)
        {
            ctx.StartAnchor.position = Lep003Bay.EntryAnchor;            // LAB.ANCHOR.BayEntry, on the shell entry pad (module z −1)
            ctx.StartAnchor.rotation = Quaternion.identity;              // facing +Z
            // design 04 §4.4 LAB.CAM.BayOverview: above and behind the entry, sees the open-roof corridor and every gate's top.
            SetObserver(ctx.ObserverAnchor, new Vector3(0f, 14f, 11f), new Vector3(0f, 0f, 38f));
        }

        static void NoteModule(Lep003BuildContext ctx, CourseModule module)
        {
            ctx.Note($"M08 instance at O_bay {V(Lep003Bay.Origin)} | module frame x[-15,15] z[0,40] → world z[18,58]");
            if (module != null)
                ctx.Note($"CourseModule {module.moduleId} rev {module.revision} bounds c{V(module.boundsCenter)} s{V(module.boundsSize)} " +
                         $"requiredAbilities={module.requiredAbilities} hcdApproval={module.hcdApproval}");
            ctx.Note($"start LAB.ANCHOR.BayEntry {V(ctx.StartAnchor.position)} yaw 0 (module z −1, entry pad; outside every gate footprint)");
            ctx.Note($"observer LAB.CAM.BayOverview {V(ctx.ObserverAnchor.position)} → (0,0,38)");
            foreach (var c in Exp02Layout.Checkpoints)
                ctx.Note($"{c.id} order {c.order} | respawn world {V(Lep003Bay.ToWorld(new Vector3(0f, 0f, (float)c.z)))} | trigger 3.0 × {Exp02Layout.CheckpointHeight:0.#} × {Exp02Layout.CheckpointDepth:0.#}");
            var fc = Exp02Layout.FallCatch;
            ctx.Note($"{fc.id} | world {V(Lep003Bay.ToWorld(new Vector3((float)fc.cx, (float)fc.cy, (float)fc.cz)))} | size ({fc.sx:0.##},{fc.sy:0.##},{fc.sz:0.##}) | safety net");
        }

        static H09PistonCrusher MakeGate(Lep003BuildContext ctx, Transform parent, Exp02Gate g, Vector3 world, float initialDelay)
        {
            var go = new GameObject(g.id);
            go.transform.SetParent(parent, false);
            go.transform.position = world;
            go.transform.rotation = Quaternion.identity;                 // +Z = travel
            var p = go.AddComponent<H09PistonCrusher>();
            p.pieceId = g.id;
            p.variant = g.kind == Exp02GateKind.Ceiling ? H09PistonCrusher.Variant.Ceiling : H09PistonCrusher.Variant.OpposingJaws;
            // timings (S03 defaults restated so the package does not silently follow later default changes)
            p.warningSeconds = (float)Exp02Layout.WarningSeconds;
            p.advanceSeconds = (float)Exp02Layout.AdvanceSeconds;
            p.dwellSeconds = (float)Exp02Layout.DwellSeconds;
            p.retractSeconds = (float)Exp02Layout.RetractSeconds;
            p.idleSeconds = (float)Exp02Layout.IdleSeconds;
            p.initialDelaySeconds = Mathf.Clamp(initialDelay, 0f, 8f);
            p.idleJitterMaxSeconds = 0f;
            p.autoCycle = true;
            // geometry
            p.laneWidth = (float)Exp02Layout.LaneWidth;
            p.gateLength = (float)Exp02Layout.GateLength;
            p.windUp = (float)Exp02Layout.WindUp;
            p.jawStroke = (float)Exp02Layout.JawStroke;
            p.jawBottom = (float)(g.kind == Exp02GateKind.Slot ? Exp02Layout.SlotBottom : Exp02Layout.JawBottom);
            p.jawTop = (float)Exp02Layout.JawTop;
            p.jawHousingTop = (float)Exp02Layout.JawHousingTop;
            p.gantryUnderside = (float)Exp02Layout.GantryUnderside;
            p.ceilingDwellUnderside = (float)Exp02Layout.CeilingDwellUnderside;
            p.ceilingStroke = (float)Exp02Layout.CeilingStroke;
            // safety and consequence (B-6: Medium default, Light stays selectable on the piece)
            p.probeSkin = (float)Exp02Layout.ProbeSkin;
            p.haltRelease = H09PistonCrusher.HaltRelease.RetractEarly;
            p.holdOpenWhileActorDown = true;
            p.severity = H09PistonCrusher.Severity.Medium;
            p.hitScope = H09PistonCrusher.HitScope.PerGate;
            p.logLevel = H09PistonCrusher.LogLevel.Hits;
            p.BuildProxyGeometry();                                      // idempotent, Edit Mode safe (no runtime materials)
            string err = p.ValidateConfiguration();
            if (!string.IsNullOrEmpty(err)) ctx.Warnings.Add(g.id + " ValidateConfiguration: " + err);
            string kind = g.kind == Exp02GateKind.Slot ? "OpposingJaws slot (bottom 1.15)" : g.kind == Exp02GateKind.Ceiling ? "Ceiling (rest 2.80, dwell 1.60)" : "OpposingJaws (0.05–2.65)";
            ctx.Note($"{g.id} | world {V(world)} | {kind} | delay {p.initialDelaySeconds:0.###} s | severity {p.severity} | scope {p.hitScope} | " +
                     $"envelope ±{Exp02Layout.GateHalfX(g.kind):0.##} x ±{Exp02Layout.GateHalfZ(g.kind):0.##} m, top {Exp02Layout.GateTop(g.kind):0.##}");
            return p;
        }

        static void SetObserver(Transform t, Vector3 pos, Vector3 lookAt)
        {
            t.position = pos;
            t.rotation = Quaternion.LookRotation(lookAt - pos, Vector3.up);
        }

        static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        static Transform Point(Transform parent, string name, double x, double z)
        {
            var t = Child(parent, name);
            t.localPosition = new Vector3((float)x, 0f, (float)z);
            t.localRotation = Quaternion.identity;
            return t;
        }

        static GameObject Box(Transform parent, Exp02Box b, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);         // layer Default, BoxCollider (solid)
            go.name = b.id;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3((float)b.cx, (float)b.cy, (float)b.cz);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3((float)b.sx, (float)b.sy, (float)b.sz);
            if (m != null) go.GetComponent<Renderer>().sharedMaterial = m;
            return go;
        }

        /// <summary>A collider-free floor line across the 3.0 m lane at <paramref name="z"/>, 4 mm above the floor.</summary>
        static void FloorLine(Transform parent, string name, double z, float depth, Material m)
        {
            var holder = Child(parent, name);
            holder.localPosition = new Vector3(0f, 0.004f, (float)z);
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.name = "Quad";
            quad.transform.SetParent(holder, false);
            quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3((float)Exp02Layout.LaneWidth, depth, 1f);
            var r = quad.GetComponent<MeshRenderer>();
            if (m != null) r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        static Material LoadMat(string path, StringBuilder log)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null && log != null) log.AppendLine("  WARNING material missing (primitive default used): " + path);
            return m;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }

        static string V(Vector3 v) { return $"({v.x:0.###},{v.y:0.###},{v.z:0.###})"; }
    }
}
