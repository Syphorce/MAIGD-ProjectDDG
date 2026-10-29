using UnityEngine;

namespace DeathDebt.Experimental
{
    public enum SkinTone { Light, Tan, Medium, Brown, Deep }
    public enum HairStyle { Short, Swept, Slick, Long, Bun, Curly, Locs }
    public enum HairColor { Black, DarkBrown, Ash }
    /// <summary>How the jacket is worn. Off removes it entirely; TiedAtWaist swaps it for the waist-tie mesh.</summary>
    public enum JacketMode { Off, Zipped, HalfZipped, Open, TiedAtWaist }
    public enum SleeveStyle { Full, Rolled, Short }
    public enum MissingSleeve { None, Left, Right }
    public enum ShirtStyle { None, White, Grey, Faded, Dark }
    public enum PantsStyle { Standard, Cuffed }
    public enum KneeTreatment { None, Patched, Torn }
    public enum SockStyle { None, White, Dark, Striped }
    public enum ShoeStyle { None, WhiteSneaker, DarkSneaker, DarkShoe, Boot }

    /// <summary>Surface wear for one garment; flags combine (e.g. Dirty | Bloodstained).</summary>
    [System.Flags]
    public enum Wear { Clean = 0, Faded = 1, Dirty = 2, Muddy = 4, Bloodstained = 8, Scuffed = 16 }

    /// <summary>
    /// One character's appearance (Character Variations, TEMP). Pure data: <see cref="CharacterAppearance"/> assembles the body and
    /// garments from it. Safe to edit in the Inspector; the builder never overwrites an existing preset. Colours are TEMP.
    /// </summary>
    [CreateAssetMenu(menuName = "Death Debt/Character Appearance Preset", fileName = "CV00_Preset")]
    public class CharacterAppearancePreset : ScriptableObject
    {
        [Tooltip("Concept-sheet number (1–20). Unique within the library.")]
        public int id;
        public string displayName;
        [Tooltip("Seed for wear, stain and tear placement. Change it to reshuffle the marks without changing the design.")]
        public int seed = 1;

        [Header("Head")]
        public SkinTone skin = SkinTone.Medium;
        public HairStyle hair = HairStyle.Short;
        public HairColor hairColor = HairColor.Black;

        [Header("Jacket")]
        public JacketMode jacket = JacketMode.Zipped;
        public SleeveStyle sleeves = SleeveStyle.Full;
        public MissingSleeve missingSleeve = MissingSleeve.None;
        [Tooltip("Stand-up collar that covers the neck (concept #12).")]
        public bool highCollar;
        [Tooltip("Grey patch on the character's left chest.")]
        public bool chestPatch;
        [Tooltip("Torn holes in the sleeves and hem.")]
        public bool tornJacket;
        [Tooltip("Large tear exposing the character's left shoulder.")]
        public bool tornShoulder;
        public Wear jacketWear;

        [Header("Under layers")]
        public ShirtStyle shirt = ShirtStyle.White;
        [Tooltip("Underwear is always worn; this only shows its waistband above the trousers.")]
        public bool waistbandVisible;

        [Header("Trousers")]
        public PantsStyle pants = PantsStyle.Standard;
        public KneeTreatment knees = KneeTreatment.None;
        [Tooltip("Cargo pocket on the character's left thigh.")]
        public bool sidePocket;
        public Wear pantsWear;

        [Header("Feet (independent left/right)")]
        public SockStyle leftSock;
        public SockStyle rightSock;
        public ShoeStyle leftShoe;
        public ShoeStyle rightShoe;
    }
}
