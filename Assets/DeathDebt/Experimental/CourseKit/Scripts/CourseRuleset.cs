using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>What happens to a carried sphere when its carrier falls out of bounds.</summary>
    public enum CarriedOnFall
    {
        /// <summary>The sphere went out of bounds with the player: the bonus is lost (literal reading of HCD Q4/Q5).</summary>
        LostWithPlayer,
        /// <summary>The sphere stays on the player's head and returns to the checkpoint (never forward).</summary>
        ReturnsWithPlayer
    }

    /// <summary>
    /// Game rules for a timed obstacle course, separate from the physical scene (GDD appendix MGPS-V1, Layer D).
    /// EVERY value here is PROVISIONAL (TEMP) until the HCD approves it after playtesting.
    /// </summary>
    [CreateAssetMenu(menuName = "Death Debt/Course Kit/Course Ruleset", fileName = "CourseRuleset")]
    public sealed class CourseRuleset : ScriptableObject
    {
        [Header("Race (HCD Q3) - TEMP values")]
        [Tooltip("Dwell 3 s in the start zone, countdown 5..0, then the race clock (300 s = 5:00).")]
        public CourseRaceRules race = CourseRaceRules.Default;

        [Header("Impact tiers (HCD Q2) - TEMP values")]
        [Tooltip("Speed thresholds apply to speed-rated sources (tumbling cubes). Damage is Health points out of the player's maximum (100).")]
        public ImpactTierRules impact = ImpactTierRules.Default;
        [Tooltip("Default Light-tier push speed in m/s when a piece does not set its own.")]
        public float lightPushSpeed = 5f;
        [Tooltip("How fast a Light push fades (1/s). Higher = shorter shove.")]
        public float lightPushDamping = 6f;

        [Header("Optional sphere objective (HCD Q4/Q5/Q8) - TEMP values")]
        [Tooltip("Level reward used for the bonus. 100 is a DEMO figure: the slice has no saved profile.")]
        public long levelPayout = 100;
        [Tooltip("Chest cash = level reward x this.")]
        public float bonusMultiplier = 2f;
        [Tooltip("True: the reward is shown only, never written to a profile or to the in-memory economy.")]
        public bool demoRewardOnly = true;
        public CarriedOnFall carriedSphereOnVoidFall = CarriedOnFall.LostWithPlayer;
        [Tooltip("When an official run starts, a sphere that is not being carried and is further than this from the start zone returns to its pedestal (m).")]
        public float sphereStartRadius = 7f;
        [Tooltip("PT-02: before the race (free roam or countdown) a sphere that goes out of bounds is returned to its pedestal instead of counting as a lost bonus. During the race it is still lost for that run (HCD Q4).")]
        public bool returnSphereBeforeRace = true;
        [Tooltip("PT-02: seconds an out-of-bounds sphere stays out before it reappears on its pedestal (before the race only). TEMP; safe 0-5.")]
        public float sphereReturnSeconds = 1.5f;

        [Header("Doors")]
        [Tooltip("Base seed for the fake-door pattern. The pattern used is recorded in the result and on the HUD.")]
        public int baseSeed = 20261115;
        [Tooltip("True: each official run uses baseSeed + run number. False: the same doors every run.")]
        public bool rerollDoorsEachOfficialRun = true;
        [Tooltip("PT-03: true = the door pattern sequence starts from a random point every play session, so the first run is not always the same maze. The seed used is still shown on the HUD and in the result. False = always start from Base Seed (reproducible).")]
        public bool randomDoorSeedEachSession = false;

        [Header("Safety")]
        [Tooltip("Anything below this height is treated as a fall even if no fall zone was touched.")]
        public float killPlaneY = -12f;
        [Tooltip("Station teleports restore Health (practice only).")]
        public bool practiceRestoresHealth = true;

        public decimal BonusMultiplierDecimal
        {
            get { return bonusMultiplier < 1f ? 1m : (decimal)bonusMultiplier; }
        }
    }
}
