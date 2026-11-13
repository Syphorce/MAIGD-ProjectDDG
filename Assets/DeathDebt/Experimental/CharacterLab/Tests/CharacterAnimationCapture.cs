using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// Review evidence, not a pass/fail check (Explicit: never part of a normal run). Renders motion strips (several frames of one
    /// motion side by side in one PNG) from the gallery and from real input in the Movement Lab, into DD_CAPTURE_DIR.
    /// </summary>
    [Explicit, Category("CharacterAnimationCapture")]
    public class CharacterAnimationCapture : MovementLabFixture
    {
        const int W = 320, H = 400, StripFrames = 8;
        static string Dir => Environment.GetEnvironmentVariable("DD_CAPTURE_DIR") ?? Path.Combine(Application.temporaryCachePath, "captures");

        static Texture2D Grab(Camera cam, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 24);
            var old = cam.targetTexture;
            var oldRect = cam.rect;
            cam.targetTexture = rt;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.Render();
            cam.targetTexture = old;
            cam.rect = oldRect;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return tex;
        }

        static void Save(string name, List<Texture2D> frames)
        {
            Directory.CreateDirectory(Dir);
            int w = frames[0].width, h = frames[0].height;
            var sheet = new Texture2D(w * frames.Count, h, TextureFormat.RGB24, false);
            for (int i = 0; i < frames.Count; i++) sheet.SetPixels(i * w, 0, w, h, frames[i].GetPixels());
            sheet.Apply();
            File.WriteAllBytes(Path.Combine(Dir, name + ".png"), sheet.EncodeToPNG());
            foreach (var f in frames) UnityEngine.Object.Destroy(f);
            UnityEngine.Object.Destroy(sheet);
        }

        /// <summary>Takes StripFrames frames every <paramref name="every"/> frames.</summary>
        static IEnumerator Strip(Camera cam, string name, int every, int w = W, int h = H)
        {
            var frames = new List<Texture2D>();
            for (int i = 0; i < StripFrames; i++)
            {
                frames.Add(Grab(cam, w, h));
                yield return Frames(every);
            }
            Save(name, frames);
        }

        [UnityTest]
        public IEnumerator Gallery_MotionStrips()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterVariationGallery.unity", new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return Frames(10);
            var g = UnityEngine.Object.FindFirstObjectByType<CharacterGalleryController>();
            var cam = g.inspectCamera;

            // Overview of all seven, idle and running.
            g.SetMotion(CharacterGalleryController.Motion.Idle);
            yield return Frames(30);
            Save("Gallery_All7_Idle_Front", new List<Texture2D> { Grab(g.frontCamera, 1600, 520) });
            g.SetMotion(CharacterGalleryController.Motion.Run);
            yield return Frames(40);
            Save("Gallery_All7_Run_Front", new List<Texture2D> { Grab(g.frontCamera, 1600, 520) });
            Save("Gallery_All7_Run_ThreeQuarter", new List<Texture2D> { Grab(g.threeQuarterCamera, 1600, 700) });

            var motions = new[]
            {
                (CharacterGalleryController.Motion.Idle, 18), (CharacterGalleryController.Motion.Walk, 10),
                (CharacterGalleryController.Motion.Jog, 7), (CharacterGalleryController.Motion.Run, 3),
                (CharacterGalleryController.Motion.Backward, 7), (CharacterGalleryController.Motion.Strafe, 7),
                (CharacterGalleryController.Motion.Jump, 6), (CharacterGalleryController.Motion.Fall, 8),
            };
            foreach (int pick in new[] { 0, 6 }) // CV04 (representative) and CV19 (asymmetric footwear)
            {
                g.Select(pick);
                string id = $"CV{g.characters[pick].preset.id:00}";
                foreach (var (m, every) in motions)
                {
                    g.SetMotion(m);
                    yield return Frames(m == CharacterGalleryController.Motion.Jump ? 52 : m == CharacterGalleryController.Motion.Fall ? 92 : 30);
                    g.SetView(4); // side close-up
                    yield return Strip(cam, $"{id}_{m}_Side", every);
                }
                g.SetMotion(CharacterGalleryController.Motion.Jog);
                yield return Frames(30);
                g.SetView(3);
                yield return Strip(cam, $"{id}_Jog_ThreeQuarter", 7);
                g.SetView(2);
                yield return Strip(cam, $"{id}_Jog_Front", 7);
            }

            // Every approved outfit, side view mid-jog, for garment deformation.
            g.SetMotion(CharacterGalleryController.Motion.Jog);
            yield return Frames(30);
            g.SetView(4);
            var all = new List<Texture2D>();
            for (int i = 0; i < g.characters.Length; i++)
            {
                g.Select(i);
                yield return null;
                all.Add(Grab(cam, W, H));
            }
            Save("All7_Jog_Side", all);

            // Hair and skin swap on one outfit (CV09), front close-up.
            g.Select(3);
            g.SetMotion(CharacterGalleryController.Motion.Idle);
            g.SetView(2);
            var heads = new List<Texture2D>();
            for (int i = 0; i < 7; i++)
            {
                if (i > 0) g.Edit(p => { p.hair = (HairStyle)i; p.skin = (SkinTone)(i % 5); p.hairColor = (HairColor)(i % 3); });
                yield return Frames(3);
                heads.Add(Grab(cam, W, H));
            }
            Save("CV09_HeadSwaps_Front", heads);
        }

        /// <summary>First-person look-down sheet: rows = body back offset, columns = idle/run/backpedal × pitch (−45/−70/−85).</summary>
        [UnityTest]
        public IEnumerator FirstPerson_LookDown_Sweep()
        {
            yield return LoadLab();
            var bodyRig = UnityEngine.Object.FindFirstObjectByType<PlayerCharacterRig>();
            var fp = Camera.main;
            float[] offsets = { 0.10f, 0.18f, 0.28f };
            float[] pitches = { -45f, -70f, -85f };
            var keys = new[] { (UnityEngine.InputSystem.Controls.KeyControl)null, keyboard.wKey, keyboard.sKey };
            const int w = 240, h = 160;
            var sheet = new Texture2D(w * keys.Length * pitches.Length, h * offsets.Length, TextureFormat.RGB24, false);
            for (int o = 0; o < offsets.Length; o++)
            {
                bodyRig.firstPersonBackOffset = offsets[o];
                bodyRig.firstPersonNeckClearance = 0f; // the neck is hidden with the chest
                bodyRig.Wear(bodyRig.OutfitId);
                for (int k = 0; k < keys.Length; k++)
                    for (int p = 0; p < pitches.Length; p++)
                    {
                        yield return SettleAt(LaneStation);
                        if (keys[k] == keyboard.sKey) motor.Teleport(lab.stations[LaneStation].position + new Vector3(0, 0, 12f), 0f);
                        rig.ResetPitch();
                        rig.AddPitch(pitches[p]);
                        if (keys[k] != null) Press(keys[k]);
                        yield return Frames(18);
                        var t = Grab(fp, w, h);
                        sheet.SetPixels((k * pitches.Length + p) * w, (offsets.Length - 1 - o) * h, w, h, t.GetPixels());
                        UnityEngine.Object.Destroy(t);
                        if (keys[k] != null) Release(keys[k]);
                        yield return Frames(15);
                    }
            }
            sheet.Apply();
            Save("FP_LookDown_Sweep_offsets_010_018_028", new List<Texture2D> { sheet });
        }

        /// <summary>Arm offset candidates while running forward (one strip each, named by index).</summary>
        [UnityTest]
        public IEnumerator FirstPerson_Arms_OffsetSweep()
        {
            yield return LoadLab();
            var bodyRig = UnityEngine.Object.FindFirstObjectByType<PlayerCharacterRig>();
            var fp = Camera.main;
            var offsets = new[] { new Vector3(0.08f, 0.2f, 0.85f), new Vector3(0.08f, 0.1f, 0.85f), new Vector3(0.08f, 0.3f, 0.75f), new Vector3(0.12f, 0.2f, 0.95f) };
            for (int i = 0; i < offsets.Length; i++)
            {
                bodyRig.Presenter.armOffset = offsets[i];
                yield return SettleAt(LaneStation);
                Press(keyboard.wKey);
                yield return Frames(15);
                if (i == 0)
                {
                    // Where the real (hidden) hands and elbows are relative to the camera while running.
                    var anim = bodyRig.Driver.animator;
                    Vector3 hMin = Vector3.one * 9f, hMax = -Vector3.one * 9f, eMin = hMin, eMax = hMax;
                    for (int f = 0; f < 40; f++)
                    {
                        yield return null;
                        foreach (var (hand, elbow) in new[] { (HumanBodyBones.RightHand, HumanBodyBones.RightLowerArm) })
                        {
                            var h = fp.transform.InverseTransformPoint(anim.GetBoneTransform(hand).position);
                            var e = fp.transform.InverseTransformPoint(anim.GetBoneTransform(elbow).position);
                            hMin = Vector3.Min(hMin, h); hMax = Vector3.Max(hMax, h); eMin = Vector3.Min(eMin, e); eMax = Vector3.Max(eMax, e);
                        }
                    }
                    Directory.CreateDirectory(Dir);
                    File.WriteAllText(Path.Combine(Dir, "arms_probe.txt"),
                        $"camera-space right hand min {hMin:F2} max {hMax:F2}; forearm root min {eMin:F2} max {eMax:F2}");
                }
                yield return Strip(fp, $"Lab_FirstPerson_ArmsSweep_{i}", 3, 480, 270);
                Release(keyboard.wKey);
                yield return Frames(15);
            }
        }

        /// <summary>First-person arms while moving: level view running, backpedal and strafe, then stopping (arms leave the view).</summary>
        [UnityTest]
        public IEnumerator FirstPerson_Arms_Strips()
        {
            yield return LoadLab();
            var fp = Camera.main;
            foreach (var (key, name) in new[] { (keyboard.wKey, "Run"), (keyboard.sKey, "Backpedal"), (keyboard.dKey, "StrafeRight") })
            {
                yield return SettleAt(LaneStation);
                if (key == keyboard.sKey) motor.Teleport(lab.stations[LaneStation].position + new Vector3(0, 0, 12f), 0f);
                yield return Frames(5);
                Press(key);
                yield return Frames(15);
                yield return Strip(fp, "Lab_FirstPerson_Arms_" + name, 3, 480, 270);
                Release(key);
                yield return Frames(20);
            }
            yield return SettleAt(LaneStation);
            Press(keyboard.wKey);
            yield return Frames(30);
            Release(keyboard.wKey);
            yield return Strip(fp, "Lab_FirstPerson_Arms_Stopping", 3, 480, 270);
        }

        [UnityTest]
        public IEnumerator MovementLab_RealInput_Strips()
        {
            yield return LoadLab();
            var bodyRig = UnityEngine.Object.FindFirstObjectByType<PlayerCharacterRig>();
            yield return SettleAt(LaneStation);
            yield return Frames(20);
            var pip = bodyRig.InspectionCamera;
            var fp = Camera.main;

            Save("Lab_FirstPerson_Level_Idle", new List<Texture2D> { Grab(fp, 960, 540) });
            rig.AddPitch(-70f); // look down at the body
            yield return Frames(5);
            Save("Lab_FirstPerson_LookDown_Idle", new List<Texture2D> { Grab(fp, 960, 540) });
            Press(keyboard.wKey);
            yield return Frames(15);
            Save("Lab_FirstPerson_LookDown_Run", new List<Texture2D> { Grab(fp, 960, 540) });
            Release(keyboard.wKey);
            rig.ResetPitch();
            yield return Frames(20);

            // Stairs: the lane leads forward up the staircase to the 1 m ledge.
            bodyRig.SetView(PlayerCharacterRig.InspectionView.Side);
            yield return SettleAt(LaneStation);
            Press(keyboard.wKey);
            yield return Strip(pip, "Lab_CV04_Stairs_Side", 12);
            Release(keyboard.wKey);
            yield return Frames(20);

            yield return SettleAt(LaneStation);
            Press(keyboard.wKey);
            yield return Frames(10);
            yield return Strip(pip, "Lab_CV04_Run_Side", 3);
            Press(keyboard.spaceKey); // running jump: W stays held (fixture events carry the whole device state)
            yield return null;
            Release(keyboard.spaceKey);
            yield return Strip(pip, "Lab_CV04_RunningJump_Side", 5);
            Release(keyboard.wKey);
            yield return Frames(30);

            bodyRig.SetView(PlayerCharacterRig.InspectionView.RearThreeQuarter);
            Press(keyboard.dKey);
            yield return Frames(15);
            yield return Strip(pip, "Lab_CV04_StrafeRight_Rear", 4);
            Release(keyboard.dKey);
            yield return Frames(20);
            Press(keyboard.sKey);
            yield return Frames(15);
            yield return Strip(pip, "Lab_CV04_Backward_Rear", 4);
            Release(keyboard.sKey);
            yield return Frames(20);

            // Off the ledge station: walk off and land.
            yield return SettleAt(LedgeStation);
            bodyRig.SetView(PlayerCharacterRig.InspectionView.Side);
            Press(keyboard.wKey);
            yield return Strip(pip, "Lab_CV04_LedgeStation_WalkOff_Side", 6);
            Release(keyboard.wKey);

            // Second approved outfit, same course.
            bodyRig.Wear(19);
            yield return SettleAt(LaneStation);
            yield return Frames(10);
            bodyRig.SetView(PlayerCharacterRig.InspectionView.Side);
            Press(keyboard.wKey);
            yield return Frames(10);
            yield return Strip(pip, "Lab_CV19_Run_Side", 3);
            Press(keyboard.spaceKey);
            yield return null;
            Release(keyboard.spaceKey);
            yield return Strip(pip, "Lab_CV19_RunningJump_Side", 5);
            Release(keyboard.wKey);
            yield return Frames(10);
            Save("Lab_CV19_FirstPerson_Level", new List<Texture2D> { Grab(fp, 960, 540) });
        }
    }
}
