using System.Collections.Generic;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-004 authoring tools (menu Death Debt ▸ TNC-NPC-004). Everything is idempotent:
    /// <list type="bullet">
    /// <item><b>Apply Hazard Geometry To Module Prefabs</b> — edits the existing L02 M02 / M05 sweeper arms (low = jump, high = slide;
    /// visible boxes = solid colliders; impact triggers +margin) and the M04 dispensers (cube released inside the housing and dropped
    /// through the open hatch; lifetime; keep-inside volume covering the module) IN PLACE, from <see cref="Level02Config"/>.
    /// Nothing else in the prefabs changes. Run Rebuild Level 02 In Scene afterwards (the NPC-003 command) to refresh the scene.</item>
    /// <item><b>Create / Update Competition Config</b>, <b>Generate Spawn Points + Zone Locations</b> (validated against the open
    /// experiment scene) and <b>Wire Competition Into Experiment Scene</b>.</item>
    /// </list>
    /// </summary>
    public static class Npc004Builder
    {
        public const string ConfigPath = "Assets/DeathDebt/Experimental/Contestants/Config/NPC004_CompetitionConfig.asset";
        /// <summary>GD-13: the verified Assignment #6 movement profile (the one active during A6 gameplay via the Hazard Lab selection).</summary>
        public const string ModernMovementPath = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V2.asset";
        public const string DeprecatedMovementPath = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V1.asset";
        const string ModulesDir = "Assets/DeathDebt/Experimental/Contestants/Level02/Modules";
        const string L02ConfigPath = "Assets/DeathDebt/Experimental/Contestants/Level02/NPC003_Level02Config.asset";
        const float RotatorLift = 0.3f; // the NPC-003 builder puts the GP_Rotator 0.3 m above the module floor

        [MenuItem("Death Debt/TNC-NPC-004/Apply Hazard Geometry To Module Prefabs")]
        static void ApplyHazardGeometryMenu() => Debug.Log(ApplyHazardGeometry());

        [MenuItem("Death Debt/TNC-NPC-004/Create or Update Competition Config")]
        static void ConfigMenu() { var sb = new StringBuilder(); EnsureConfig(sb); Debug.Log(sb.ToString()); }

        [MenuItem("Death Debt/TNC-NPC-004/Generate Spawn Points + Zone Locations (open experiment scene)")]
        static void GenerateMenu() => Debug.Log(GeneratePoints());

        [MenuItem("Death Debt/TNC-NPC-004/Wire Competition Into Experiment Scene")]
        static void WireMenu() => Debug.Log(Wire(true));

        [MenuItem("Death Debt/TNC-NPC-004/Launch ▸ Full Path (playtest)")] static void LaunchFull() => SetLaunch(Art03Launch.FullPath);
        [MenuItem("Death Debt/TNC-NPC-004/Launch ▸ Collection Only (ART03 MG2)")] static void LaunchCollection() => SetLaunch(Art03Launch.CollectionOnly);
        [MenuItem("Death Debt/TNC-NPC-004/Launch ▸ Area Control Only (ART03 MG3)")] static void LaunchArea() => SetLaunch(Art03Launch.AreaControlOnly);

        public static void SetLaunch(Art03Launch launch)
        {
            var cfg = AssetDatabase.LoadAssetAtPath<CompetitionConfig>(ConfigPath);
            if (cfg == null) { Debug.LogError("[NPC004] No competition config; run Create or Update Competition Config."); return; }
            Undo.RecordObject(cfg, "NPC004 launch");
            cfg.launch = launch;
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssetIfDirty(cfg);
            if (launch != Art03Launch.FullPath)
            {
                var l02 = AssetDatabase.LoadAssetAtPath<Level02Config>(L02ConfigPath);
                if (l02 != null && l02.launchMode != L02LaunchMode.FullPath)
                    Debug.LogWarning("[NPC004] The Level 02 config is not on Full Path; an ART03-only launch needs it on Full Path (Death Debt ▸ TNC-NPC-003 ▸ Launch ▸ Full Path).");
            }
            Debug.Log($"[NPC004] Launch = {launch}. Press Play, then Space. {(launch == Art03Launch.FullPath ? "" : "Set Launch ▸ Full Path again for a real playtest.")}");
        }

        [MenuItem("Death Debt/TNC-NPC-004/Validate NPC-004")]
        static void ValidateMenu() => Debug.Log(Validate());

        [MenuItem("Death Debt/TNC-NPC-004/Audit Jump Reach (Level 02 modules)")]
        static void ReachMenu() => Debug.Log(AuditJumpReach(1.4f, 0.65f));

        /// <summary>
        /// Static audit for rulings §5: every solid, roughly level BoxCollider top in the Level 02 module prefabs that a contestant
        /// standing on the floor can now reach (jump apex + step offset) but could not with the deprecated V1 jump. The floor
        /// height under each surface is taken from a downward ray inside the prefab's own preview scene (no ray = module y 0).
        /// </summary>
        public static string AuditJumpReach(float newJump, float oldJump)
        {
            const float step = 0.3f, skin = 0.02f;
            float newReach = newJump + step + skin, oldReach = oldJump + step + skin;
            var sb = new StringBuilder($"[NPC004] Jump reach audit: V1 reach {oldReach:0.00} m, V2 reach {newReach:0.00} m (apex + step offset)\n");
            foreach (var path in AssetDatabase.FindAssets("t:Prefab", new[] { ModulesDir }))
            {
                var file = AssetDatabase.GUIDToAssetPath(path);
                var root = PrefabUtility.LoadPrefabContents(file);
                try
                {
                    var phys = root.scene.GetPhysicsScene();
                    int n = 0;
                    foreach (var bc in root.GetComponentsInChildren<BoxCollider>(true))
                    {
                        if (bc.isTrigger) continue;
                        var tr = bc.transform;
                        if (Vector3.Angle(tr.up, Vector3.up) > 20f) continue; // not a level top
                        Vector3 size = Vector3.Scale(bc.size, tr.lossyScale);
                        if (Mathf.Abs(size.x) < 0.5f || Mathf.Abs(size.z) < 0.5f) continue; // too narrow to stand on
                        Vector3 top = tr.TransformPoint(bc.center + new Vector3(0f, bc.size.y * 0.5f, 0f));
                        float floor = 0f;
                        if (phys.Raycast(top + Vector3.up * 0.01f + tr.right * (Mathf.Abs(size.x) * 0.5f + 0.6f), Vector3.down, out var hit, 30f)) floor = hit.point.y;
                        float h = top.y - floor;
                        if (h <= oldReach || h > newReach + 0.4f) continue;
                        sb.AppendLine($"  {System.IO.Path.GetFileNameWithoutExtension(file)}/{tr.name}: top {h:0.00} m above the floor beside it, {Mathf.Abs(size.x):0.0} x {Mathf.Abs(size.z):0.0} m -> {(h <= newReach ? "NOW REACHABLE" : "just out of reach")}");
                        n++;
                    }
                    if (n == 0) sb.AppendLine($"  {System.IO.Path.GetFileNameWithoutExtension(file)}: none");
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            return sb.ToString();
        }

        [MenuItem("Death Debt/TNC-NPC-004/Apply Modern Controller (A6 profile + first/third person)")]
        static void ModernMenu() => Debug.Log(ApplyModernController(true));

        // ============================================================================ controller (GD-13..15)

        /// <summary>
        /// The human and every NPC use <see cref="ModernMovementPath"/>; the gameplay camera gets the existing MOVE-V1
        /// <see cref="ThirdPersonCameraRig"/> wired exactly as the Hazard Lab does (motor, comfort rig, input, comfort service), so
        /// V (keyboard) / right-stick press (gamepad) toggles first/third person. Default view: THIRD person (HCD 2026-11-29; startInThirdPerson
        /// on). The motor class, the CharacterController (1.8 m / centre 0.92) and the health/ragdoll stack are unchanged.
        /// </summary>
        public static string ApplyModernController(bool save)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != Npc001SceneBuilder.ScenePath) return $"[NPC004] REFUSED: active scene is '{scene.path}', not the experiment scene.";
            if (EditorApplication.isPlaying) return "[NPC004] REFUSED: exit Play Mode first.";
            var v2 = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(ModernMovementPath);
            var director = Object.FindFirstObjectByType<ContestantDirector>();
            var human = director != null ? director.human : Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            if (v2 == null || human == null) return "[NPC004] REFUSED: Movement_V2 or the human motor is missing.";
            var sb = new StringBuilder("[NPC004] Apply Modern Controller\n");
            var cc = human.GetComponent<CharacterController>();
            sb.AppendLine($"  before: human feel {(human.feel != null ? human.feel.name : "null")}, NPC feel {(director != null && director.npcMovement != null ? director.npcMovement.name : "null")}, " +
                          $"third-person rig {(human.cameraRig != null && human.cameraRig.GetComponent<ThirdPersonCameraRig>() != null)}, capsule h {(cc != null ? cc.height : 0):0.00} centre {(cc != null ? cc.center.y : 0):0.00}");
            Undo.RecordObject(human, "NPC004 modern controller");
            human.feel = v2;
            EditorUtility.SetDirty(human);
            if (director != null) { Undo.RecordObject(director, "NPC004 modern controller"); director.npcMovement = v2; EditorUtility.SetDirty(director); }
            var rig = EnsureThirdPersonRig(human);
            sb.AppendLine($"  after:  human feel {human.feel.name} (jump {v2.jumpHeight}, slope {v2.walkableSlopeLimit}°), NPC feel {(director != null ? director.npcMovement.name : "-")}, " +
                          $"rig {(rig != null ? rig.name + " (start " + (rig.startInThirdPerson ? "third" : "first") + " person)" : "MISSING")}, capsule unchanged");
            EditorSceneManager.MarkSceneDirty(scene);
            if (save) { EditorSceneManager.SaveScene(scene); sb.AppendLine("  scene saved"); }
            return sb.ToString();
        }

        /// <summary>Adds (or re-wires) the existing <see cref="ThirdPersonCameraRig"/> on the human's gameplay camera. Idempotent.</summary>
        public static ThirdPersonCameraRig EnsureThirdPersonRig(FirstPersonPlayerMotor human, bool startInThirdPerson = true)
        {
            if (human == null || human.cameraRig == null) return null;
            var go = human.cameraRig.gameObject;
            var rig = go.GetComponent<ThirdPersonCameraRig>();
            if (rig == null) rig = Undo.AddComponent<ThirdPersonCameraRig>(go);
            Undo.RecordObject(rig, "NPC004 third-person rig");
            rig.motor = human;
            rig.comfortRig = human.cameraRig;
            rig.input = human.input;
            rig.comfort = human.comfort;
            rig.startInThirdPerson = startInThirdPerson;
            rig.lockThirdPerson = false;
            EditorUtility.SetDirty(rig);
            return rig;
        }

        // ============================================================================ hazards (GD-05..07)

        public static string ApplyHazardGeometry()
        {
            var cfg = AssetDatabase.LoadAssetAtPath<Level02Config>(L02ConfigPath);
            if (cfg == null) return "[NPC004] REFUSED: no Level02Config at " + L02ConfigPath;
            var sb = new StringBuilder("[NPC004] Apply Hazard Geometry\n");
            foreach (var file in new[] { "L02_M02_SweeperHub", "L02_M05_DoorGauntlet" }) EditPrefab($"{ModulesDir}/{file}.prefab", root => Sweepers(root, cfg, sb), sb);
            EditPrefab($"{ModulesDir}/L02_M04_TumbleRamp.prefab", root => Dispensers(root, cfg, sb), sb);
            return sb.ToString();
        }

        /// <summary>TNC-NPC-005: the same idempotent sweeper (low/high arms, exact hub column) and dispenser geometry for any course's prefabs.</summary>
        public static string ApplyHazardGeometry(string configPath, IEnumerable<string> sweeperPrefabs, IEnumerable<string> dispenserPrefabs)
        {
            var cfg = AssetDatabase.LoadAssetAtPath<Level02Config>(configPath);
            if (cfg == null) return "[NPC004] REFUSED: no Level02Config at " + configPath;
            var sb = new StringBuilder($"[NPC004] Apply Hazard Geometry ({configPath})\n");
            foreach (var path in sweeperPrefabs) EditPrefab(path, root => Sweepers(root, cfg, sb), sb);
            foreach (var path in dispenserPrefabs) EditPrefab(path, root => Dispensers(root, cfg, sb), sb);
            return sb.ToString();
        }

        static void EditPrefab(string path, System.Action<GameObject> edit, StringBuilder sb)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { sb.AppendLine("  missing " + path); return; }
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                edit(root);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                sb.AppendLine("  saved " + path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>
        /// Every arm of every GP_Rotator sweeper: low or high per the pattern. The visible arm is made of boxes exactly the size of
        /// the solid BoxCollider (what you see is what blocks); the three impact triggers keep their CourseImpactSource and get
        /// <see cref="Level02Config.sweeperTriggerMargin"/> around the arm.
        /// </summary>
        static void Sweepers(GameObject root, Level02Config cfg, StringBuilder sb)
        {
            // Hub column: an exact cylinder collider (the primitive's capsule became a 1.7 m dome that contestants could climb with
            // the V2 jump) at sweeperHubHeight, with its cap on top.
            foreach (var tr in root.GetComponentsInChildren<Transform>(true))
            {
                if (!tr.name.EndsWith(" Hub")) continue;
                float h = cfg.sweeperHubHeight, floorY = tr.localPosition.y - tr.localScale.y; // cylinder primitive: half height = scale.y
                tr.localPosition = new Vector3(tr.localPosition.x, floorY + h * 0.5f, tr.localPosition.z);
                tr.localScale = new Vector3(tr.localScale.x, h * 0.5f, tr.localScale.z);
                var cap = tr.GetComponent<CapsuleCollider>();
                if (cap != null) Object.DestroyImmediate(cap);
                var mc = tr.GetComponent<MeshCollider>();
                if (mc == null) mc = tr.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = tr.GetComponent<MeshFilter>().sharedMesh;
                var hubCap = tr.parent.Find(tr.name + "Cap");
                if (hubCap != null) hubCap.localPosition = new Vector3(hubCap.localPosition.x, floorY + h + 0.05f, hubCap.localPosition.z);
                sb.AppendLine($"    {tr.name}: column 0–{h:0.00} m, exact cylinder collider (was a 1.7 m dome)");
            }
            foreach (var rot in root.GetComponentsInChildren<CourseRotator>(true))
            {
                if (!rot.name.Contains("Sweeper")) continue;
                int k = 0;
                foreach (Transform arm in rot.transform)
                {
                    if (!arm.name.StartsWith("Arm")) continue;
                    var col = arm.GetComponent<BoxCollider>();
                    if (col == null) continue;
                    float r0 = col.center.x - col.size.x * 0.5f, reach = col.center.x + col.size.x * 0.5f;
                    // TNC-NPC-005: a sweeper named "[HIGH]" / "[LOW]" overrides the config pattern (slide-only / jump-only spinners).
                    bool forceHigh = rot.name.Contains("[HIGH]"), forceLow = rot.name.Contains("[LOW]");
                    bool dual = !forceHigh && !forceLow && cfg.sweeperArmPattern == SweeperArmPattern.AllDual;
                    bool high = forceHigh || !forceLow && !dual && (cfg.sweeperArmPattern == SweeperArmPattern.AllHigh || cfg.sweeperArmPattern == SweeperArmPattern.AlternateLowHigh && k % 2 == 1);
                    float bottom = dual ? cfg.dualArmBottom : high ? cfg.highArmBottom : cfg.lowArmBottom;
                    float thick = dual ? cfg.dualArmThickness : high ? cfg.highArmThickness : cfg.lowArmThickness;
                    // Colours from the old visuals (stripe 0 = red, stripe 1 = white, tip = yellow).
                    Material red = null, white = null, yellow = null;
                    var olds = new List<GameObject>();
                    foreach (Transform c in arm)
                    {
                        var r = c.GetComponent<Renderer>();
                        if (c.name == "Stripe" || c.name.StartsWith("Stripe ")) { if (red == null) red = r != null ? r.sharedMaterial : null; else if (white == null) white = r != null ? r.sharedMaterial : null; olds.Add(c.gameObject); }
                        else if (c.name == "Tip") { yellow = r != null ? r.sharedMaterial : null; olds.Add(c.gameObject); }
                    }
                    foreach (var o in olds) Object.DestroyImmediate(o);
                    var lp = arm.localPosition; lp.y = bottom + thick * 0.5f - RotatorLift; arm.localPosition = lp;
                    int seg = 0;
                    for (float r = r0; r < reach - 0.01f; r += 1f, seg++)
                    {
                        float len = Mathf.Min(1f, reach - r);
                        VisualBox(arm, "Stripe", new Vector3(r + len * 0.5f, 0f, 0f), new Vector3(len, thick, thick), seg % 2 == 0 ? red : white);
                    }
                    VisualBox(arm, "Tip", new Vector3(reach - 0.1f, 0f, 0f), new Vector3(0.2f, thick + 0.002f, thick + 0.002f), yellow);
                    col.center = new Vector3((r0 + reach) * 0.5f, 0f, 0f);
                    col.size = new Vector3(reach - r0, thick, thick);
                    int trig = 0;
                    foreach (Transform c in arm)
                    {
                        if (!c.name.StartsWith("ArmImpact")) continue;
                        var bc = c.GetComponent<BoxCollider>();
                        if (bc == null) continue;
                        c.localPosition = new Vector3(c.localPosition.x, 0f, 0f);
                        bc.center = Vector3.zero;
                        bc.size = new Vector3((reach - r0) / 3f + 0.05f, thick + 2f * cfg.sweeperTriggerMargin, thick + 2f * cfg.sweeperTriggerMargin);
                        trig++;
                    }
                    sb.AppendLine($"    {rot.name} {arm.name}: {(dual ? "DUAL (jump or slide)" : high ? "HIGH (slide under)" : "LOW (jump over)")} solid {bottom:0.00}–{bottom + thick:0.00} m, " +
                                  $"triggers {bottom - cfg.sweeperTriggerMargin:0.000}–{bottom + thick + cfg.sweeperTriggerMargin:0.000} m, reach {r0:0.0}–{reach:0.0} m, {trig} triggers");
                    k++;
                }
            }
        }

        static void VisualBox(Transform parent, string name, Vector3 localPos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = size;
            if (m != null) go.GetComponent<Renderer>().sharedMaterial = m;
            go.isStatic = false;
        }

        /// <summary>
        /// M04: each dispenser's release slot moves up INSIDE its housing (cube top just under the hatch opening; the housing is
        /// visual only, so nothing collides), the visual-only descent copy is turned off (dropFromHeight 0), and the real cube falls
        /// out of the opening with a little downhill speed onto the ramp. Its release check now tests the space inside the housing,
        /// so contestants on the plateau can no longer postpone releases. Lifetime from the config; keep-inside covers the module.
        /// </summary>
        static void Dispensers(GameObject root, Level02Config cfg, StringBuilder sb)
        {
            var spawners = root.GetComponentsInChildren<CourseTumblerSpawner>(true);
            BoxCollider keep = null;
            float topY = 0f;
            foreach (var sp in spawners)
            {
                if (sp.cubePrefab == null) { sb.AppendLine($"    {sp.name}: no cube prefab"); continue; }
                var cubeBox = sp.cubePrefab.GetComponent<BoxCollider>();
                float half = cubeBox != null ? cubeBox.size.y * sp.cubePrefab.transform.localScale.y * 0.5f : 1.5f;
                Transform hatch = FindDeep(sp.transform, "Hatch");
                float hatchTop = hatch != null ? hatch.localPosition.y + hatch.localScale.y * 0.5f : 7.2f;
                Transform slot = sp.spawnSlots != null && sp.spawnSlots.Length > 0 && sp.spawnSlots[0] != null ? sp.spawnSlots[0] : FindDeep(sp.transform, "Release Point");
                if (slot == null) { sb.AppendLine($"    {sp.name}: no release slot"); continue; }
                var lp = slot.localPosition; lp.y = hatchTop + cfg.dispenserReleaseGap + half; slot.localPosition = lp;
                if (sp.spawnSlots == null || sp.spawnSlots.Length == 0) sp.spawnSlots = new[] { slot };
                sp.dropFromHeight = 0f;
                sp.initialSpeed = cfg.dispenserReleaseSpeed;
                sp.initialSpinDegreesPerSecond = cfg.dispenserReleaseSpin;
                sp.cubeLifetime = cfg.cubeLifetimeSeconds;
                if (hatch != null) hatch.gameObject.SetActive(!cfg.dispenserOpenHatch);
                if (sp.keepInside != null) keep = sp.keepInside;
                else if (keep == null) { var k = root.transform.Find("CubeKeepInside (trigger)"); if (k != null) keep = k.GetComponent<BoxCollider>(); }
                sp.keepInside = cfg.cubeRecycleOutsideModule ? keep : null;
                topY = Mathf.Max(topY, slot.position.y + half);
                sb.AppendLine($"    {sp.name}: release centre {slot.position.y:0.00} m (cube {slot.position.y - half:0.00}–{slot.position.y + half:0.00}, hatch {hatchTop:0.00} local), " +
                              $"drop visual off, speed {sp.initialSpeed:0.0} m/s, lifetime {sp.cubeLifetime:0} s, hatch {(cfg.dispenserOpenHatch ? "open" : "shown")}");
            }
            // Keeps the cubes tumbling down the ramp after the drop (module root; reusable in other ramp modules).
            var assist = root.GetComponent<L02RampTumbleAssist>();
            if (assist == null) assist = root.AddComponent<L02RampTumbleAssist>();
            assist.spawners = new List<CourseTumblerSpawner>(spawners);
            assist.localDownhill = Vector3.back;
            assist.rampStartZ = 3f;
            assist.rampEndZ = 22.5f;
            assist.Apply(cfg);
            sb.AppendLine($"    tumble assist: {spawners.Length} dispensers, ramp z {assist.rampStartZ}–{assist.rampEndZ}, min {assist.minDownhillSpeed:0.0} m/s / {assist.minTumbleDegreesPerSecond:0} deg/s, {(assist.enabled ? "on" : "off")}");
            if (keep != null)
            {
                // The whole module (entry, ramp, plateau and the dispensers' insides); a cube leaving the module is recycled early.
                var mod = root.GetComponent<L02Module>();
                float length = mod != null && mod.length > 0f ? mod.length : 27f;
                float y0 = -2f, y1 = topY + 1f;
                keep.transform.localPosition = new Vector3(0f, (y0 + y1) * 0.5f, length * 0.5f);
                keep.center = Vector3.zero;
                keep.size = new Vector3(keep.size.x, y1 - y0, length);
                int outside = 0;
                foreach (var sp in spawners) if (sp.spawnSlots != null && sp.spawnSlots.Length > 0 && sp.IsOutsideVolume(sp.spawnSlots[0].position)) outside++;
                sb.AppendLine($"    keep-inside: z 0–{length:0.0}, y {y0:0.0}–{y1:0.0} (slots outside: {outside})");
            }
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var f = FindDeep(c, name); if (f != null) return f; }
            return null;
        }

        // ============================================================================ competition config + points (GD-01..04)

        public static CompetitionConfig EnsureConfig(StringBuilder sb)
        {
            var cfg = AssetDatabase.LoadAssetAtPath<CompetitionConfig>(ConfigPath);
            if (cfg != null) { sb.AppendLine("kept " + ConfigPath); return cfg; }
            cfg = ScriptableObject.CreateInstance<CompetitionConfig>();
            AssetDatabase.CreateAsset(cfg, ConfigPath);
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssetIfDirty(cfg);
            sb.AppendLine("created " + ConfigPath);
            return cfg;
        }

        /// <summary>
        /// Samples the ART03 arena of the OPEN experiment scene: a 2 m grid (items) and a ring + centre (zones). A point is valid when
        /// the first solid surface below it is the arena floor (|y| &lt; 0.3), a standing body fits there (no solid collider in a
        /// 0.45 m capsule up to 1.9 m, contestant rigs ignored), it is inside the arena and clear of the hazard emplacements and the
        /// reward chest. Zones also need their whole disc on the floor and free. Writes the lists into the competition config.
        /// </summary>
        public static string GeneratePoints()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != Npc001SceneBuilder.ScenePath) return $"[NPC004] REFUSED: active scene is '{scene.path}', not the experiment scene.";
            var sb = new StringBuilder("[NPC004] Generate points\n");
            var cfg = EnsureConfig(sb);
            var run = Object.FindFirstObjectByType<RunStateMachine>();
            var motor = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            float arena = motor != null && motor.tuning != null ? motor.tuning.arenaRadius : 13f;
            var avoid = new List<(Vector2 p, float r)>();
            if (run != null && run.path != null)
            {
                if (run.path.rewardChest != null && run.path.rewardChest.enabled) avoid.Add((run.path.rewardChest.position, run.path.rewardChest.interactRadius + 1f));
                foreach (var lv in run.path.minigames)
                {
                    if (lv == null || lv.cannons == null) continue;
                    foreach (var e in lv.cannons) if (e != null) avoid.Add((new Vector2(e.position.x, e.position.z), 2.5f));
                }
            }
            var items = new List<Vector2>();
            float itemMax = arena - 2f;
            for (float x = -itemMax; x <= itemMax + 0.01f; x += 2f)
                for (float z = -itemMax; z <= itemMax + 0.01f; z += 2f)
                {
                    var p = new Vector2(x, z);
                    if (p.magnitude > itemMax || Avoided(p, avoid, 0f) || !StandingFits(p)) continue;
                    items.Add(p);
                }
            var zones = new List<Vector2>();
            float zr = cfg.areaZoneRadius > 0f ? cfg.areaZoneRadius : 2.5f;
            var candidates = new List<Vector2> { Vector2.zero };
            for (int i = 0; i < 8; i++) { float a = i * 45f * Mathf.Deg2Rad; candidates.Add(new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * 7f); }
            foreach (var c in candidates)
            {
                if (c.magnitude + zr > arena - 1f || Avoided(c, avoid, zr)) continue;
                bool ok = StandingFits(c);
                for (int k = 0; k < 8 && ok; k++) { float a = k * 45f * Mathf.Deg2Rad; ok = StandingFits(c + new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * (zr - 0.4f)); }
                if (ok) zones.Add(c);
            }
            Undo.RecordObject(cfg, "NPC004 generate points");
            cfg.itemSpawnPoints = items;
            cfg.zoneLocations = zones;
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssetIfDirty(cfg);
            sb.AppendLine($"  arena radius {arena:0.0}: {items.Count} item spawn points, {zones.Count} zone locations (radius {zr:0.0}); {avoid.Count} avoided areas");
            return sb.ToString();
        }

        static bool Avoided(Vector2 p, List<(Vector2 p, float r)> avoid, float extra)
        {
            foreach (var a in avoid) if ((p - a.p).magnitude < a.r + extra) return true;
            return false;
        }

        static readonly Collider[] buffer = new Collider[32];

        static bool StandingFits(Vector2 p)
        {
            var top = new Vector3(p.x, 6f, p.y);
            if (!Physics.Raycast(top, Vector3.down, out var hit, 12f, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (Mathf.Abs(hit.point.y) > 0.3f) return false; // a prop top, a pit or no floor
            int n = Physics.OverlapCapsuleNonAlloc(new Vector3(p.x, 0.5f, p.y), new Vector3(p.x, 1.45f, p.y), 0.45f, buffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = buffer[i];
                if (c == null || c == hit.collider) continue;
                if (c.GetComponentInParent<FirstPersonPlayerMotor>() != null || c.GetComponentInParent<PlayerCharacterRig>() != null) continue;
                return false;
            }
            return true;
        }

        // ============================================================================ scene wiring

        public static string Wire(bool save)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != Npc001SceneBuilder.ScenePath) return $"[NPC004] REFUSED: active scene is '{scene.path}', not the experiment scene.";
            if (EditorApplication.isPlaying) return "[NPC004] REFUSED: exit Play Mode first.";
            var director = Object.FindFirstObjectByType<ContestantDirector>();
            if (director == null) return "[NPC004] REFUSED: no ContestantDirector in the scene (run Death Debt ▸ TNC-NPC-001 ▸ Wire first).";
            var sb = new StringBuilder("[NPC004] Wire\n");
            var cfg = EnsureConfig(sb);
            var comp = director.GetComponent<CompetitiveObjectives>();
            if (comp == null) { comp = Undo.AddComponent<CompetitiveObjectives>(director.gameObject); sb.AppendLine("  added CompetitiveObjectives to " + director.name); }
            Undo.RecordObject(comp, "NPC004 wire");
            comp.config = cfg;
            Undo.RecordObject(director, "NPC004 wire");
            director.competition = comp;
            EditorUtility.SetDirty(comp);
            EditorUtility.SetDirty(director);
            EditorSceneManager.MarkSceneDirty(scene);
            if (save) { EditorSceneManager.SaveScene(scene); sb.AppendLine("  scene saved"); }
            return sb.ToString();
        }

        public static string Validate()
        {
            var sb = new StringBuilder("[NPC004] Validate\n");
            var cfg = AssetDatabase.LoadAssetAtPath<CompetitionConfig>(ConfigPath);
            sb.AppendLine(cfg == null ? "  FAIL no competition config" : $"  config: {cfg.itemSpawnPoints.Count} item points, {cfg.zoneLocations.Count} zone locations, qualify {cfg.collectionQualifyCount}, " +
                $"items {cfg.simultaneousItems} / respawn {cfg.respawnDelaySeconds:0.0} s, area {cfg.areaActiveSeconds:0}/{cfg.areaCooldownSeconds:0} s, earnings x{cfg.earningsMultiplier:0.##}");
            var director = Object.FindFirstObjectByType<ContestantDirector>();
            sb.AppendLine(director == null ? "  (no director in the open scene)" : director.competition != null && director.competition.config != null ? "  scene: wired" : "  FAIL scene not wired");
            var l02 = AssetDatabase.LoadAssetAtPath<Level02Config>(L02ConfigPath);
            if (l02 != null)
            {
                var prof = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(ModernMovementPath);
                float jumpFeet = prof != null ? prof.jumpHeight * 0.97f : 0.65f; // measured V2 apex 1.36 m for a nominal 1.4 m (P03 envelope)
                const float slideTop = 0.92f, crouchTop = 1.22f;
                float lowTop = l02.lowArmBottom + l02.lowArmThickness + l02.sweeperTriggerMargin;
                float highBottom = l02.highArmBottom - l02.sweeperTriggerMargin;
                sb.AppendLine($"  sweeper: low trigger top {lowTop:0.000} m vs {(prof != null ? prof.name : "V1")} jump apex feet {jumpFeet:0.00} ({(lowTop < jumpFeet ? "OK" : "FAIL")}); " +
                              $"high trigger bottom {highBottom:0.000} m vs slide capsule top {slideTop} ({(highBottom > slideTop ? "OK" : "FAIL")}), crouch top {crouchTop} ({(highBottom > crouchTop ? "OK" : "crouch is hit")}), standing 1.82 ({(highBottom < 1.82f ? "hit OK" : "FAIL: standing passes")})");
                sb.AppendLine($"  cube lifetime {l02.cubeLifetimeSeconds:0.0} s");
            }
            return sb.ToString();
        }
    }
}
