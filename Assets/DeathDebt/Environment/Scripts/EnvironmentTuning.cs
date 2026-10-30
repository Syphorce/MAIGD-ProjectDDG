using UnityEngine;

namespace DeathDebt.Environment
{
    /// <summary>
    /// Gate H environment look (all values TEMP / provisional until HCD review). Read only by
    /// Death Debt ▸ Environment ▸ Build Environment In Staging Scene: edit here, then rebuild. Gameplay never reads it.
    /// The builder re-derives the environment materials, sign textures, lights, fog, post-processing and audio levels
    /// from this asset on every build, so edit this asset rather than the generated materials.
    /// </summary>
    [CreateAssetMenu(menuName = "Death Debt/Environment Tuning")]
    public class EnvironmentTuning : ScriptableObject
    {
        [Header("Palette (Gate H proposal, provisional)")]
        public Color charcoal = Hex(0x15191A);
        public Color concrete = Hex(0x716A5B);
        [Tooltip("The House: safe interaction, signage and identity.")]
        public Color amber = Hex(0xD9A14E);
        [Tooltip("Danger and containment: floor edge band, door posts, sealed lamps.")]
        public Color danger = Hex(0xE85050);
        [Tooltip("Confirmation / completion: the Release door.")]
        public Color confirm = Hex(0x6ABFA2);

        [Header("Lighting")]
        public Color ambientColor = new Color(0.30f, 0.31f, 0.34f);
        public Color keyLightColor = new Color(1f, 0.93f, 0.82f);
        [Tooltip("Four truss spots on the diagonals.")]
        [Min(0f)] public float keyLightIntensity = 60f;
        [Range(20f, 150f)] public float keySpotAngle = 95f;
        [Tooltip("Spot straight down over the center; the only shadow-casting light.")]
        [Min(0f)] public float heroLightIntensity = 70f;
        public bool heroShadows = true;
        [Tooltip("Amber spot over the Settlement pad (reward chest position).")]
        [Min(0f)] public float settlementLightIntensity = 140f;

        [Header("Emission")]
        [Tooltip("LED signs and the ledger board.")]
        [Min(0f)] public float ledEmission = 2.2f;
        [Tooltip("Door lamps.")]
        [Min(0f)] public float lampEmission = 1.6f;
        [Tooltip("Red recording light on each wall camera (HDR multiplier; above the bloom threshold it glows).")]
        [Min(0f)] public float tallyEmission = 4f;
        public Color tallyColor = new Color(1f, 0.04f, 0.02f);
        [Tooltip("Investor Gallery windows and the Settlement teller windows.")]
        [Min(0f)] public float windowEmission = 1.3f;
        [Tooltip("Lenses of the stage light fixtures on the truss.")]
        [Min(0f)] public float fixtureEmission = 2.5f;

        [Header("Fog (keep the start beyond the 26 m arena diameter's near half so far telegraphs stay clear)")]
        public bool fog = true;
        public Color fogColor = new Color(0.05f, 0.055f, 0.06f);
        [Min(0f)] public float fogStart = 20f;
        [Min(0f)] public float fogEnd = 80f;

        [Header("Post-processing (restrained: no grain, blur or distortion)")]
        public bool postProcessing = true;
        [Range(0f, 2f)] public float bloomIntensity = 0.45f;
        [Range(0.5f, 2f)] public float bloomThreshold = 1f;
        [Range(0f, 0.6f)] public float vignette = 0.28f;

        [Header("Signage (dot-matrix; letters, digits and $ # . , : - ! ' / % only)")]
        public string[] ledgerLines = { "THE HOUSE", "ACCOUNT 0001  BALANCE DUE", "$1,250,000" };
        public string galleryLabel = "INVESTOR GALLERY";
        public string settlementLabel = "SETTLEMENT COUNTER";
        [Tooltip("Lit sign above the counter so it reads as open for business.")]
        public string settlementOpenLabel = "OPEN";
        public string intakeLabel = "INTAKE";
        public string releaseLabel = "RELEASE";
        [Tooltip("Strips on the four diagonals, below the cameras.")]
        public string[] slogans = { "YOU ARE BEING OBSERVED", "ALL LOSSES ARE BILLABLE", "THE HOUSE ALWAYS COLLECTS", "YOUR SURVIVAL IS AN ASSET" };

        [Header("Audio (procedural, generated in code)")]
        [Range(0f, 1f)] public float ambienceVolume = 0.25f;
        [Tooltip("PA chime volume. 0 = off. TEMP: switched off by the HCD on 2026-10-30; to be replaced by Host chatter that encourages the player to keep going.")]
        [Range(0f, 1f)] public float paVolume = 0f;
        public Vector2 paIntervalSeconds = new Vector2(35f, 70f);
        [Range(0f, 1f)] public float startCueVolume = 0.4f;

        [Header("Character")]
        [Tooltip("Approved outfit worn in staging (one of the library's approvedIds).")]
        public int outfitId = 4;

        static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
    }
}
