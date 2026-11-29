using System;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-005 baseline preservation: course "B4" = the NPC-004 + Addendum 01 Level 02 exactly as it was (CP0 / NPC-004 CP4),
    /// built from byte-identical copies of the original module prefabs (Level02/Modules/*_NPC004.prefab). It is played ONLY by the
    /// "NPC-004 Baseline" launch (ART03 → this course, through the unchanged NPC-003/004 path code), so Stage 1 (course L02) can be
    /// redesigned and tuned without losing the experience the HCD reviewed. No generator: the copies are never regenerated, re-dressed
    /// or re-geometried by any builder.
    /// </summary>
    public static partial class Npc003Level02Builder
    {
        public const string B4ConfigPath = Root + "/NPC005_Npc004BaselineConfig.asset";
        public const string B4LevelAssetPath = Root + "/NPC005_B4_Npc004Baseline.asset";
        public const string B4RootName = "NPC005_Npc004Baseline";

        public static readonly CourseSpec B4Spec = new CourseSpec
        {
            courseId = "B4", configPath = B4ConfigPath, levelAssetPath = B4LevelAssetPath, rootName = B4RootName, hostName = "NPC005 Course B4 (NPC-004 baseline)",
            levelIdSeed = "NPC005-B4", levelDisplayName = "Level 2: Modular Survival", startPadFile = "L02_StartPad_NPC004",
            generators = new (string, Func<GameObject>)[]
            {
                ("L02_StartPad_NPC004", null), ("L02_M01_CannonLane_NPC004", null), ("L02_M02_SweeperHub_NPC004", null),
                ("L02_M03_PlatformGap_NPC004", null), ("L02_M04_TumbleRamp_NPC004", null), ("L02_M05_DoorGauntlet_NPC004", null),
            },
            sequenceFiles = new[] { "L02_M01_CannonLane_NPC004", "L02_M02_SweeperHub_NPC004", "L02_M03_PlatformGap_NPC004", "L02_M04_TumbleRamp_NPC004", "L02_M05_DoorGauntlet_NPC004" },
            sequenceSeconds = new[] { 20f, 24f, 26f, 26f, 24f },
            origin = new Vector3(430f, 0f, 0f),
            expectedHazardDistribution = "1/2/2/3/3",
            preserved = true,
        };

        [MenuItem("Death Debt/TNC-NPC-005/Baseline ▸ Rebuild NPC-004 Baseline Course In Scene")]
        static void RebuildB4Menu() => Debug.Log(RebuildCourse(B4Spec, true));
    }
}
