using System;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    public enum ContestantArchetype { Daredevil, Cautious, Opportunist, Rookie, Veteran }

    /// <summary>A [min, max] range sampled once per contestant (seeded).</summary>
    [Serializable]
    public struct FloatRange
    {
        public float min, max;
        public FloatRange(float min, float max) { this.min = min; this.max = max; }
        public float Sample(System.Random rng) => ContestantLogic.Sample(rng, min, max);
        public override string ToString() => $"{min:0.##}–{max:0.##}";
    }

    /// <summary>
    /// TNC-NPC-001 NPC-R02: one behavioural archetype = a count plus parameter RANGES. Every contestant samples its own
    /// values inside its archetype's ranges (seeded), so two Daredevils differ. All values are TEMP experimental defaults.
    /// </summary>
    [Serializable]
    public class ArchetypeProfile
    {
        public ContestantArchetype archetype;
        [Tooltip("TEMP: how many contestants of this archetype at full population (19). Smaller populations keep the same mix (largest remainder).")]
        [Min(0)] public int count;

        [Header("Perception (TEMP)")]
        [Tooltip("Metres. Hazards and telegraphs farther than this are not noticed.")]
        public FloatRange awarenessRadius = new FloatRange(8f, 11f);
        [Tooltip("Seconds between first seeing a threat and reacting to it.")]
        public FloatRange reactionDelay = new FloatRange(0.2f, 0.35f);
        [Tooltip("Seconds between re-decisions (staggered per contestant).")]
        public FloatRange decisionInterval = new FloatRange(0.18f, 0.3f);
        [Tooltip("Chance (0–1) per threat of simply not noticing it (Rookies).")]
        public FloatRange missChance = new FloatRange(0f, 0.05f);

        [Header("Personality (TEMP, 0–1 unless noted)")]
        [Tooltip("High = accepts closer calls, dodges later and less far.")]
        public FloatRange riskTolerance = new FloatRange(0.3f, 0.5f);
        [Tooltip("Weight of hazard danger in the utility score.")]
        public FloatRange hazardAvoidance = new FloatRange(0.6f, 0.8f);
        [Tooltip("Weight of moving toward the current objective target.")]
        public FloatRange objectiveAttraction = new FloatRange(0.4f, 0.6f);
        [Tooltip("Weight of keeping clear of other contestants.")]
        public FloatRange separationWeight = new FloatRange(0.4f, 0.6f);
        [Tooltip("Tendency to sprint.")]
        public FloatRange sprintPreference = new FloatRange(0.3f, 0.5f);
        [Tooltip("Tendency to jump (evasion, obstacles, the odd hop).")]
        public FloatRange jumpPreference = new FloatRange(0.2f, 0.4f);
        [Tooltip("Tendency to slide (sprint + crouch).")]
        public FloatRange slidePreference = new FloatRange(0.15f, 0.3f);
        [Tooltip("Weight of keeping the current heading (low = twitchy, high = committed).")]
        public FloatRange directionPersistence = new FloatRange(0.3f, 0.5f);
        [Tooltip("Random noise added to every utility score (inconsistent decisions).")]
        public FloatRange decisionNoise = new FloatRange(0.05f, 0.12f);
    }

    /// <summary>
    /// TNC-NPC-001 (Autonomous Contestant Survival Experiment) — every HCD-tunable value in one Inspector asset.
    /// <b>All values are TEMP / provisional experimental defaults, not HCD-approved.</b>
    /// Live-safe vs restart-required is stated in each tooltip ("LIVE" = read every frame / decision; "RESET" = applied at the
    /// next full roster reset or new attempt).
    /// </summary>
    [CreateAssetMenu(fileName = "NPC001_ExperimentConfig", menuName = "Death Debt/TNC-NPC-001/Experiment Config")]
    public class ContestantExperimentConfig : ScriptableObject
    {
        [Header("Population (TEMP)")]
        [Tooltip("RESET. NPC contestants in a full roster (0–19). Applied by Full Roster Reset (F10 or the Director's context menu).")]
        [Range(0, 19)] public int npcCount = 19;
        [Tooltip("RESET. Seed for appearances, personalities, spawn ring and targeting. Same seed + same population = same roster.")]
        public int seed = 1128;
        [Tooltip("When every NPC has been eliminated, the next attempt restores the full roster automatically (the HUD announces it).")]
        public bool autoResetWhenNoNpcs = true;
        [Tooltip("RESET (next attempt). 0 = the levels' own hazard randomness (ART03's minigames use seed 0 = different every attempt). " +
                 "Non-zero = the wave scheduler and spawner are seeded at run start, for repeatable comparisons (NPC-R09).")]
        public int hazardScheduleSeed = 0;

        [Header("Archetypes (NPC-R02, TEMP)")]
        public ArchetypeProfile[] archetypes = DefaultArchetypes();

        [Header("Shared behaviour (TEMP)")]
        [Tooltip("LIVE. Metres. Contestants closer than this push each other's utility apart.")]
        [Range(0.5f, 4f)] public float separationDistance = 1.6f;
        [Tooltip("LIVE. Turn rate of a contestant's body (deg/s).")]
        [Range(90f, 1440f)] public float turnRateDegrees = 600f;
        [Tooltip("LIVE. Extra safety margin (m) assumed around homing hazards, whose curve a straight-line prediction cannot see.")]
        [Range(0f, 2f)] public float homingUncertaintyMargin = 0.6f;
        [Tooltip("LIVE. Seconds ahead a contestant predicts straight-line hazard motion.")]
        [Range(0.3f, 2.5f)] public float predictionHorizon = 1.2f;
        [Tooltip("LIVE. Metres from the arena wall that counts as 'too close'.")]
        [Range(0.5f, 4f)] public float wallMargin = 1.6f;

        [Header("Stuck recovery (NPC-R07, TEMP)")]
        [Tooltip("LIVE. Seconds of trying to move while making almost no progress before counting as stuck.")]
        [Range(0.3f, 3f)] public float stuckWindow = 0.9f;
        [Tooltip("LIVE. Metres of progress below which a contestant is stuck.")]
        [Range(0.05f, 1f)] public float stuckDistance = 0.3f;
        [Tooltip("LIVE. Seconds of a random escape heading once stuck (jumps from the 2nd stuck in a row). Never a teleport.")]
        [Range(0.2f, 2f)] public float escapeSeconds = 0.7f;

        [Header("Hazard targeting (NPC-R04, TEMP)")]
        [Tooltip("LIVE. Weight of the human when a shot picks its target (HCD start value 3).")]
        [Min(0f)] public float humanTargetWeight = 3f;
        [Tooltip("LIVE. Weight of each living NPC (HCD start value 1).")]
        [Min(0f)] public float npcTargetWeight = 1f;

        [Header("TNC-NPC-002 turret density (TEMP)")]
        [Tooltip("RESET (applied at scene start, runtime copies only). Every placed turret of every minigame and the finale gets a twin " +
                 "of the same family, rotated round the wall to the free 22.5° slot (originals untouched; level assets never written).")]
        public bool doubleTurrets = true;
        [Tooltip("RESET. With doubled turrets, each cloned wave fires twice as often (spawn interval ÷ 2) and its live caps double, so " +
                 "every turret keeps its original per-turret fire rate. Off = the same shot count spread over twice the turrets.")]
        public bool scaleWavesWithTurrets = true;

        [Header("TNC-NPC-002 projectile impact & ragdoll (Hazard Lab reaction, TEMP)")]
        [Tooltip("LIVE. Impact impulse (N·s) added to the 70 kg ragdoll by every accepted projectile hit — the Hazard Lab's own impulse " +
                 "semantics (HazardLabReactionController.ApplyImpulse). HCD-directed start value 600 (≈ 8.6 m/s on 70 kg).")]
        [Range(0f, 1500f)] public float impactImpulse = 600f;
        [Tooltip("LIVE. Upward bias of the push (Hazard Lab units): 0 = flat along the shot, 1 = 45° up. Lab presets used 0.05–0.2; " +
                 "raised for visible airborne arcs (TEMP, tuned in this experiment).")]
        [Range(0f, 2f)] public float impactUpwardBias = 0.8f;
        [Tooltip("LIVE. Accepted hits that remove fewer HP than this only hurt (no ragdoll). 0 = every accepted hit ragdolls.")]
        [Min(0)] public int ragdollMinDamage = 0;
        [Tooltip("LIVE. Minimum knockdown (s): the body stays limp at least this long before it may get up (Hazard Lab minRagdollSeconds).")]
        [Range(0.2f, 5f)] public float knockdownMinSeconds = 1.2f;
        [Tooltip("LIVE. Longest ragdoll before a get-up is forced even if the body still moves (Hazard Lab maxRagdollSeconds).")]
        [Range(1f, 15f)] public float knockdownMaxSeconds = 6f;
        [Tooltip("LIVE. Target duration of the animated get-up (s), entering recovery → control (Hazard Lab getUpTargetSeconds).")]
        [Range(0.5f, 6f)] public float getUpSeconds = 2f;
        [Tooltip("LIVE. Safety net: a contestant down longer than this is reset to standing (counted, never silent).")]
        [Range(5f, 30f)] public float knockdownWatchdogSeconds = 12f;
        [Tooltip("RESET. Ragdoll + get-up for the human on projectile hits (parity with NPCs).")]
        public bool humanRagdoll = true;
        [Tooltip("RESET. While the human is down, the view follows the body (Course knockdown camera), then returns to first person.")]
        public bool humanKnockdownCamera = true;

        [Header("Hazard pressure (NPC-R04, TEMP)")]
        [Tooltip("LIVE. Extra shots: multiplier = 1 + perNpc × living NPCs (capped). TNC-NPC-002: default 0 — turret doubling is now the " +
                 "density mechanism; stacking both is an undocumented extra escalation.")]
        [Range(0f, 0.2f)] public float populationMultiplierPerNpc = 0f;
        [Tooltip("LIVE. Cap on the population multiplier (shots, not damage).")]
        [Range(1f, 4f)] public float populationMultiplierMax = 1.75f;
        [Tooltip("LIVE. Extra shots are only started while fewer than this many hazards/warnings are live.")]
        [Range(1, 40)] public int extraShotLiveCap = 10;

        [Header("Elimination (NPC-R03/R07, TEMP)")]
        [Tooltip("LIVE. A lethal hit ends in the Hazard Lab 'Dead' ragdoll. Off = the body topples rigidly.")]
        public bool ragdollOnElimination = true;
        [Tooltip("LIVE. Seconds an eliminated body stays visible before it is removed (it never blocks anyone: collisions are off at once).")]
        [Range(0.5f, 10f)] public float bodyRemoveSeconds = 3f;

        [Header("TNC-NPC-006 GD-17 healing parity (TEMP)")]
        [Tooltip("LIVE. NPCs have the human's healing opportunity: each living NPC keeps its OWN carried cash (earned exactly as the human earns a minigame payout, when it met that minigame's success rule) and may buy the Intermission Heal at the human's price, amount, max-health clamp and once-per-intermission limit. Off = NPC-005 behaviour (no NPC healing).")]
        public bool npcHealParity = true;
        [Tooltip("LIVE. Threshold policy: buy when health ≤ max × lerp(cautious, daring, risk tolerance) and at least 'min missing' HP are missing and the purse holds the price.")]
        public NpcHealParity.Policy npcHealPolicy = NpcHealParity.Policy.Default;
        [Tooltip("TNC-NPC-006 Addendum 01 §9 (TEMP): NPC risk-versus-reward for optional cash pickups, per archetype (greed = weight on money, threshold = minimum score to detour) plus the global detour limits.")]
        public ContinuousCompetition.CashPolicy npcCashPolicy = ContinuousCompetition.CashPolicy.Default;

        [Header("HUD (NPC-R05, TEMP)")]
        [Tooltip("LIVE. Elimination lines shown at once (simultaneous eliminations beyond this merge into one '+N more' line).")]
        [Range(1, 8)] public int maxFeedLines = 4;
        [Tooltip("LIVE. Seconds each elimination line stays.")]
        [Range(1f, 10f)] public float feedSeconds = 3.5f;
        [Tooltip("LIVE. Show the contestant panel at all.")]
        public bool showContestantHud = true;

        [Header("Debug (off for HCD playtests)")]
        [Tooltip("LIVE. Labels over NPCs: archetype, health and why the current action was chosen. F12 also toggles.")]
        public bool showDebugLabels;
        [Tooltip("LIVE. Draw scene-view gizmos (chosen heading, threats).")]
        public bool showDebugGizmos;
        [Tooltip("RESET. QA ONLY: the human is driven by a Veteran brain (scripted evidence). Never on for an HCD playtest.")]
        public bool qaHumanAutopilot;
        [Tooltip("LIVE. QA ONLY: the human takes no hazard damage (perf/behaviour runs). Never on for an HCD playtest.")]
        public bool qaHumanInvulnerable;

        public static ArchetypeProfile[] DefaultArchetypes() => new[]
        {
            new ArchetypeProfile
            {
                archetype = ContestantArchetype.Daredevil, count = 4,
                awarenessRadius = new FloatRange(8f, 10f), reactionDelay = new FloatRange(0.18f, 0.3f), decisionInterval = new FloatRange(0.16f, 0.26f),
                missChance = new FloatRange(0.02f, 0.06f), riskTolerance = new FloatRange(0.7f, 0.9f), hazardAvoidance = new FloatRange(0.45f, 0.6f),
                objectiveAttraction = new FloatRange(0.5f, 0.7f), separationWeight = new FloatRange(0.25f, 0.4f), sprintPreference = new FloatRange(0.75f, 0.95f),
                jumpPreference = new FloatRange(0.5f, 0.7f), slidePreference = new FloatRange(0.5f, 0.75f), directionPersistence = new FloatRange(0.45f, 0.6f),
                decisionNoise = new FloatRange(0.06f, 0.12f),
            },
            new ArchetypeProfile
            {
                archetype = ContestantArchetype.Cautious, count = 4,
                awarenessRadius = new FloatRange(10f, 13f), reactionDelay = new FloatRange(0.2f, 0.32f), decisionInterval = new FloatRange(0.18f, 0.28f),
                missChance = new FloatRange(0f, 0.03f), riskTolerance = new FloatRange(0.05f, 0.2f), hazardAvoidance = new FloatRange(0.85f, 1f),
                objectiveAttraction = new FloatRange(0.25f, 0.4f), separationWeight = new FloatRange(0.6f, 0.8f), sprintPreference = new FloatRange(0.15f, 0.35f),
                jumpPreference = new FloatRange(0.15f, 0.3f), slidePreference = new FloatRange(0.05f, 0.15f), directionPersistence = new FloatRange(0.3f, 0.45f),
                decisionNoise = new FloatRange(0.03f, 0.07f),
            },
            new ArchetypeProfile
            {
                archetype = ContestantArchetype.Opportunist, count = 4,
                awarenessRadius = new FloatRange(8f, 11f), reactionDelay = new FloatRange(0.2f, 0.32f), decisionInterval = new FloatRange(0.18f, 0.28f),
                missChance = new FloatRange(0.02f, 0.05f), riskTolerance = new FloatRange(0.45f, 0.65f), hazardAvoidance = new FloatRange(0.55f, 0.75f),
                objectiveAttraction = new FloatRange(0.85f, 1f), separationWeight = new FloatRange(0.3f, 0.45f), sprintPreference = new FloatRange(0.5f, 0.75f),
                jumpPreference = new FloatRange(0.2f, 0.4f), slidePreference = new FloatRange(0.2f, 0.4f), directionPersistence = new FloatRange(0.4f, 0.55f),
                decisionNoise = new FloatRange(0.05f, 0.1f),
            },
            new ArchetypeProfile
            {
                archetype = ContestantArchetype.Rookie, count = 4,
                awarenessRadius = new FloatRange(5.5f, 8f), reactionDelay = new FloatRange(0.38f, 0.6f), decisionInterval = new FloatRange(0.28f, 0.45f),
                missChance = new FloatRange(0.12f, 0.25f), riskTolerance = new FloatRange(0.3f, 0.6f), hazardAvoidance = new FloatRange(0.45f, 0.7f),
                objectiveAttraction = new FloatRange(0.3f, 0.6f), separationWeight = new FloatRange(0.2f, 0.45f), sprintPreference = new FloatRange(0.2f, 0.6f),
                jumpPreference = new FloatRange(0.25f, 0.55f), slidePreference = new FloatRange(0.05f, 0.3f), directionPersistence = new FloatRange(0.15f, 0.35f),
                decisionNoise = new FloatRange(0.15f, 0.3f),
            },
            new ArchetypeProfile
            {
                archetype = ContestantArchetype.Veteran, count = 3,
                awarenessRadius = new FloatRange(10f, 12f), reactionDelay = new FloatRange(0.16f, 0.24f), decisionInterval = new FloatRange(0.15f, 0.22f),
                missChance = new FloatRange(0f, 0.02f), riskTolerance = new FloatRange(0.35f, 0.5f), hazardAvoidance = new FloatRange(0.75f, 0.9f),
                objectiveAttraction = new FloatRange(0.6f, 0.8f), separationWeight = new FloatRange(0.45f, 0.6f), sprintPreference = new FloatRange(0.45f, 0.65f),
                jumpPreference = new FloatRange(0.3f, 0.5f), slidePreference = new FloatRange(0.25f, 0.45f), directionPersistence = new FloatRange(0.4f, 0.55f),
                decisionNoise = new FloatRange(0.02f, 0.05f),
            },
        };

        public ArchetypeProfile Profile(ContestantArchetype a)
        {
            if (archetypes != null) foreach (var p in archetypes) if (p != null && p.archetype == a) return p;
            foreach (var p in DefaultArchetypes()) if (p.archetype == a) return p;
            return null;
        }

        /// <summary>Archetype of each roster slot for <paramref name="population"/>, in a seeded shuffle (so slots mix archetypes).</summary>
        public ContestantArchetype[] ArchetypeSlots(int population, System.Random rng)
        {
            var list = archetypes ?? DefaultArchetypes();
            var weights = new int[list.Length];
            for (int i = 0; i < list.Length; i++) weights[i] = list[i] != null ? list[i].count : 0;
            var counts = ContestantLogic.Distribute(population, weights);
            var slots = new System.Collections.Generic.List<ContestantArchetype>();
            for (int i = 0; i < list.Length; i++) for (int k = 0; k < counts[i]; k++) slots.Add(list[i].archetype);
            for (int i = slots.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (slots[i], slots[j]) = (slots[j], slots[i]); }
            return slots.ToArray();
        }
    }

    /// <summary>One contestant's sampled personality (fixed for the session; resampled only by a full reset with a new seed).</summary>
    [Serializable]
    public struct ContestantTraits
    {
        public ContestantArchetype archetype;
        public float awarenessRadius, reactionDelay, decisionInterval, missChance;
        public float riskTolerance, hazardAvoidance, objectiveAttraction, separationWeight;
        public float sprintPreference, jumpPreference, slidePreference, directionPersistence, decisionNoise;

        public static ContestantTraits Sample(ArchetypeProfile p, System.Random rng) => new ContestantTraits
        {
            archetype = p.archetype,
            awarenessRadius = p.awarenessRadius.Sample(rng),
            reactionDelay = p.reactionDelay.Sample(rng),
            decisionInterval = Mathf.Max(0.05f, p.decisionInterval.Sample(rng)),
            missChance = Mathf.Clamp01(p.missChance.Sample(rng)),
            riskTolerance = Mathf.Clamp01(p.riskTolerance.Sample(rng)),
            hazardAvoidance = Mathf.Max(0f, p.hazardAvoidance.Sample(rng)),
            objectiveAttraction = Mathf.Max(0f, p.objectiveAttraction.Sample(rng)),
            separationWeight = Mathf.Max(0f, p.separationWeight.Sample(rng)),
            sprintPreference = Mathf.Clamp01(p.sprintPreference.Sample(rng)),
            jumpPreference = Mathf.Clamp01(p.jumpPreference.Sample(rng)),
            slidePreference = Mathf.Clamp01(p.slidePreference.Sample(rng)),
            directionPersistence = Mathf.Max(0f, p.directionPersistence.Sample(rng)),
            decisionNoise = Mathf.Max(0f, p.decisionNoise.Sample(rng)),
        };
    }
}
