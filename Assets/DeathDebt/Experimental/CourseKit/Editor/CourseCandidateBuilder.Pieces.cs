using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt.Experimental.CourseKit.Editor
{
    // Stages for the individual pieces (I1 pads, I2 HUD, I3 movers, I4 impacts, I5 carry/reward, I6 metadata).
    public static partial class CourseCandidateBuilder
    {
        const string ProfileAssetPath = "Assets/DeathDebt/Experimental/CharacterLab/HazardLab/Settings/HazardLab_Profile.asset";
        const string DanceFbxPath = "Assets/DeathDebt/Experimental/CharacterLab/ThirdParty/Quaternius/UniversalAnimationLibrary/UAL1_Standard.fbx";
        const string ChestPrefabPath = "Assets/DeathDebt/Synty - Prototype/PolygonPrototype/Prefabs/Props/SM_Prop_Chest_Wood_01.prefab";
        static readonly string[] CardPaths =
        {
            "Assets/DeathDebt/Settings/Cards/C01_FleetFeet.asset",
            "Assets/DeathDebt/Settings/Cards/C02_SpareLife.asset",
            "Assets/DeathDebt/Settings/Cards/C04_EarlyWarning.asset",
            "Assets/DeathDebt/Settings/Cards/C05_HeadingTriangle.asset",
        };

        static void SetMaterialLogged(Renderer r, Material m, string why)
        {
            if (r == null || r.sharedMaterial == m) return;
            Log("CHANGE", r, "sharedMaterial", r.sharedMaterial != null ? r.sharedMaterial.name : "null", m.name, why);
            r.sharedMaterial = m;
            Dirty(r);
        }

        // =================================================================================================
        // I1: bounce pads (called from StageFoundation)
        // =================================================================================================
        static void StagePads(Ctx c)
        {
            var group = c.Group("07-08 Bounce Pads (one prefab, six instances)");
            var prefab = Prefab("GP_BouncePad", TemplateBouncePad);
            WirePads(c, group, prefab, "Bouncing Drum Pads #1", "07");
            WirePads(c, group, prefab, "Bouncing Drum Pads #1 (1)", "08");
        }

        static void WirePads(Ctx c, Transform group, GameObject prefab, string section, string code)
        {
            var pads = c.Hcd(section, "Bounce Pads");
            int i = 0;
            foreach (Transform drum in pads)
            {
                i++;
                var r = drum.GetComponent<Renderer>();
                if (r == null) continue;
                bool isNew;
                var go = Piece(prefab, group, "GP_BouncePad " + code + "-" + i + " (on " + drum.name + ")", out isNew);
                var pad = go.GetComponent<CourseBouncePad>();
                if (isNew)
                {
                    var b = r.bounds;
                    SetWorld(go.transform, new Vector3(b.center.x, b.max.y, b.center.z), drum.eulerAngles.y);
                    pad.pieceId = code + "-PAD-" + i;
                    Dirty(pad);
                    SetMaterialLogged(r, MatPad, "bounce pads share one readable colour");
                }
                c.AddPiece(section, pad);
            }
        }

        static GameObject TemplateBouncePad()
        {
            var go = new GameObject("GP_BouncePad");
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, 0.3f, 0f);
            box.size = new Vector3(4.0f, 0.6f, 3.8f);
            var pad = go.AddComponent<CourseBouncePad>();
            pad.footprintRadiusX = 2.0f;
            pad.footprintRadiusZ = 1.9f;
            return go;
        }

        // =================================================================================================
        // I2: HUD
        // =================================================================================================
        static void StageHud(Ctx c)
        {
            bool isNew;
            var hud = Ensure<CourseHud>(c.run.gameObject, out isNew);
            if (isNew)
            {
                hud.run = c.run;
                hud.actor = c.actor;
                hud.hud = UnityEngine.Object.FindFirstObjectByType<UIDocument>(FindObjectsInactive.Include);
                Dirty(hud);
            }
        }

        // =================================================================================================
        // I3: moving platforms + ground rider
        // =================================================================================================
        static void StageMovers(Ctx c)
        {
            bool isNew;
            var rider = Ensure<CourseGroundRider>(c.player, out isNew);
            if (isNew)
            {
                rider.motor = c.motor;
                rider.controller = c.player.GetComponent<CharacterController>();
                Dirty(rider);
            }

            // HCD order for module 05 (GDD appendix 6): Y / Z / X on the three platforms.
            // Cube (1): authored height is the LOWEST point (bias = amplitude), so it can be boarded from the floor.
            // Cube (2): re-staged 0.8 m lower (top 4.0 -> 3.2) so it can be reached from Cube (1) and from Cube (3).
            WirePlatform(c, "Floating Platforms #1", "Cube (1)", "05-MOVER-1-Y", CourseLinearMover.MoveAxis.Y, 6f, 0.75f, 1f, 0f);
            WirePlatform(c, "Floating Platforms #1", "Cube (2)", "05-MOVER-2-Z", CourseLinearMover.MoveAxis.Z, 5f, 0.00f, 0f, 0.8f);
            WirePlatform(c, "Floating Platforms #1", "Cube (3)", "05-MOVER-3-X", CourseLinearMover.MoveAxis.X, 5f, 0.25f, 0f, 0f);
            // Reversed module: same piece, half a cycle out of phase; X and Z reverse by the module's 180 degree turn.
            var a = WirePlatform(c, "Floating Platforms #1 Rev", "Cube (1)", "06-MOVER-1-Y", CourseLinearMover.MoveAxis.Y, 6f, 0.25f, 1f, 0f);
            WirePlatform(c, "Floating Platforms #1 Rev", "Cube (2)", "06-MOVER-2-Z", CourseLinearMover.MoveAxis.Z, 5f, 0.50f, 0f, 0.8f);
            var x = WirePlatform(c, "Floating Platforms #1 Rev", "Cube (3)", "06-MOVER-3-X", CourseLinearMover.MoveAxis.X, 5f, 0.75f, 0f, 0f);

            // Checkpoints 06 and 07 have no static floor to stand on (the floor is out of bounds), so they ride a platform.
            RideRespawn(c, "CP-06", x.transform, "06 entry platform");
            RideRespawn(c, "CP-07", a.transform, "07 entry platform");
        }

        static CourseLinearMover WirePlatform(Ctx c, string section, string cubeName, string id, CourseLinearMover.MoveAxis axis,
            float period, float phase01, float bias, float lowerBy)
        {
            var root = c.Hcd(section);
            string name = "MGPS_Mover " + cubeName;
            bool isNew;
            var go = Piece(Prefab("GP_MoverLinear", TemplateMover), root, name, out isNew);
            var mover = go.GetComponent<CourseLinearMover>();
            if (isNew)
            {
                var cube = FindChild(root, cubeName);
                if (cube == null) throw new InvalidOperationException("Platform not found: " + section + " > " + cubeName);
                go.transform.localPosition = cube.localPosition;
                go.transform.localRotation = Quaternion.identity;
                Log("CHANGE", cube, "parent", PathOf(cube.parent), PathOf(go.transform), "platform mesh becomes the child of its mover (world pose unchanged)");
                cube.SetParent(go.transform, true);
                Dirty(cube);
                if (lowerBy != 0f)
                {
                    Vector3 before = go.transform.position;
                    go.transform.position = before + Vector3.down * lowerBy;
                    Log("CHANGE", go.transform, "position (re-staged height)", V(before), V(go.transform.position),
                        "HCD Q6: platform lowered " + lowerBy.ToString("F2") + " m so the sequence is reachable with a 1.4 m jump");
                }
                Dirty(go.transform);
                mover.pieceId = id;
                mover.axis = axis;
                mover.space = CourseLinearMover.AxisSpace.Local;
                mover.amplitude = 1f;
                mover.period = period;
                mover.phase01 = phase01;
                mover.bias = bias;
                Dirty(mover);
            }
            c.AddPiece(section, mover);
            return mover;
        }

        static void RideRespawn(Ctx c, string checkpointId, Transform platformRoot, string label)
        {
            var cp = FindCheckpoint(c, checkpointId);
            if (cp == null) return;
            string name = "Respawn " + checkpointId + " (rides this platform)";
            if (FindChild(platformRoot, name) != null) return;
            var go = Child(platformRoot, name);
            go.transform.localPosition = new Vector3(0f, 0.25f, 0f);
            go.transform.rotation = Quaternion.Euler(0f, FaceTravel, 0f);
            Log("CHANGE", cp, "respawnPoint", V(cp.RespawnPosition), V(go.transform.position), label + ": the respawn point moves with the platform");
            cp.respawnPoint = go.transform;
            Dirty(cp);
        }

        static GameObject TemplateMover()
        {
            var go = new GameObject("GP_MoverLinear");
            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            go.AddComponent<CourseLinearMover>();
            return go;
        }

        static GameObject TemplateRotator()
        {
            var go = new GameObject("GP_Rotator");
            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            go.AddComponent<CourseRotator>();
            return go;
        }

        // =================================================================================================
        // I4: gameplay ragdoll bridge, sweeper, fake doors, tumbling cubes
        // =================================================================================================
        static void StageImpacts(Ctx c)
        {
            WireRagdoll(c);
            WireSweeper(c);
            WireDoors(c);
            WireIncline(c);
        }

        static void WireRagdoll(Ctx c)
        {
            var rig = UnityEngine.Object.FindFirstObjectByType<DeathDebt.Experimental.PlayerCharacterRig>(FindObjectsInactive.Include);
            var gameplayCamera = c.player.GetComponentInChildren<Camera>(true);

            bool camNew;
            var camGo = Child(c.course, "KnockdownCamera (shows the body while the player is down)", out camNew);
            var cam = Ensure<Camera>(camGo);
            var knock = Ensure<CourseKnockdownCamera>(camGo);
            if (camNew)
            {
                if (gameplayCamera != null) cam.CopyFrom(gameplayCamera);
                cam.enabled = false;
                camGo.tag = "Untagged";
                knock.gameplayCamera = gameplayCamera;
                Dirty(cam); Dirty(knock);
            }

            bool reactionNew;
            var reaction = Ensure<DeathDebt.Experimental.HazardLabReactionController>(c.player, out reactionNew);
            if (reactionNew)
            {
                reaction.motor = c.motor;
                reaction.characterRig = rig;
                Dirty(reaction);
            }

            bool bridgeNew;
            var bridge = Ensure<CourseRagdollBridge>(c.player, out bridgeNew);
            if (bridgeNew)
            {
                bridge.actor = c.actor;
                bridge.run = c.run;
                bridge.reaction = reaction;
                bridge.profileAsset = AssetDatabase.LoadAssetAtPath<DeathDebt.Experimental.HazardLabProfile>(ProfileAssetPath);
                bridge.motor = c.motor;
                bridge.characterRig = rig;
                bridge.knockdownCamera = knock;
                Dirty(bridge);
                if (bridge.profileAsset == null) Debug.LogWarning("CourseCandidateBuilder: HazardLab profile not found at " + ProfileAssetPath);
            }
        }

        static void WireSweeper(Ctx c)
        {
            const string section = "Sweeping Lane #1";
            var sweeper = c.Hcd(section, "Rectangular Sweeper");
            bool isNew;
            var rotator = Ensure<CourseRotator>(sweeper.gameObject, out isNew);
            if (isNew)
            {
                var rb = sweeper.GetComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
                rotator.pieceId = "04-ROTATOR";
                rotator.degreesPerSecond = 60f;
                rotator.clockwise = true;
                Dirty(rb); Dirty(rotator);
            }
            c.AddPiece(section, rotator);
            Prefab("GP_Rotator", TemplateRotator);   // reusable prefab for the catalog; the sweeper uses the HCD's own parent object

            var hub = FindChild(sweeper, "Cylinder");
            var prefab = Prefab("GP_ImpactSource", TemplateImpactSource);
            int i = 0;
            foreach (Transform arm in hub)
            {
                if (!arm.name.StartsWith("Cube")) continue;
                i++;
                bool armNew;
                var go = Piece(prefab, arm, "MGPS_ArmImpact", out armNew);
                var src = go.GetComponent<CourseImpactSource>();
                if (armNew)
                {
                    // HCD Q6: the arm underside (0.85 m) was below the 0.9 m slide capsule. Raised 0.25 m -> underside 1.10 m.
                    Vector3 before = arm.localPosition;
                    arm.localPosition = before + new Vector3(0f, 0.25f, 0f);
                    Log("CHANGE", arm, "localPosition", V(before), V(arm.localPosition), "HCD Q6: sweeper arm raised 0.25 m so a slide (0.9 m capsule) clears the 1.10 m underside");
                    Dirty(arm);

                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.identity;
                    Dirty(go.transform);
                    var mf = arm.GetComponent<MeshFilter>();
                    Vector3 size = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.size : new Vector3(0.5f, 2.2f, 0.5f);
                    Vector3 center = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.center : Vector3.zero;
                    SetBox(go.GetComponent<BoxCollider>(), center, size + new Vector3(0.16f, 0.1f, 0.16f), true);
                    src.pieceId = "04-ARM-" + i;
                    src.tier = CourseImpactTier.Medium;
                    src.direction = CourseImpactSource.DirectionMode.SourceVelocity;
                    src.cooldownSeconds = 1f;
                    Dirty(src);
                    SetMaterialLogged(arm.GetComponent<Renderer>(), MatHazard, "hazards share one readable colour");
                }
                c.AddPiece(section, src);
            }

            // Helper steps: the hub top is 2.0 m, above a 1.4 m jump. A 0.9 m step each side makes the "ride the hub" route testable.
            var helpers = c.Group("04 Sweeper helper steps (HCD Q6 - delete or move freely)");
            Vector3 hubPos = sweeper.position;
            AddStep(helpers, "HubStep East (approach side)", new Vector3(hubPos.x + 1.5f, 0.45f, hubPos.z), new Vector3(1.0f, 0.9f, 1.6f));
            AddStep(helpers, "HubStep West (exit side)", new Vector3(hubPos.x - 1.5f, 0.45f, hubPos.z), new Vector3(1.0f, 0.9f, 1.6f));
        }

        static void AddStep(Transform parent, string name, Vector3 center, Vector3 size)
        {
            if (FindChild(parent, name) != null) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = MatHelper;
            Log("CREATE", go, "GameObject", "-", "box " + V(size) + " at " + V(center), "helper step so the 2.0 m hub top can be reached (hub and arms untouched)");
        }

        static GameObject TemplateImpactSource()
        {
            var go = new GameObject("GP_ImpactSource");
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            go.AddComponent<CourseImpactSource>();
            return go;
        }

        static void WireDoors(Ctx c)
        {
            const string section = "Fake Door Maze";
            var group = c.Group("03 Fake Door Maze pieces (one prefab, nine doors)");
            var prefab = Prefab("GP_BumperDoor", TemplateBumperDoor);
            float[] rowX = { 38.70f, 35.20f, 31.70f };          // frame centres measured in the live scene
            float[] doorZ = { 49.425f, 52.025f, 54.525f };      // opening centres measured in the live scene
            var rows = new CourseDoorMaze.Row[rowX.Length];
            for (int r = 0; r < rowX.Length; r++)
            {
                var doors = new CourseBumperDoor[doorZ.Length];
                for (int d = 0; d < doorZ.Length; d++)
                {
                    bool isNew;
                    var go = Piece(prefab, group, "GP_BumperDoor Row" + (r + 1) + " Door" + (d + 1), out isNew);
                    var door = go.GetComponent<CourseBumperDoor>();
                    if (isNew)
                    {
                        // Local +Z runs through the doorway (world +X after the 90 degree yaw).
                        SetWorld(go.transform, new Vector3(rowX[r], 0f, doorZ[d]), 90f);
                        float height = 2.5f;
                        RaycastHit hit;
                        if (Physics.Raycast(new Vector3(rowX[r], 0.3f, doorZ[d]), Vector3.up, out hit, 5f, ~0, QueryTriggerInteraction.Ignore))
                            height = Mathf.Clamp(hit.point.y - 0.03f, 1.5f, 3.5f);
                        var box = go.GetComponent<BoxCollider>();
                        SetBox(box, new Vector3(0f, height * 0.5f, 0f), new Vector3(1.46f, height, 1.3f), true);
                        door.panel.localScale = new Vector3(1.46f, height, 0.12f);
                        door.panel.localPosition = new Vector3(0f, height * 0.5f, 0f);
                        Dirty(door.panel);
                        door.pieceId = "03-DOOR-R" + (r + 1) + "D" + (d + 1);
                        Dirty(door);
                        Log("CHANGE", door, "measured opening", "-", "height " + height.ToString("F2") + " m, width 1.46 m", "door panel fills the HCD frame opening; the frame is untouched");
                    }
                    doors[d] = door;
                    c.AddPiece(section, door);
                }
                rows[r] = new CourseDoorMaze.Row { name = "Row " + (r + 1) + " (x " + rowX[r].ToString("F1") + ")", doors = doors };
            }

            bool mazeNew;
            var mazeGo = Child(group, "GP_DoorMaze (decides which doors are fake)", out mazeNew);
            var maze = Ensure<CourseDoorMaze>(mazeGo);
            if (mazeNew)
            {
                maze.pieceId = "03-MAZE";
                maze.rows = rows;
                maze.fakesPerRow = 1;
                Dirty(maze);
            }
            c.AddPiece(section, maze);
        }

        static GameObject TemplateBumperDoor()
        {
            var go = new GameObject("GP_BumperDoor");
            var box = go.AddComponent<BoxCollider>();   // before the piece: RequireComponent would add a solid default box
            box.isTrigger = true;
            box.center = new Vector3(0f, 1.25f, 0f);
            box.size = new Vector3(1.46f, 2.5f, 1.3f);
            var door = go.AddComponent<CourseBumperDoor>();
            var panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            panel.name = "Panel";
            panel.transform.SetParent(go.transform, false);
            panel.transform.localPosition = new Vector3(0f, 1.25f, 0f);
            panel.transform.localScale = new Vector3(1.46f, 2.5f, 0.12f);
            panel.GetComponent<MeshRenderer>().sharedMaterial = MatDoor;
            door.panel = panel.transform;
            door.solid = panel.GetComponent<Collider>();
            door.panelRenderer = panel.GetComponent<Renderer>();
            door.hingeLocalPoint = new Vector3(-0.73f, 0f, 0f);
            return go;
        }

        static void WireIncline(Ctx c)
        {
            const string section = "45 Deg Incline Doubled";
            var group = c.Group("10 Incline pieces (two spawners, pooled 3 m cubes)");
            var cubePrefab = Prefab("GP_TumbleCube_3m", TemplateTumbleCube);
            var spawnerPrefab = Prefab("GP_TumblerSpawner", () => TemplateSpawner(cubePrefab.GetComponent<CourseTumbleCube>()));

            bool keepNew;
            var keepGo = Child(group, "KeepInside (cubes that leave this box are removed)", out keepNew);
            var keep = Ensure<BoxCollider>(keepGo);
            if (keepNew)
            {
                keepGo.transform.position = new Vector3(-37.2f, 9f, 52.01f);
                SetBox(keep, Vector3.zero, new Vector3(15.6f, 26f, 13f), true);
            }

            // The slope surface satisfies y = -x - 29.907 (measured). Normal (0.7071, 0.7071, 0), downhill (0.7071, -0.7071, 0).
            Vector3 normal = new Vector3(0.70711f, 0.70711f, 0f);
            Vector3 downhill = new Vector3(0.70711f, -0.70711f, 0f);
            var rot = Quaternion.LookRotation(downhill, normal);
            var upper = AddSpawner(c, group, spawnerPrefab, "GP_TumblerSpawner Upper lane (Running Lane 7)", "10-SPAWNER-UPPER",
                SurfacePoint(-42.0f) + normal * 1.8f, rot, 2.0f, 101, keep);
            var lower = AddSpawner(c, group, spawnerPrefab, "GP_TumblerSpawner Lower lane (Running Lane 6)", "10-SPAWNER-LOWER",
                SurfacePoint(-35.0f) + normal * 1.8f, rot, 5.5f, 202, keep);
            if (upper.partner == null) { upper.partner = lower; Dirty(upper); }
            if (lower.partner == null) { lower.partner = upper; Dirty(lower); }
            c.AddPiece(section, upper);
            c.AddPiece(section, lower);
        }

        static Vector3 SurfacePoint(float x)
        {
            return new Vector3(x, -x - 29.907f, 52.01f);
        }

        static CourseTumblerSpawner AddSpawner(Ctx c, Transform group, GameObject prefab, string name, string id, Vector3 position, Quaternion rotation,
            float firstDelay, int seedOffset, BoxCollider keep)
        {
            bool isNew;
            var go = Piece(prefab, group, name, out isNew);
            var s = go.GetComponent<CourseTumblerSpawner>();
            if (isNew)
            {
                go.transform.SetPositionAndRotation(position, rotation);
                Dirty(go.transform);
                s.pieceId = id;
                s.firstSpawnDelay = firstDelay;
                s.seedOffset = seedOffset;
                s.keepInside = keep;
                Dirty(s);
            }
            return s;
        }

        static GameObject TemplateTumbleCube()
        {
            EnsureFolder(KitRoot + "/Materials");
            string pmPath = KitRoot + "/Materials/CK_TumbleCube.physicMaterial";
            var pm = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(pmPath);
            if (pm == null)
            {
                pm = new PhysicsMaterial("CK_TumbleCube")
                {
                    dynamicFriction = 1.2f, staticFriction = 1.2f, bounciness = 0.05f,
                    frictionCombine = PhysicsMaterialCombine.Maximum, bounceCombine = PhysicsMaterialCombine.Minimum
                };
                AssetDatabase.CreateAsset(pm, pmPath);
                AssetDatabase.SaveAssetIfDirty(pm);
            }

            var go = new GameObject("GP_TumbleCube_3m");
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 150f;
            var box = go.AddComponent<BoxCollider>();
            box.size = Vector3.one * 3f;
            box.sharedMaterial = pm;
            go.AddComponent<CourseTumbleCube>();

            var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.DestroyImmediate(visual.GetComponent<Collider>());
            visual.name = "Visual (3 m cube)";
            visual.transform.SetParent(go.transform, false);
            visual.transform.localScale = Vector3.one * 3f;
            visual.GetComponent<MeshRenderer>().sharedMaterial = MatCube;

            var trig = new GameObject("ImpactTrigger (rates each hit by closing speed)");
            trig.transform.SetParent(go.transform, false);
            var tb = trig.AddComponent<BoxCollider>();
            tb.isTrigger = true;
            tb.size = Vector3.one * 3.3f;
            var src = trig.AddComponent<CourseImpactSource>();
            src.pieceId = "10-CUBE";
            src.speedRated = true;
            src.maxTier = CourseImpactTier.Heavy;
            src.direction = CourseImpactSource.DirectionMode.SourceVelocity;
            src.velocityBody = rb;
            src.cooldownSeconds = 1f;
            return go;
        }

        static GameObject TemplateSpawner(CourseTumbleCube cube)
        {
            var go = new GameObject("GP_TumblerSpawner");
            var s = go.AddComponent<CourseTumblerSpawner>();
            s.cubePrefab = cube;
            s.cubeLifetime = 12f;
            // Local +X is across the slope. Three lateral slots for a 3 m cube in an 8 m lane.
            float[] xs = { 2.41f, 0f, -2.39f };
            string[] names = { "A (south)", "B (centre)", "C (north)" };
            var slots = new Transform[xs.Length];
            var warnings = new GameObject[xs.Length];
            for (int i = 0; i < xs.Length; i++)
            {
                var slot = new GameObject("Slot " + names[i]);
                slot.transform.SetParent(go.transform, false);
                slot.transform.localPosition = new Vector3(xs[i], 0f, 0f);
                slots[i] = slot.transform;
                var w = FlatQuad(go.transform, "Warning " + names[i], new Vector3(xs[i], -1.75f, 0f), new Vector2(3f, 3f), MatWarning);
                w.SetActive(false);
                warnings[i] = w;
            }
            s.spawnSlots = slots;
            s.slotWarnings = warnings;
            return go;
        }

        // =================================================================================================
        // I5: sphere carry, reward chest, victory emote
        // =================================================================================================
        static void StageCarryAndReward(Ctx c)
        {
            const string section = "Bonus Objective";
            var bonus = c.Hcd(section);
            bool isNew;
            var wrapper = Piece(Prefab("GP_CarryableSphere", TemplateCarryable), bonus, "MGPS_Sphere (carryable wrapper)", out isNew);
            var carryable = wrapper.GetComponent<CourseCarryable>();
            if (isNew)
            {
                var sphere = FindChild(bonus, "Sphere");
                if (sphere == null) throw new InvalidOperationException("HCD sphere not found under Bonus Objective");
                // The authored sphere sat 0.1 m inside the pedestal top; a physics body there would pop. Raised 0.12 m.
                wrapper.transform.position = sphere.position + Vector3.up * 0.12f;
                wrapper.transform.rotation = Quaternion.identity;
                Dirty(wrapper.transform);
                Log("CHANGE", sphere, "parent / position", PathOf(sphere.parent) + " @ " + V(sphere.position), PathOf(wrapper.transform) + " @ " + V(wrapper.transform.position),
                    "sphere mesh becomes the visual child of a Rigidbody + SphereCollider wrapper; raised 0.12 m to rest on the pedestal");
                sphere.SetParent(wrapper.transform, false);
                sphere.localPosition = Vector3.zero;
                Dirty(sphere);
                var mc = sphere.GetComponent<MeshCollider>();
                if (mc != null && mc.enabled)
                {
                    Log("CHANGE", mc, "enabled", "True", "False", "the 1,280-triangle non-convex mesh collider cannot be a dynamic body; the wrapper's SphereCollider replaces it");
                    mc.enabled = false;
                    Dirty(mc);
                }
                var r = sphere.GetComponent<Renderer>();
                SetMaterialLogged(r, MatSphere, "objective sphere gets its own colour; also lets the lost-state tint work");
                carryable.pieceId = "02-SPHERE";
                carryable.tintRenderers = r != null ? new[] { r } : new Renderer[0];
                Dirty(carryable);
            }
            c.AddPiece(section, carryable);

            bool carrierNew;
            var carrier = Ensure<CourseCarrier>(c.player, out carrierNew);
            if (carrierNew)
            {
                carrier.actor = c.actor;
                carrier.motor = c.motor;
                carrier.input = c.input;
                carrier.controller = c.player.GetComponent<CharacterController>();
                Dirty(carrier);
            }

            var group = c.Group("11 Finish pieces");
            var chestGo = Piece(Prefab("GP_RewardChest", TemplateRewardChest), group, "GP_RewardChest (appears when the bonus is earned)", out isNew);
            var chest = chestGo.GetComponent<CourseRewardChest>();
            if (isNew)
            {
                SetWorld(chestGo.transform, new Vector3(-51.5f, 14.0f, 52.01f), 90f);
                chest.pieceId = "11-CHEST";
                Dirty(chest);
            }
            c.AddPiece("Finish Lane", chest);

            bool emoteNew;
            var emote = Ensure<CourseVictoryEmote>(c.run.gameObject, out emoteNew);
            if (emoteNew)
            {
                emote.run = c.run;
                emote.characterRig = UnityEngine.Object.FindFirstObjectByType<DeathDebt.Experimental.PlayerCharacterRig>(FindObjectsInactive.Include);
                emote.viewRig = c.player.GetComponentInChildren<ThirdPersonCameraRig>(true);
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(DanceFbxPath))
                {
                    var clip = o as AnimationClip;
                    if (clip != null && clip.name.EndsWith("Dance_Loop")) { emote.clip = clip; break; }
                }
                if (emote.clip == null) Debug.LogWarning("CourseCandidateBuilder: Dance_Loop clip not found in " + DanceFbxPath);
                Dirty(emote);
            }
        }

        static GameObject TemplateCarryable()
        {
            var go = new GameObject("GP_CarryableSphere");
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 8f;
            var col = go.AddComponent<SphereCollider>();
            col.radius = 0.5f;
            go.AddComponent<CourseCarryable>();
            return go;
        }

        static GameObject TemplateRewardChest()
        {
            var go = new GameObject("GP_RewardChest");
            var chest = go.AddComponent<CourseRewardChest>();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ChestPrefabPath);
            GameObject visual;
            if (model != null)
            {
                visual = (GameObject)PrefabUtility.InstantiatePrefab(model, go.transform);
                visual.transform.localScale = Vector3.one * 1.5f;
            }
            else
            {
                visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
                visual.transform.SetParent(go.transform, false);
                visual.transform.localPosition = new Vector3(0f, 0.4f, 0f);
                visual.transform.localScale = new Vector3(1.2f, 0.8f, 0.8f);
                Debug.LogWarning("CourseCandidateBuilder: chest model not found, using a box: " + ChestPrefabPath);
            }
            visual.name = "ChestVisual (hidden until the bonus is earned)";
            chest.chestVisual = visual;
            foreach (var t in visual.GetComponentsInChildren<Transform>(true))
                if (t != visual.transform && t.name.Contains("Lid")) { chest.lid = t; break; }
            var cards = new List<CardDefinition>();
            foreach (var p in CardPaths)
            {
                var card = AssetDatabase.LoadAssetAtPath<CardDefinition>(p);
                if (card != null) cards.Add(card);
            }
            chest.powerUpPool = cards.ToArray();
            return go;
        }

        // =================================================================================================
        // I6: module metadata on the eleven HCD section roots
        // =================================================================================================
        struct ModuleSpec
        {
            public string section, id, display, checkpoint, sphereNote, notes;
            public int order;
            public bool isStart, isFinish;
            public Vector3 entry, exit;
            public CourseAbility abilities;
            public SphereFeasibility sphere;
        }

        static void StageModules(Ctx c)
        {
            const float z = 52.01f;
            var W = CourseAbility.Walk; var J = CourseAbility.Jump; var S = CourseAbility.Sprint;
            var Sl = CourseAbility.Slide; var Cr = CourseAbility.Crouch; var Ca = CourseAbility.Carry; var R = CourseAbility.RideMovingGround;
            var specs = new[]
            {
                new ModuleSpec { section = "Bonus Objective", id = "MOD-02-BONUS", display = "02 Bonus Objective", order = 1, checkpoint = "CP-02",
                    entry = new Vector3(58.6f, 0f, z), exit = new Vector3(50.5f, 3.0f, 54.0f), abilities = W | Ca,
                    sphere = SphereFeasibility.PushAndCarry, sphereNote = "Sphere starts on the pedestal. Carry (E) or push it off into the Starting Lane.",
                    notes = "Sits before the start. The exit is a 3 m drop into the Starting Lane (the authoring check reports this as a seam)." },
                new ModuleSpec { section = "Starting Lane", id = "MOD-01-START", display = "01 Starting Lane", order = 2, isStart = true, checkpoint = "CP-01",
                    entry = new Vector3(49.6f, 0f, z), exit = new Vector3(40.0f, 0f, z), abilities = W,
                    sphere = SphereFeasibility.PushAndCarry, sphereNote = "Flat lane.", notes = "Holds the start zone (dwell 3 s, countdown 5..0)." },
                new ModuleSpec { section = "Fake Door Maze", id = "MOD-03-DOORS", display = "03 Fake Door Maze", order = 3, checkpoint = "CP-03",
                    entry = new Vector3(40.0f, 0f, z), exit = new Vector3(30.0f, 0f, z), abilities = W | Cr,
                    sphere = SphereFeasibility.PushAndCarry, sphereNote = "A pushed sphere opens real doors. Carried standing, the sphere is drawn through the 2.5 m lintel (no collision while carried); crouching avoids the clip.",
                    notes = "Three rows of three doors, one fake per row, seeded per official run." },
                new ModuleSpec { section = "Sweeping Lane #1", id = "MOD-04-SWEEPER", display = "04 Sweeping Lane", order = 4, checkpoint = "CP-04",
                    entry = new Vector3(30.0f, 0f, z), exit = new Vector3(20.0f, 0f, 54.0f), abilities = W | J | S | Sl,
                    sphere = SphereFeasibility.PushAndCarry, sphereNote = "A Medium arm hit drops the carried sphere. A 1.1 m strip along each wall is not swept (HCD decision open).",
                    notes = "Clockwise hub, four arms raised 0.25 m. Routes: slide under (needs sprint), ride the hub via the helper steps, or the wall strip." },
                new ModuleSpec { section = "Floating Platforms #1", id = "MOD-05-PLATFORMS", display = "05 Floating Platforms", order = 5, checkpoint = "CP-05",
                    entry = new Vector3(20.0f, 0f, 54.0f), exit = new Vector3(10.0f, 2.2f, z), abilities = W | J | R,
                    sphere = SphereFeasibility.CarryOnly, sphereNote = "Push is not feasible across platforms. The red floor is out of bounds for the player only; a dropped sphere stays in play.",
                    notes = "Y / Z / X movers (HCD order). Cube (2) re-staged 0.8 m lower. The floor is a fall zone by default (HCD decision open)." },
                new ModuleSpec { section = "Floating Platforms #1 Rev", id = "MOD-06-PLATFORMS-REV", display = "06 Floating Platforms Reversed", order = 6, checkpoint = "CP-06",
                    entry = new Vector3(10.0f, 2.2f, z), exit = new Vector3(0.0f, 2.25f, z), abilities = W | J | R,
                    sphere = SphereFeasibility.CarryOnly, sphereNote = "As module 05.", notes = "Same piece settings, half a cycle out of phase; X and Z reverse with the 180 degree turn." },
                new ModuleSpec { section = "Bouncing Drum Pads #1", id = "MOD-07-DRUMS", display = "07 Bouncing Drum Pads", order = 7, checkpoint = "CP-07",
                    entry = new Vector3(0.0f, 2.25f, z), exit = new Vector3(-9.85f, 2.25f, z), abilities = W | J,
                    sphere = SphereFeasibility.CarryOnly, sphereNote = "A free sphere bounces on the pads but cannot be steered.", notes = "Three pads, one shared prefab." },
                new ModuleSpec { section = "Bouncing Drum Pads #1 (1)", id = "MOD-08-DRUMS-REV", display = "08 Bouncing Drum Pads Reversed", order = 8, checkpoint = "CP-08",
                    entry = new Vector3(-9.85f, 2.25f, z), exit = new Vector3(-19.85f, 2.25f, z), abilities = W | J,
                    sphere = SphereFeasibility.CarryOnly, sphereNote = "As module 07.", notes = "Same pads, module turned 180 degrees. Exit is a 2.25 m drop onto the Checkered Lane." },
                new ModuleSpec { section = "Checkered Lane", id = "MOD-09-CHECKERED", display = "09 Checkered Lane", order = 9, checkpoint = "CP-09",
                    entry = new Vector3(-19.9f, 0f, 53.0f), exit = new Vector3(-29.85f, 0f, 52.75f), abilities = W | J,
                    sphere = SphereFeasibility.CarryOnly, sphereNote = "A pushed 1 m sphere drops through the 1-2 m holes: out of bounds, bonus lost.",
                    notes = "Hole pattern unchanged. The void below is a fall zone (return to checkpoint, clock keeps running)." },
                new ModuleSpec { section = "45 Deg Incline Doubled", id = "MOD-10-INCLINE", display = "10 45 Degree Incline Doubled", order = 10, checkpoint = "CP-10",
                    entry = new Vector3(-29.85f, 0f, 52.75f), exit = new Vector3(-44.05f, 14.05f, z), abilities = W | J,
                    sphere = SphereFeasibility.CarryOnly, sphereNote = "Pushing a sphere up 14 m at 45 degrees is not practical. Medium/Heavy cube hits drop it and it rolls back down.",
                    notes = "Needs a movement profile with a walkable slope limit above 45 degrees (the staging profile's 72). Two spawners, 3 m cubes." },
                new ModuleSpec { section = "Finish Lane", id = "MOD-11-FINISH", display = "11 Finish Lane", order = 11, isFinish = true, checkpoint = "CP-11",
                    entry = new Vector3(-44.05f, 14.05f, z), exit = new Vector3(-53.5f, 14.0f, z), abilities = W,
                    sphere = SphereFeasibility.PushAndCarry, sphereNote = "The sphere counts when carried, or resting inside the finish zone, as the player crosses.",
                    notes = "Finish zone, reward chest (demo), stand-in victory emote." },
            };

            foreach (var s in specs)
            {
                var root = c.Hcd(s.section);
                bool isNew;
                var m = Ensure<CourseModule>(root.gameObject, out isNew);
                if (isNew)
                {
                    m.moduleId = s.id;
                    m.displayName = s.display;
                    m.revision = "r1";
                    m.order = s.order;
                    m.isStart = s.isStart;
                    m.isFinish = s.isFinish;
                    m.entry = Socket(root, "MGPS_Entry (module entry socket)", s.entry);
                    m.exit = Socket(root, "MGPS_Exit (module exit socket)", s.exit);
                    m.checkpoint = FindCheckpoint(c, s.checkpoint);
                    m.requiredAbilities = s.abilities;
                    m.sphere = s.sphere;
                    m.sphereNote = s.sphereNote;
                    m.designNotes = s.notes;
                    List<CoursePiece> list;
                    m.pieces = c.sectionPieces.TryGetValue(s.section, out list) ? list.ToArray() : new CoursePiece[0];
                    m.CaptureBounds();
                    Dirty(m);
                }
            }
        }

        static Transform Socket(Transform root, string name, Vector3 worldPos)
        {
            var go = Child(root, name);
            go.transform.SetPositionAndRotation(worldPos, Quaternion.Euler(0f, FaceTravel, 0f));
            Dirty(go.transform);
            return go.transform;
        }
    }
}
