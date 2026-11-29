using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>What happens to a living NPC who has not qualified when an individual minigame's clock runs out.</summary>
    public enum UnqualifiedNpcOutcome
    {
        /// <summary>The human's own failure rule, applied to the NPC: an NPC carries no cash, so a Financial penalty becomes the
        /// cashless Health conversion (PenaltyCalculator.ComputeDamage), a Health penalty is its HP; a lethal penalty eliminates.</summary>
        MirrorHumanPenalty = 0,
        /// <summary>Every unqualified NPC is eliminated at the buzzer.</summary>
        Eliminate = 1,
        /// <summary>No consequence (diagnostics only).</summary>
        None = 2,
    }

    /// <summary>
    /// TNC-NPC-004 — individual competition settings for the NPC experiment scene (GD-01..GD-04, GD-08). All values TEMP /
    /// provisional unless the HCD approved them (the 6 s / 2 s area cycle, 5 items and the x5 earnings are HCD requirements).
    /// Read live by <see cref="CompetitiveObjectives"/> at each minigame start; runtime never writes this asset.
    /// </summary>
    /// <summary>Development launch of the experiment scene (applied when the scene starts).</summary>
    public enum Art03Launch
    {
        /// <summary>The real playtest: ART03's four minigames, then Level 02 (per the Level 02 config).</summary>
        FullPath = 0,
        /// <summary>Only ART03's Collection minigame (Collection Plate), as a one-minigame run.</summary>
        CollectionOnly = 1,
        /// <summary>Only ART03's Area Control minigame (Hold the Floor), as a one-minigame run.</summary>
        AreaControlOnly = 2,
    }

    [CreateAssetMenu(menuName = "Death Debt/TNC-NPC-004/Competition Config", fileName = "NPC004_CompetitionConfig")]
    public class CompetitionConfig : ScriptableObject
    {
        [Header("Launch (RESET; development shortcut — set Full Path again for a real playtest)")]
        [Tooltip("Full Path = the playtest. Collection / Area Control Only = a one-minigame run of that ART03 minigame (no chest, no Level 02).")]
        public Art03Launch launch = Art03Launch.FullPath;

        [Header("Individual Collection (GD-01 / GD-02)")]
        [Tooltip("Collection minigames track progress per contestant. Off = the NPC-003 shared objective.")]
        public bool individualCollection = true;
        [Tooltip("Items each contestant must collect for themself to qualify (HCD GD-01: 5).")]
        [Min(1)] public int collectionQualifyCount = 5;
        [Tooltip("Collectibles visible at once (TEMP). The level's own token markers are reused first; extra ones are added at runtime.")]
        [Min(1)] public int simultaneousItems = 10;
        [Tooltip("Seconds before a collected item reappears at another spawn point (TEMP).")]
        [Min(0f)] public float respawnDelaySeconds = 2.0f;
        [Tooltip("Pickup radius (m) of every item (the level's tokens use 1.2).")]
        [Min(0.3f)] public float itemRadius = 1.2f;
        [Tooltip("A respawning item avoids points closer than this to another visible item (m) — prevents clumping.")]
        [Min(0f)] public float minItemSpacing = 4f;
        [Tooltip("A respawning item avoids points closer than this to any living contestant (m) — no instant re-pickups.")]
        [Min(0f)] public float minDistanceFromContestants = 2.5f;
        [Tooltip("A contestant who has qualified cannot take more items (they stay for the others).")]
        public bool qualifiedCannotCollect = true;
        [Tooltip("Valid, reachable item spawn points (arena XZ). Generate with Death Debt ▸ TNC-NPC-004 ▸ Generate Spawn Points " +
                 "(validated against the scene: on the floor, clear of props and hazard housings).")]
        public List<Vector2> itemSpawnPoints = new List<Vector2>();

        [Header("Individual Area Control (GD-03 / GD-04)")]
        [Tooltip("Area Control minigames track occupation time per contestant, with one relocating zone. Off = NPC-003 behaviour.")]
        public bool individualAreaControl = true;
        [Tooltip("Seconds each contestant must accumulate in the active zone to qualify. 0 = keep the level's authored value (20 s).")]
        [Min(0f)] public float areaRequiredSeconds = 0f;
        [Tooltip("Seconds the zone stays active at one location (HCD GD-04: 6).")]
        [Min(0.5f)] public float areaActiveSeconds = 6f;
        [Tooltip("Seconds the zone is gone before it reappears elsewhere (HCD GD-04: 2).")]
        [Min(0f)] public float areaCooldownSeconds = 2f;
        [Tooltip("Zone radius (m). 0 = the level's marker radius (2.5).")]
        [Min(0f)] public float areaZoneRadius = 0f;
        [Tooltip("The zone blinks during this many final seconds of its active window (expiring warning).")]
        [Min(0f)] public float areaExpiryWarningSeconds = 1.5f;
        [Tooltip("The next location is at least this far (m) from the previous one when such a location exists.")]
        [Min(0f)] public float areaMinRelocationDistance = 5f;
        [Tooltip("Show the banner 'ZONE MOVED' when the zone reappears.")]
        public bool announceRelocation = true;
        [Tooltip("Eligible zone centres (arena XZ). Generate with Death Debt ▸ TNC-NPC-004 ▸ Generate Zone Locations.")]
        public List<Vector2> zoneLocations = new List<Vector2>();

        [Header("Outcomes")]
        [Tooltip("What an unqualified, living NPC suffers when the clock runs out (the human keeps the level's own failure penalty).")]
        public UnqualifiedNpcOutcome unqualifiedNpcOutcome = UnqualifiedNpcOutcome.MirrorHumanPenalty;
        [Tooltip("NPCs stop chasing items / the zone once they have qualified (they roam and dodge instead).")]
        public bool qualifiedNpcsStopPursuing = true;
        [Tooltip("NPCs do not head for items / the zone during the intro countdown (they roam), so they cannot pre-position before the human can react.")]
        public bool npcsWaitForLive = true;
        [Tooltip("ART03's Combination minigame stays the human's own task: NPCs no longer collect or occupy for the human there.")]
        public bool combinationHumanOnly = true;

        [Header("Economy (GD-08)")]
        [Tooltip("Multiplier on every EARNED base payout in this experiment (HCD GD-08: 5). Costs, prices, penalties, debt and " +
                 "saved balances are never multiplied. 1 = the NPC-003 economy.")]
        [Min(0.01f)] public float earningsMultiplier = 5f;
    }
}
