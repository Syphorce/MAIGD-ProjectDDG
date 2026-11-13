using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// Independent QA (Character Animation milestone, 2026-10-29). Derived from the HCD directive, not from the implementation.
    /// Thresholds are QA's, fixed before the run and stated in each assertion. Metrics go to the test output ("QA METRIC").
    /// </summary>
    public static class QA_CHA_Util
    {
        public static readonly int[] Approved = { 4, 5, 7, 9, 14, 18, 19 };
        public const string LibraryPath = "Assets/DeathDebt/Experimental/CharacterVariations/CharacterVariationLibrary.asset";
        public const string GalleryPath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterVariationGallery.unity";

        public static void Metric(string s) => TestContext.WriteLine("METRIC QA " + s);
        public static string F(float v) => v.ToString("F3", CultureInfo.InvariantCulture);

        public static CharacterVariationLibrary Library()
        {
#if UNITY_EDITOR
            return AssetDatabase.LoadAssetAtPath<CharacterVariationLibrary>(LibraryPath);
#else
            return null;
#endif
        }

        /// <summary>World-space vertices of a skinned renderer in its current pose.</summary>
        public static Vector3[] Baked(SkinnedMeshRenderer r, UnityEngine.Mesh scratch)
        {
            // Probed on this rig (edit mode, preview scene): BakeMesh(useScale:false) returns world-sized vertices relative to the
            // renderer's position/rotation (the bone scales are already applied); useScale:true shrinks them by the renderer scale.
            r.BakeMesh(scratch, false);
            var m = Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
            var v = scratch.vertices;
            for (int i = 0; i < v.Length; i++) v[i] = m.MultiplyPoint3x4(v[i]);
            return v;
        }

        public static HashSet<string> WornSlots(CharacterAppearance a) =>
            new HashSet<string>(OutfitAssembler.Slots.Where(s => s != OutfitAssembler.HairSlot && a.IsWorn(s)));
    }

    /// <summary>Shortlist, outfit descriptions, archive, modular clothing, head independence (no scene needed).</summary>
    [Category("QA_CharacterAnimation")]
    public class QA_CHA_ShortlistAppearanceTests
    {
        [Test]
        // Rev 2 (HCD decision 2026-10-29, supersedes "archive non-destructively"): the 13 unused outfits are deleted, not archived.
        public void QA_CHA_01_Shortlist_IsExactlyTheSevenApproved_AndUnusedAreDeleted()
        {
            var lib = QA_CHA_Util.Library();
            Assert.IsNotNull(lib, "Library asset missing");
            CollectionAssert.AreEqual(QA_CHA_Util.Approved, lib.approvedIds, "approvedIds must be exactly CV04,05,07,09,14,18,19");
            var shown = lib.ApprovedPrefabs();
            Assert.AreEqual(7, shown.Length, "ApprovedPrefabs count");
            for (int i = 0; i < 7; i++)
                StringAssert.StartsWith($"CV{QA_CHA_Util.Approved[i]:00}_", shown[i].name, "approved prefab order/name");
            for (int id = 1; id <= 20; id++)
            {
                bool keep = QA_CHA_Util.Approved.Contains(id);
                bool hasPreset = lib.IndexOf(id) >= 0, hasPrefab = lib.Prefab(id) != null;
                Assert.AreEqual(keep, hasPreset, $"preset CV{id:00} {(keep ? "missing" : "should be deleted")}");
                Assert.AreEqual(keep, hasPrefab, $"prefab CV{id:00} {(keep ? "missing" : "should be deleted")}");
#if UNITY_EDITOR
                bool hasGen = AssetDatabase.LoadMainAssetAtPath($"Assets/DeathDebt/Experimental/CharacterVariations/Generated/CV{id:00}_Outfit.asset") != null;
                Assert.AreEqual(keep, hasGen, $"Generated CV{id:00} {(keep ? "missing" : "should be deleted")}");
                if (!keep)
                {
                    int presets = AssetDatabase.FindAssets($"CV{id:00}_", new[] { "Assets/DeathDebt/Experimental/CharacterVariations" }).Length;
                    Assert.AreEqual(0, presets, $"CV{id:00} assets remain somewhere under CharacterVariations");
                }
#endif
            }
            Assert.IsTrue(lib.presets.All(p => p != null) && lib.prefabs.All(p => p != null), "library has dangling (missing) entries");
        }

        static CharacterAppearancePreset P(CharacterVariationLibrary lib, int id) => lib.presets[lib.IndexOf(id)];
        static bool Sneaker(ShoeStyle s) => s == ShoeStyle.WhiteSneaker || s == ShoeStyle.DarkSneaker;

        [Test]
        public void QA_CHA_02_ApprovedOutfits_MatchTheHCDDescriptions()
        {
            var lib = QA_CHA_Util.Library();
            var fails = new List<string>();
            void Check(bool ok, string msg) { if (!ok) fails.Add(msg); }

            var p = P(lib, 4);
            Check(p.pants == PantsStyle.Cuffed, "CV04 rolled cuffs");
            Check(p.leftShoe == ShoeStyle.None && p.rightShoe == ShoeStyle.None && p.leftSock == SockStyle.None && p.rightSock == SockStyle.None, "CV04 barefoot");
            p = P(lib, 5);
            Check(p.jacket == JacketMode.TiedAtWaist, "CV05 jacket tied at waist");
            p = P(lib, 7);
            Check(p.jacket == JacketMode.Open, "CV07 open jacket");
            Check(p.leftShoe == ShoeStyle.None && p.rightShoe == ShoeStyle.None && p.leftSock != SockStyle.None && p.rightSock != SockStyle.None, "CV07 socks, no shoes");
            p = P(lib, 9);
            Check(((p.jacketWear | p.pantsWear) & Wear.Bloodstained) != 0, "CV09 bloodstained");
            p = P(lib, 14);
            Check(((p.jacketWear | p.pantsWear) & (Wear.Dirty | Wear.Muddy | Wear.Faded | Wear.Scuffed)) != 0, "CV14 weathered");
            Check(p.leftShoe == ShoeStyle.None && p.rightShoe == ShoeStyle.None && p.leftSock == SockStyle.None && p.rightSock == SockStyle.None, "CV14 barefoot");
            p = P(lib, 18);
            Check(p.sleeves == SleeveStyle.Short && p.jacket != JacketMode.Off && p.jacket != JacketMode.TiedAtWaist, "CV18 short-sleeved jacket worn");
            Check(Sneaker(p.leftShoe) && Sneaker(p.rightShoe), "CV18 sneakers");
            p = P(lib, 19);
            Check(p.sleeves == SleeveStyle.Rolled && p.jacket != JacketMode.Off, "CV19 rolled sleeves");
            Check(p.leftShoe != p.rightShoe || p.leftSock != p.rightSock, "CV19 asymmetric footwear");
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }
    }

    /// <summary>Head (skin/hair/colour) independent of outfit; garments bound and attached while animating. Runs in the test scene.</summary>
    [Category("QA_CharacterAnimation")]
    public class QA_CHA_AppearanceRuntimeTests
    {
        [UnityTest]
        public IEnumerator QA_CHA_03_EverySkinHairColour_OnEveryOutfit_KeepsOutfit_NoNewPrefabs()
        {
            var lib = QA_CHA_Util.Library();
#if UNITY_EDITOR
            int prefabsBefore = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/DeathDebt/Experimental/CharacterVariations/Prefabs" }).Length;
#endif
            var fails = new List<string>();
            int combos = 0;
            foreach (int id in QA_CHA_Util.Approved)
            {
                var go = lib.Spawn(id, null);
                yield return null;
                var a = go.GetComponent<CharacterAppearance>();
                string presetJson = JsonUtility.ToJson(a.preset);
                var slots = QA_CHA_Util.WornSlots(a);
                var (s0, h0, c0) = (a.preset.skin, a.preset.hair, a.preset.hairColor);
                var heads = new List<(SkinTone, HairStyle, HairColor)>();
                foreach (SkinTone s in System.Enum.GetValues(typeof(SkinTone))) heads.Add((s, h0, c0));
                foreach (HairStyle h in System.Enum.GetValues(typeof(HairStyle))) heads.Add((s0, h, c0));
                foreach (HairColor c in System.Enum.GetValues(typeof(HairColor))) heads.Add((s0, h0, c));
                heads.Add((SkinTone.Deep, HairStyle.Locs, HairColor.Ash)); // a combined change
                foreach (var (s, h, c) in heads)
                {
                    a.ApplyHead(s, h, c);
                    combos++;
                    if (a.Head != (s, h, c)) fails.Add($"CV{id:00} head {s}/{h}/{c} not applied");
                    if (!slots.SetEquals(QA_CHA_Util.WornSlots(a))) fails.Add($"CV{id:00} outfit slots changed with head {s}/{h}/{c}");
                }
                if (JsonUtility.ToJson(a.preset) != presetJson) fails.Add($"CV{id:00} preset asset was modified");
                Object.Destroy(go);
                yield return null;
            }
#if UNITY_EDITOR
            int prefabsAfter = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/DeathDebt/Experimental/CharacterVariations/Prefabs" }).Length;
            Assert.AreEqual(prefabsBefore, prefabsAfter, "Head changes created prefabs");
            QA_CHA_Util.Metric($"head_combinations_checked={combos} prefabs={prefabsAfter}");
#endif
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        [UnityTest]
        public IEnumerator QA_CHA_04_Garments_ShareSkeleton_AndStayAttached_WhileRunningAndJumping()
        {
            var lib = QA_CHA_Util.Library();
            var mesh = new UnityEngine.Mesh();
            var fails = new List<string>();
            float worst = 0f;
            foreach (int id in QA_CHA_Util.Approved)
            {
                var go = lib.Spawn(id, null);
                go.transform.position = new Vector3(id * 3f, 0f, 0f);
                yield return null;
                var a = go.GetComponent<CharacterAppearance>();
                var drv = go.GetComponent<CharacterLocomotionAnimator>();
                var anim = drv.animator;
                // Element-wise bone identity (not only the count).
                foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (r.rootBone != a.body.rootBone) fails.Add($"CV{id:00} {r.name} root bone differs");
                    if (!r.bones.SequenceEqual(a.body.bones)) fails.Add($"CV{id:00} {r.name} bone list differs");
                }
                var bones = anim.transform.GetComponentsInChildren<Transform>().Where(t => t != anim.transform).ToArray();
                for (int phase = 0; phase < 3; phase++)
                {
                    drv.SetPreviewMotion(phase == 0 ? new Vector3(0, 0, 6.5f) : phase == 1 ? new Vector3(6.5f, 0, 0) : new Vector3(0, 4f, 3f), phase != 2);
                    for (int f = 0; f < 40; f++)
                    {
                        yield return null;
                        if (f % 10 != 9) continue;
                        var bb = new Bounds(bones[0].position, Vector3.zero);
                        foreach (var t in bones) bb.Encapsulate(t.position);
                        bb.Expand(0.40f); // 0.20 m margin each side: catches detached/flying garments, not thickness
                        foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>())
                        {
                            if (!r.gameObject.activeInHierarchy || r.sharedMesh == null) continue;
                            foreach (var v in QA_CHA_Util.Baked(r, mesh))
                            {
                                if (!bb.Contains(v))
                                {
                                    float d = Mathf.Sqrt(bb.SqrDistance(v));
                                    worst = Mathf.Max(worst, d);
                                    fails.Add($"CV{id:00} {r.name} vertex {d:F2} m outside the skeleton (+0.2 m) in phase {phase}");
                                    break;
                                }
                            }
                        }
                    }
                }
                Object.Destroy(go);
                yield return null;
            }
            Object.Destroy(mesh);
            QA_CHA_Util.Metric($"garment_outside_skeleton_worst_m={QA_CHA_Util.F(worst)}");
            Assert.IsEmpty(fails, string.Join("; ", fails.Take(10)));
        }
    }

    /// <summary>Foot-slip method control: an unscaled outfit moved at each gait's own speed (the adapter's blend thresholds).</summary>
    [Category("QA_CharacterAnimation")]
    public class QA_CHA_FootSlipControlTests
    {
        [UnityTest]
        public IEnumerator QA_CHA_05_FootSlip_ByGaitSpeed_ControlForTheLabMeasurement()
        {
            var lib = QA_CHA_Util.Library();
            float prevCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            var go = lib.Spawn(4, null);
            var drv = go.GetComponent<CharacterLocomotionAnimator>();
            drv.animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; // test scene has no rendering camera
            var lt = drv.animator.GetBoneTransform(HumanBodyBones.LeftToes); var rt = drv.animator.GetBoneTransform(HumanBodyBones.RightToes);
            var lines = new List<string>();
            float runRatio = 0f;
            foreach (float v in new[] { CharacterLocomotionAnimator.WalkSpeed, CharacterLocomotionAnimator.JogSpeed, CharacterLocomotionAnimator.SprintSpeed, 5.0f, 6.5f })
            {
                go.transform.position = Vector3.zero;
                drv.SnapToStanding();
                drv.SetPreviewMotion(new Vector3(0f, 0f, v), true);
                for (int f = 0; f < 40; f++) { go.transform.position += Vector3.forward * v / 60f; yield return null; }
                var sl = new List<float>(); var sr = new List<float>();
                Vector3 pl = lt.position, pr = rt.position;
                for (int f = 0; f < 90; f++)
                {
                    go.transform.position += Vector3.forward * v / 60f;
                    yield return null;
                    var dl = lt.position - pl; dl.y = 0; var dr = rt.position - pr; dr.y = 0;
                    sl.Add(dl.magnitude * 60f); sr.Add(dr.magnitude * 60f);
                    pl = lt.position; pr = rt.position;
                }
                var slow = sl.OrderBy(x => x).Take(sl.Count / 4).Concat(sr.OrderBy(x => x).Take(sr.Count / 4)).OrderBy(x => x).ToList();
                float med = slow[slow.Count / 2];
                float min = Mathf.Min(sl.Min(), sr.Min());
                lines.Add($"speed={v:F2} stance_slip={med:F2} m/s ({med / v * 100f:F0}%) min_toe_speed={min:F2} playRate={drv.animator.GetFloat(CharacterLocomotionAnimator.PlayRateId):F2}");
                if (Mathf.Approximately(v, 6.5f)) runRatio = med / v;
            }
            Object.Destroy(go);
            Time.captureDeltaTime = prevCapture;
            foreach (var l in lines) QA_CHA_Util.Metric("slip_control " + l);
            Assert.Less(runRatio, 0.25f, "planted foot slide at the 6.5 m/s game speed (limit 25% of ground speed)");
        }
    }

    /// <summary>Movement Lab with the body: real input through the virtual keyboard, fixed 1/60 s frames.</summary>
    [Category("QA_CharacterAnimation")]
    public class QA_CHA_MovementLabBodyTests : MovementLabFixture
    {
        PlayerCharacterRig body;
        CharacterLocomotionAnimator Drv => body.Driver;
        Animator Anim => body.Driver.animator;
        Camera Cam => rig.Camera;

        IEnumerator Load()
        {
            yield return LoadLab();
            body = Object.FindFirstObjectByType<PlayerCharacterRig>();
            Assert.IsNotNull(body, "PlayerCharacterRig missing from MovementLab");
            yield return SettleAt(LaneStation);
            yield return Frames(20);
        }

        IEnumerator Tap(UnityEngine.InputSystem.Controls.ButtonControl k)
        {
            Press(k);
            yield return null;
            Release(k);
            yield return Frames(3);
        }

        void PressKeys(params UnityEngine.InputSystem.Key[] keys) => Press(keyboard, keys); // whole state in one event

        void Press(UnityEngine.InputSystem.Keyboard kb, UnityEngine.InputSystem.Key[] keys)
        {
            var state = new UnityEngine.InputSystem.LowLevel.KeyboardState(keys);
            InputSystemQueueState(kb, state);
        }

        void InputSystemQueueState(UnityEngine.InputSystem.Keyboard kb, UnityEngine.InputSystem.LowLevel.KeyboardState s)
        {
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, s);
            UnityEngine.InputSystem.InputSystem.Update();
        }

        [UnityTest]
        public IEnumerator QA_CHA_10_LabKeys_CycleOnlyApprovedOutfits_HeadKeysKeepOutfit()
        {
            yield return Load();
            var seen = new List<int> { body.OutfitId };
            for (int i = 0; i < 7; i++) { yield return Tap(keyboard.f2Key); seen.Add(body.OutfitId); }
            QA_CHA_Util.Metric("F2 sequence " + string.Join(",", seen));
            CollectionAssert.AreEqual(new[] { 4, 5, 7, 9, 14, 18, 19, 4 }, seen, "F2 must step through the 7 approved outfits and wrap");
            yield return Tap(keyboard.f1Key);
            Assert.AreEqual(19, body.OutfitId, "F1 steps back");
            int outfit = body.OutfitId;
            var skin = body.Skin; var hair = body.Hair; var col = body.HairColour;
            yield return Tap(keyboard.f3Key);
            Assert.AreNotEqual(skin, body.Skin, "F3 changes skin");
            yield return Tap(keyboard.f4Key);
            Assert.AreNotEqual(hair, body.Hair, "F4 changes hairstyle");
            yield return Tap(keyboard.f5Key);
            Assert.AreNotEqual(col, body.HairColour, "F5 changes hair colour");
            Assert.AreEqual(outfit, body.OutfitId, "head keys must keep the outfit");
            Assert.AreEqual((body.Skin, body.Hair, body.HairColour), body.Appearance.Head, "body dressed with chosen head");
            yield return Tap(keyboard.f2Key);
            Assert.AreEqual((body.Skin, body.Hair, body.HairColour), body.Appearance.Head, "head carries over to next outfit");
        }

        [UnityTest]
        public IEnumerator QA_CHA_11_InspectionView_IsSeparateAndCanBeTurnedOff_PlayerCameraUnchanged()
        {
            yield return Load();
            var camPos = Cam.transform.localPosition; var camRot = Cam.transform.localRotation; float fov = Cam.fieldOfView;
            var rect = Cam.rect;
            var views = new List<PlayerCharacterRig.InspectionView> { body.View };
            for (int i = 0; i < 4; i++) { yield return Tap(keyboard.f6Key); views.Add(body.View); }
            QA_CHA_Util.Metric("F6 views " + string.Join(",", views) + " startView=" + views[0]);
            Assert.Contains(PlayerCharacterRig.InspectionView.Off, views, "F6 must reach Off");
            while (body.View != PlayerCharacterRig.InspectionView.Off) yield return Tap(keyboard.f6Key);
            Assert.IsFalse(body.InspectionCamera.enabled, "Off disables the inspection camera");
            Assert.AreEqual(camPos, Cam.transform.localPosition, "player camera moved");
            Assert.AreEqual(camRot, Cam.transform.localRotation, "player camera rotated");
            Assert.AreEqual(fov, Cam.fieldOfView, "player camera FOV changed");
            Assert.AreEqual(rect, Cam.rect, "player camera viewport changed");
            var r = body.inspectionViewport;
            Assert.Less(r.width * r.height, 0.25f, "inspection view must be an inset, not a full third-person view");
            Assert.IsTrue(Cam.enabled, "first-person camera stays the gameplay camera");
        }

        [UnityTest]
        public IEnumerator QA_CHA_12_Directional_Diagonals_AndBackDiagonals()
        {
            yield return Load();
            var k = UnityEngine.InputSystem.Key.W; var d = UnityEngine.InputSystem.Key.D; var s = UnityEngine.InputSystem.Key.S; var a = UnityEngine.InputSystem.Key.A;
            PressKeys(k, d); yield return Frames(30);
            float fr = Drv.LegYaw; bool frRev = Drv.Reversed;
            PressKeys(); yield return Frames(30);
            PressKeys(k, a); yield return Frames(30);
            float fl = Drv.LegYaw;
            PressKeys(); yield return Frames(30);
            PressKeys(s, d); yield return Frames(30);
            float br = Drv.LegYaw; bool brRev = Drv.Reversed; float brRate = Anim.GetFloat(CharacterLocomotionAnimator.PlayRateId);
            PressKeys(); yield return Frames(30);
            QA_CHA_Util.Metric($"legYaw W+D={fr:F1} W+A={fl:F1} S+D={br:F1} (reversed={brRev}, rate={brRate:F2})");
            Assert.AreEqual(45f, fr, 10f, "W+D legs toward travel");
            Assert.IsFalse(frRev);
            Assert.AreEqual(-45f, fl, 10f, "W+A legs toward travel");
            Assert.IsTrue(brRev, "S+D plays reversed");
            Assert.AreEqual(-45f, br, 10f, "S+D legs aligned with the back-diagonal (reversed gait)");
            Assert.Less(brRate, 0f);
            Assert.AreEqual("Locomotion", Drv.StateName);
        }

        /// <summary>Feet: idle ground contact (mesh) and planted-foot slip while moving (bones).</summary>
        [UnityTest]
        public IEnumerator QA_CHA_13_GroundContact_AndFootSlip_ForwardBackwardStrafe()
        {
            yield return Load();
            float ground = motor.transform.position.y;
            var mesh = new UnityEngine.Mesh();
            float lowest = float.MaxValue;
            foreach (var r in Drv.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (r.gameObject.activeInHierarchy && r.sharedMesh != null)
                    foreach (var v in QA_CHA_Util.Baked(r, mesh)) lowest = Mathf.Min(lowest, v.y);
            Object.Destroy(mesh);
            float idleGap = lowest - ground;
            QA_CHA_Util.Metric($"idle_lowest_vertex_above_ground_m={QA_CHA_Util.F(idleGap)}");

            var results = new List<string>();
            var fails = new List<string>();
            if (Mathf.Abs(idleGap) > 0.03f) fails.Add($"idle feet {idleGap:F3} m from the ground (limit ±0.03)");
            foreach (var key in new[] { keyboard.wKey, keyboard.sKey, keyboard.dKey })
            {
                yield return SettleAt(LaneStation);
                if (key == keyboard.sKey) motor.Teleport(lab.stations[LaneStation].position + new Vector3(0, 0, 12f), 0f);
                yield return Frames(10);
                Press(key);
                yield return Frames(20); // reach steady speed and leg turn
                var lf = Anim.GetBoneTransform(HumanBodyBones.LeftToes) ?? Anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                var rf = Anim.GetBoneTransform(HumanBodyBones.RightToes) ?? Anim.GetBoneTransform(HumanBodyBones.RightFoot);
                var posL = new List<Vector3>(); var posR = new List<Vector3>();
                for (int f = 0; f < 60; f++) { yield return null; posL.Add(lf.position); posR.Add(rf.position); }
                Release(key);
                yield return Frames(20);
                float speed = motor.EffectiveMoveSpeed;
                float slip = PlantedSlip(posL, posR, out int planted, out float minY, out float minSpeed);
                float ratio = SlowQuarterMedian / speed;
                results.Add($"{key.name}: stance_slip(slowest-quarter median)={SlowQuarterMedian:F2} m/s low_point_speed={slip:F2} m/s ({ratio * 100f:F0}% of {speed:F1}) planted_frames={planted} toe_min_y={minY - ground:F3} min_foot_speed={minSpeed:F2} bone={lf.name}");
                if (ratio > 0.25f) fails.Add($"{key.name}: planted foot slides {SlowQuarterMedian:F2} m/s = {ratio * 100f:F0}% of ground speed (limit 25%)");
            }
            foreach (var r in results) QA_CHA_Util.Metric("foot " + r);
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        /// <summary>Median horizontal world speed of whichever toe is the lower one, on frames where it is within 3 cm of its lowest point.</summary>
        static float SlowQuarterMedian;
        static float PlantedSlip(List<Vector3> l, List<Vector3> r, out int planted, out float minY, out float minSpeed)
        {
            float minL = l.Min(p => p.y), minR = r.Min(p => p.y);
            minY = Mathf.Min(minL, minR);
            var speeds = new List<float>(); planted = 0; minSpeed = float.MaxValue;
            var sl = new List<float>(); var sr = new List<float>();
            for (int i = 1; i < l.Count; i++)
            {
                var dl = l[i] - l[i - 1]; dl.y = 0f; var dr = r[i] - r[i - 1]; dr.y = 0f;
                sl.Add(dl.magnitude / Dt); sr.Add(dr.magnitude / Dt);
                minSpeed = Mathf.Min(minSpeed, dl.magnitude / Dt, dr.magnitude / Dt);
            }
            // Stance estimate independent of height: each foot's slowest quarter of frames (a planted foot is the slowest phase).
            var slow = sl.OrderBy(x => x).Take(sl.Count / 4).Concat(sr.OrderBy(x => x).Take(sr.Count / 4)).OrderBy(x => x).ToList();
            SlowQuarterMedian = slow[slow.Count / 2];
            for (int i = 1; i < l.Count; i++)
            {
                bool left = l[i].y <= r[i].y;
                var a = left ? l : r; float m = left ? minL : minR;
                bool wasSameFoot = (l[i - 1].y <= r[i - 1].y) == left;
                if (!wasSameFoot || a[i].y > m + 0.03f || a[i - 1].y > m + 0.03f) continue;
                var dlt = a[i] - a[i - 1]; dlt.y = 0f;
                speeds.Add(dlt.magnitude / Dt);
                planted++;
            }
            if (planted == 0) return float.NaN;
            speeds.Sort();
            return speeds[speeds.Count / 2];
        }

        [UnityTest]
        public IEnumerator QA_CHA_14_Course_StairsNoFallPose_LedgeWalkOff_FallLandStand()
        {
            yield return Load();
            // Stairs up (0.25 m risers): must not show a jump or fall.
            motor.Teleport(new Vector3(44f, 0f, -20f), 0f);
            yield return Frames(10);
            var states = new List<string>();
            float y0 = Y;
            Press(keyboard.wKey);
            for (int f = 0; f < 70; f++) { yield return null; Track(states); }
            Release(keyboard.wKey);
            yield return Frames(20);
            QA_CHA_Util.Metric($"stairs_up rise={QA_CHA_Util.F(Y - y0)} states={string.Join(">", states)}");
            Assert.Greater(Y - y0, 0.7f, "did not climb to the ledge");
            CollectionAssert.DoesNotContain(states, "Fall", "stairs up showed a fall");
            CollectionAssert.DoesNotContain(states, "JumpRise", "stairs up showed a jump");

            // Stairs down (record only: brief fall pose on 0.25 m step-downs is reported, not failed).
            motor.Teleport(new Vector3(44f, 1f, -10f), 180f);
            yield return Frames(10);
            states.Clear();
            Press(keyboard.wKey);
            for (int f = 0; f < 70; f++) { yield return null; Track(states); }
            Release(keyboard.wKey);
            yield return Frames(20);
            QA_CHA_Util.Metric($"stairs_down states={string.Join(">", states)}");

            // Ledge walk-off: Fall (no JumpRise) > Land > Locomotion, then standing.
            yield return SettleAt(LedgeStation);
            states.Clear();
            Press(keyboard.wKey);
            int guard = 0;
            float yStart = Y, yMin = Y; bool sawAir = false;
            while (guard++ < 120) { yield return null; Track(states); if (!motor.IsGrounded) { sawAir = true; break; } }
            for (int f = 0; f < 40; f++) { yield return null; Track(states); yMin = Mathf.Min(yMin, Y); }
            Release(keyboard.wKey);
            for (int f = 0; f < 90; f++) { yield return null; Track(states); yMin = Mathf.Min(yMin, Y); if (!motor.IsGrounded) sawAir = true; }
            QA_CHA_Util.Metric($"ledge_walkoff frames_walked={guard} airborne_seen={sawAir} y_start={QA_CHA_Util.F(yStart)} y_min={QA_CHA_Util.F(yMin)} z={QA_CHA_Util.F(motor.transform.position.z)} states={string.Join(">", states)} land_impact={QA_CHA_Util.F(Anim.GetFloat(CharacterLocomotionAnimator.LandImpactId))}");
            CollectionAssert.DoesNotContain(states, "JumpRise", "walking off shows a jump takeoff");
            var tail = states.SkipWhile(s => s == "Locomotion").ToArray();
            CollectionAssert.AreEqual(new[] { "Fall", "Land", "Locomotion" }, tail, "walk-off sequence");
            Assert.IsTrue(motor.IsGrounded);
        }

        void Track(List<string> states)
        {
            var s = Drv.StateName;
            if (states.Count == 0 || states[states.Count - 1] != s) states.Add(s);
        }

        [UnityTest]
        public IEnumerator QA_CHA_15_Lab_F9_F10_R_WorkWithBody_AndBodyFollows()
        {
            yield return Load();
            bool exp0 = lab.ExperimentalActive;
            yield return Tap(keyboard.f9Key);
            Assert.AreNotEqual(exp0, lab.ExperimentalActive, "F9 toggles profile");
            Press(keyboard.spaceKey); yield return null; Release(keyboard.spaceKey);
            var st = new List<string>();
            for (int f = 0; f < 90; f++) { yield return null; Track(st); }
            QA_CHA_Util.Metric($"jump_after_F9 profile={(lab.ExperimentalActive ? "Experimental" : "Baseline")} states={string.Join(">", st)}");
            CollectionAssert.AreEqual(new[] { "JumpRise", "Fall", "Land", "Locomotion" }, st.SkipWhile(s => s == "Locomotion").ToArray(), "jump states under the other profile");
            yield return Tap(keyboard.f9Key);
            Assert.AreEqual(exp0, lab.ExperimentalActive);

            int tp = Drv.Teleports;
            int station = lab.StationIndex;
            yield return Tap(keyboard.f10Key);
            yield return Frames(10);
            Assert.AreNotEqual(station, lab.StationIndex, "F10 changes station");
            Assert.AreEqual("Locomotion", Drv.StateName, "standing after station change");
            Assert.Less((Drv.transform.position - motor.transform.position).magnitude, 1f, "body follows the player to the station");

            Press(keyboard.wKey); yield return Frames(20); Release(keyboard.wKey); yield return null;
            yield return Tap(keyboard.rKey);
            yield return Frames(10);
            Assert.AreEqual("Locomotion", Drv.StateName, "R reset leaves the body standing");
            Assert.Less(Anim.GetFloat(CharacterLocomotionAnimator.SpeedId), 0.1f);
            Assert.Less((Drv.transform.position - motor.transform.position).magnitude, 1f, "body follows the reset");
            QA_CHA_Util.Metric($"teleports_seen={Drv.Teleports - tp}");
        }

        /// <summary>First person: no body geometry inside the near plane, nothing in the centre of view, body visible looking down.</summary>
        [UnityTest]
        public IEnumerator QA_CHA_16_FirstPerson_NoClipping_NoObstruction_BodyVisibleLookingDown()
        {
            yield return Load();
            var mesh = new UnityEngine.Mesh();
            var fails = new List<string>();
            var lines = new List<string>();

            IEnumerator Sample(string label, float pitch)
            {
                rig.AddPitch(-rig.Pitch + pitch);
                yield return null;
                float minDist = float.MaxValue; int inView = 0, centre = 0, nearCut = 0;
                foreach (var r in Drv.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (!r.gameObject.activeInHierarchy || r.forceRenderingOff || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly || r.sharedMesh == null) continue;
                    foreach (var v in QA_CHA_Util.Baked(r, mesh))
                    {
                        var vp = Cam.WorldToViewportPoint(v);
                        bool inside = vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f && vp.z > 0f;
                        if (!inside) continue;
                        minDist = Mathf.Min(minDist, vp.z);
                        if (vp.z < Cam.nearClipPlane) { nearCut++; continue; }
                        inView++;
                        if (vp.x > 0.3f && vp.x < 0.7f && vp.y > 0.3f && vp.y < 0.7f) centre++;
                    }
                }
                lines.Add($"{label} pitch={rig.Pitch:F0} in_view={inView} centre={centre} near_cut={nearCut} min_depth={(minDist == float.MaxValue ? -1f : minDist):F3} near={Cam.nearClipPlane:F3}");
                if (nearCut > 0) fails.Add($"{label}: {nearCut} body vertices inside the near plane (clipping)");
                if (pitch >= 0f && centre > 0) fails.Add($"{label}: {centre} body vertices in the centre of a level view (obstruction)");
                if (pitch <= -60f && inView == 0) fails.Add($"{label}: body not visible looking down");
            }

            yield return Sample("idle_level", 0f);
            yield return Sample("idle_down", -70f);
            Press(keyboard.wKey); yield return Frames(30);
            yield return Sample("run_level", 0f);
            yield return Sample("run_down", -70f);
            Release(keyboard.wKey); yield return Frames(20);
            Press(keyboard.sKey); yield return Frames(30);
            yield return Sample("back_down", -70f);
            Release(keyboard.sKey); yield return Frames(20);
            Press(keyboard.dKey); yield return Frames(30);
            yield return Sample("strafe_level", 0f);
            yield return Sample("strafe_down", -70f);
            Release(keyboard.dKey); yield return Frames(20);
            rig.AddPitch(-rig.Pitch);
            Press(keyboard.spaceKey); yield return null; Release(keyboard.spaceKey);
            yield return Frames(14);
            yield return Sample("jump_apex_level", 0f);
            yield return Frames(20);
            yield return Sample("landing_down", -70f);
            rig.AddPitch(-rig.Pitch);
            Object.Destroy(mesh);
            foreach (var l in lines) QA_CHA_Util.Metric("fp " + l);
            Assert.IsEmpty(fails, string.Join("; ", fails));
        }

        [UnityTest]
        public IEnumerator QA_CHA_17_Height_Independent_Measure()
        {
            yield return Load();
            var cc = motor.GetComponent<CharacterController>();
            float ground = motor.transform.position.y;
            var mesh = new UnityEngine.Mesh();
            float top = float.MinValue;
            body.Presenter.SetFullBodyVisible(true);
            foreach (var r in body.Presenter.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null || !r.gameObject.activeInHierarchy) continue;
                if (r.forceRenderingOff) continue; // headless first-person renderers; the full-head copies are counted
                foreach (var v in QA_CHA_Util.Baked(r, mesh)) top = Mathf.Max(top, v.y);
            }
            body.Presenter.SetFullBodyVisible(false);
            Object.Destroy(mesh);
            float skull = CharacterScale.SkullTop(Anim, motor.transform);
            QA_CHA_Util.Metric($"capsule_height={QA_CHA_Util.F(cc.height)} skull_top={QA_CHA_Util.F(skull)} mesh_top_incl_hair={QA_CHA_Util.F(top - ground)} eye_y={QA_CHA_Util.F(Cam.transform.position.y - ground)} outfit=CV{body.OutfitId:00} hair={body.Hair}");
            // Rev 2 (HCD decision 2026-10-29, supersedes 1.8 m): body 2.0 m skull top; capsule and camera stay at production values.
            Assert.AreEqual(1.8f, cc.height, 1e-3f, "capsule must stay at the production 1.8 m");
            Assert.AreEqual(1.65f, Cam.transform.position.y - ground, 0.01f, "eye height must stay at the production 1.65 m");
            Assert.AreEqual(2.00f, skull, 0.02f, "skull top (HCD: 2.0 m)");
            Assert.AreEqual(2.00f, top - ground, 0.10f, "visible top (hair included) within 10 cm of 2.0");
        }

        /// <summary>Review images of the first-person view at the 2.0 m body (HCD judges framing). Writes PNGs to DD_QA_CAPTURE_DIR.</summary>
        [UnityTest]
        public IEnumerator QA_CHA_19_FirstPerson_Framing_Captures()
        {
            yield return Load();
            string dir = System.Environment.GetEnvironmentVariable("DD_QA_CAPTURE_DIR");
            if (string.IsNullOrEmpty(dir)) dir = System.IO.Path.Combine(Application.temporaryCachePath, "qa_captures");
            System.IO.Directory.CreateDirectory(dir);
            var rt = new RenderTexture(960, 540, 24);
            var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
            void Shot(string name)
            {
                var prev = Cam.targetTexture;
                Cam.targetTexture = rt;
                Cam.Render();
                Cam.targetTexture = prev;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"QA_FP2m_{name}.png"), tex.EncodeToPNG());
            }
            rig.AddPitch(-rig.Pitch); yield return null; Shot("Idle_Level");
            rig.AddPitch(-rig.Pitch - 45f); yield return null; Shot("Idle_Down45");
            rig.AddPitch(-rig.Pitch - 80f); yield return null; Shot("Idle_Down80");
            Press(keyboard.wKey); yield return Frames(30);
            rig.AddPitch(-rig.Pitch - 45f); yield return null; Shot("Run_Down45");
            rig.AddPitch(-rig.Pitch); yield return null; Shot("Run_Level");
            Release(keyboard.wKey); yield return Frames(20);
            Press(keyboard.sKey); yield return Frames(30);
            rig.AddPitch(-rig.Pitch - 60f); yield return null; Shot("Back_Down60");
            Release(keyboard.sKey); yield return Frames(20);
            rig.AddPitch(-rig.Pitch);
            Object.Destroy(rt); Object.Destroy(tex);
            QA_CHA_Util.Metric("fp captures written to " + dir);
        }

        /// <summary>P1 turning: turning in place should not drag the planted feet around the camera.</summary>
        [UnityTest]
        public IEnumerator QA_CHA_18_P1_TurnInPlace_FeetDoNotSkate()
        {
            yield return Load();
            var lf = Anim.GetBoneTransform(HumanBodyBones.LeftFoot);
            var l0 = lf.position;
            float yaw0 = motor.Yaw;
            for (int f = 0; f < 30; f++) { Set(mouse.delta, new Vector2(40f, 0f)); yield return null; }
            Set(mouse.delta, Vector2.zero);
            yield return null;
            var d = lf.position - l0; d.y = 0f;
            float turned = Mathf.Abs(Mathf.DeltaAngle(yaw0, motor.Yaw));
            QA_CHA_Util.Metric($"turn_in_place yaw={turned:F0}deg left_foot_moved={QA_CHA_Util.F(d.magnitude)} m legYaw={Drv.LegYaw:F1} state={Drv.StateName}");
            // Rev 2 observation: once the view is still, the body should come back under the view (realign) within about 1 s.
            float offsetAfterTurn = Drv.BodyYawOffset;
            bool stepped = false;
            for (int f = 0; f < 90; f++) { yield return null; stepped |= Drv.SteppingInPlace; }
            var bodyFwd = Drv.transform.forward; bodyFwd.y = 0;
            var viewFwd = motor.transform.forward; viewFwd.y = 0;
            float residual = Vector3.Angle(bodyFwd, viewFwd);
            QA_CHA_Util.Metric($"turn_in_place body_yaw_offset_after_turn={offsetAfterTurn:F0} stepping_seen={stepped} residual_body_vs_view_after_1.5s={residual:F1}deg");
            Assert.Greater(turned, 30f, "test precondition: the player turned");
            Assert.Less(residual, 10f, "body did not realign under the view after the turn");
            Assert.Less(d.magnitude, 0.10f, "planted foot skated while turning in place (no turn animation)");
        }
    }

    /// <summary>Gallery (developer tool): seven at consistent scale with CV labels; motions; views; rotation; head swap keeps outfit.</summary>
    [Category("QA_CharacterAnimation")]
    public class QA_CHA_GalleryTests : MovementLabFixture
    {
        [UnityTest]
        public IEnumerator QA_CHA_20_Gallery_SevenLabelled_SameHeight_Motions_Views_Rotation_HeadSwap()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(QA_CHA_Util.GalleryPath, new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return Frames(5);
            var g = Object.FindFirstObjectByType<CharacterGalleryController>();
            Assert.IsNotNull(g);
            Assert.AreEqual(7, g.characters.Length, "seven characters");
            CollectionAssert.AreEquivalent(QA_CHA_Util.Approved, g.characters.Select(c => c.preset.id).ToArray(), "approved only");
            var labels = Object.FindObjectsByType<TextMesh>(FindObjectsSortMode.None).Select(t => t.text).ToArray();
            foreach (int id in QA_CHA_Util.Approved) CollectionAssert.Contains(labels, $"CV{id:00}", "CV label");
            RuntimeAnimatorController shared = null;
            // The test runner does not render the gallery cameras, so CullUpdateTransforms would freeze unseen characters in bind pose.
            foreach (var c in g.characters) c.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
            yield return Frames(5);
            var heights = new List<float>();
            var meshH = new List<float>();
            var scratch = new UnityEngine.Mesh();
            foreach (var c in g.characters)
            {
                var anim = c.GetComponentInChildren<Animator>();
                if (shared == null) shared = anim.runtimeAnimatorController;
                Assert.AreSame(shared, anim.runtimeAnimatorController, "shared controller");
                heights.Add(CharacterScale.SkullTop(anim, c.transform));
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (var r in c.GetComponentsInChildren<SkinnedMeshRenderer>())
                    if (r.gameObject.activeInHierarchy && r.sharedMesh != null)
                        foreach (var v in QA_CHA_Util.Baked(r, scratch)) { lo = Mathf.Min(lo, v.y); hi = Mathf.Max(hi, v.y); }
                meshH.Add(CharacterScale.SkullTop(anim, c.transform) + c.transform.position.y - lo);
                QA_CHA_Util.Metric($"gallery CV{c.preset.id:00} root_y={QA_CHA_Util.F(c.transform.position.y)} model_scale={QA_CHA_Util.F(anim.transform.localScale.x)} lowest_vertex_y={QA_CHA_Util.F(lo)} mesh_top_y={QA_CHA_Util.F(hi)} state={c.GetComponent<CharacterLocomotionAnimator>().StateName}");
            }
            Object.Destroy(scratch);
            QA_CHA_Util.Metric("gallery skull tops (above root) " + string.Join(",", heights.Select(QA_CHA_Util.F)) + " | skull above lowest vertex " + string.Join(",", meshH.Select(QA_CHA_Util.F)));
            var gfails = new List<string>();
            foreach (var h in heights) if (Mathf.Abs(h - 2.00f) > 0.01f) { gfails.Add($"display skull height {h:F3} m, expected 2.00 ±0.01 (HCD 2026-10-29)"); break; }
            if (heights.Max() - heights.Min() > 0.01f) gfails.Add("heights differ between outfits");

            var drv = g.characters[0].GetComponent<CharacterLocomotionAnimator>();
            var seen = new Dictionary<CharacterGalleryController.Motion, string>();
            foreach (var m in new[] { CharacterGalleryController.Motion.Idle, CharacterGalleryController.Motion.Walk, CharacterGalleryController.Motion.Jog,
                CharacterGalleryController.Motion.Jump, CharacterGalleryController.Motion.Fall })
            {
                g.SetMotion(m);
                var st = new List<string>(); float maxSpeed = 0f;
                for (int f = 0; f < 200; f++)
                {
                    yield return null;
                    var s = drv.StateName;
                    if (st.Count == 0 || st[st.Count - 1] != s) st.Add(s);
                    maxSpeed = Mathf.Max(maxSpeed, drv.animator.GetFloat(CharacterLocomotionAnimator.SpeedId));
                }
                seen[m] = string.Join(">", st) + $" maxSpeed={maxSpeed:F2}";
            }
            foreach (var kv in seen) QA_CHA_Util.Metric($"gallery {kv.Key}: {kv.Value}");
            StringAssert.StartsWith("Locomotion maxSpeed=0.00", seen[CharacterGalleryController.Motion.Idle]);
            StringAssert.Contains("JumpRise>Fall>Land>Locomotion", seen[CharacterGalleryController.Motion.Jump]);
            StringAssert.Contains("Fall>Land>Locomotion", seen[CharacterGalleryController.Motion.Fall]);

            for (int v = 0; v < 5; v++)
            {
                g.SetView(v);
                yield return null;
                Assert.AreEqual(v == 0, g.frontCamera.enabled); Assert.AreEqual(v == 1, g.threeQuarterCamera.enabled); Assert.AreEqual(v >= 2, g.inspectCamera.enabled);
            }
            var t = g.characters[g.Selected].transform; var r0 = t.rotation;
            Press(keyboard.eKey); yield return Frames(20); Release(keyboard.eKey); yield return null;
            Assert.Greater(Quaternion.Angle(r0, t.rotation), 10f, "E rotates the selected character");

            var c0 = g.characters[g.Selected];
            var slots = QA_CHA_Util.WornSlots(c0);
            g.Edit(p => { p.skin = SkinTone.Deep; p.hair = HairStyle.Curly; p.hairColor = HairColor.Ash; });
            yield return null;
            Assert.AreEqual((SkinTone.Deep, HairStyle.Curly, HairColor.Ash), c0.Head, "gallery head swap");
            Assert.IsTrue(slots.SetEquals(QA_CHA_Util.WornSlots(c0)), "gallery head swap kept the outfit");
#if UNITY_EDITOR
            var inBuild = EditorBuildSettings.scenes.Select(s => s.path).ToArray();
            CollectionAssert.DoesNotContain(inBuild, QA_CHA_Util.GalleryPath, "gallery must stay a developer tool (not in build)");
#endif
            Assert.IsEmpty(gfails, string.Join("; ", gfails));
        }
    }
}
