using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-HAZLAB-01 (lab only): what a hit in the Character Lab does. Every value is TEMP / provisional (not HCD-approved).
    /// At runtime the Hazard Lab edits a copy, so the panel sliders never dirty this asset; the editor-only
    /// "Save to profile" button writes the copy back on purpose.
    /// </summary>
    [CreateAssetMenu(fileName = "HazardLab_Profile", menuName = "Death Debt/Character Lab/Hazard Lab Profile")]
    public class HazardLabProfile : ScriptableObject
    {
        /// <summary>How the lab treats contacts while the actor is not in control. Shown on the panel.</summary>
        public enum HitPreset
        {
            /// <summary>Default. Accepted hit → ragdoll. While down (ragdolled) or dead, contacts never reach Health. TNC-HAZLAB-02-R1: a
            /// hit during the get-up reaches Health once and interrupts the get-up (back to ragdoll, or Dead if lethal).</summary>
            Protected,
            /// <summary>While ragdolled, contacts reach Health under production rules (0.5 s i-frames apply). Dead stays protected; a hit
            /// during the get-up interrupts it (as in every preset except Immune).</summary>
            Unprotected,
            /// <summary>Health's QA immunity is on: every contact is rejected, no damage, no ragdoll; the shot flies on (production rule).</summary>
            Immune,
            /// <summary>The next accepted hit removes all remaining Health: ragdoll, then Dead until Reset.</summary>
            Lethal,
            /// <summary>TNC-F06-006 (HCD L-03/L-04): while the body is down (ragdolled or getting up), every DISTINCT projectile reaches
            /// Health once and may damage it, even inside the 0.5 s post-hit window; one projectile can never damage twice. Upright hits
            /// and Dead follow the normal rules. Appended last so existing preset ordinals and saved assets keep their meaning.</summary>
            DistinctHits,
        }

        /// <summary>What happens to a shot the lab blocks (Ragdolled under Protected/Lethal, or Dead in any preset).</summary>
        public enum BlockedShotPolicy
        {
            /// <summary>Default. The shot is removed at the blocked contact, so it can never hit after protection ends.</summary>
            Remove,
            /// <summary>The shot flies on (like a production rejected hit); if it still touches the actor when protection ends it can hit then.</summary>
            FlyOn,
        }

        [Header("Preset")]
        public HitPreset preset = HitPreset.Protected;
        public BlockedShotPolicy blockedShots = BlockedShotPolicy.Remove;

        [Header("Projectile (real production hazard; TEMP)")]
        [Tooltip("Hazard family fired by the lab. Default: Settings/Hazards/CubeHazard (Cube, Linear).")]
        public HazardDefinition hazard;
        [Tooltip("Shot speed (m/s). 0 = the definition's own speed (Cube: 4).")]
        [Range(0f, 20f)] public float projectileSpeed = 8f;
        [Tooltip("Launch distance from the actor (m).")]
        [Range(2f, 12f)] public float fireDistance = 6f;
        [Tooltip("Launch height above the actor's feet (m). Linear shots fly flat at this height.")]
        [Range(0.3f, 1.9f)] public float fireHeight = 1.1f;
        [Tooltip("Where the shot comes from, relative to the actor's facing (deg). 0 = straight ahead, 90 = from the right.")]
        [Range(-180f, 180f)] public float fireBearing = 0f;

        /// <summary>TNC-HAZLAB-02 knee fix: how hard a hit is. Each preset sets the push AND how strongly the legs hold their pose.</summary>
        public enum ImpactStrength { Light, Heavy }

        /// <summary>One impact preset (TEMP). Units: impulse N·s (150 N·s ≈ 2 m/s on a 70 kg body); spring N·m per radian of
        /// bend away from the standing pose; damper N·m·s per radian; torque cap N·m.</summary>
        [System.Serializable]
        public class ImpactSettings
        {
            [Tooltip("Push at the struck body part (N·s), along the shot direction.")]
            [Range(0f, 400f)] public float contactImpulse;
            [Tooltip("Push shared by hips and torso (N·s), along the shot direction.")]
            [Range(0f, 400f)] public float bodyImpulse;
            [Tooltip("Upward share of the push (0 = flat).")]
            [Range(0f, 1f)] public float upwardShare;
            [Tooltip("Hip resistance: how strongly each thigh is pulled back toward its standing angle (N·m per radian). 0 = limp.")]
            [Range(0f, 2000f)] public float hipSpring;
            [Tooltip("Knee resistance: how strongly each knee is pulled back toward its standing angle (N·m per radian). 0 = limp.")]
            [Range(0f, 2000f)] public float kneeSpring;
            [Tooltip("Leg damping: slows hip and knee movement without changing where they settle (N·m·s per radian).")]
            [Range(0f, 200f)] public float legDamper;
            [Tooltip("Largest torque the hip/knee resistance may use (N·m). Above this the leg gives way.")]
            [Range(0f, 3000f)] public float legMaxTorque;

            public ImpactSettings() { }

            public ImpactSettings(float contact, float body, float up, float hip, float knee, float damper, float maxTorque)
            {
                contactImpulse = contact; bodyImpulse = body; upwardShare = up;
                hipSpring = hip; kneeSpring = knee; legDamper = damper; legMaxTorque = maxTorque;
            }
        }

        [Header("Impact strength and leg resistance (TNC-HAZLAB-02 knee fix, TEMP)")]
        [Tooltip("Light: a controlled stagger-fall, legs keep most of their posture. Heavy: a bigger push and loose legs that may fold " +
                 "dramatically, still inside the anatomical limits below.")]
        public ImpactStrength impact = ImpactStrength.Light;
        public ImpactSettings light = new ImpactSettings(60f, 40f, 0.05f, 450f, 600f, 30f, 1500f);
        public ImpactSettings heavy = new ImpactSettings(170f, 130f, 0.2f, 40f, 60f, 6f, 400f);
        /// <summary>The preset in use.</summary>
        public ImpactSettings Active => impact == ImpactStrength.Heavy ? heavy : light;

        [Header("Leg joint limits (anatomical, degrees; TNC-HAZLAB-02 knee fix, TEMP)")]
        [Tooltip("Knee: how straight the knee may go (degrees; 0 = straight leg, negative = hyperextension, normally 0).")]
        [Range(-10f, 20f)] public float kneeMinBend = 0f;
        [Tooltip("Knee: the most it may bend (deg). 0 = straight, 90 = right angle, 150 = heel at the buttocks. Sideways bending is always locked: the knee is a true hinge on each leg's own authored axis.")]
        [Range(30f, 150f)] public float kneeMaxBend = 110f;
        [Tooltip("Hip: how far the thigh may swing forward of straight down (deg).")]
        [Range(10f, 130f)] public float hipFlexMax = 95f;
        [Tooltip("Hip: how far the thigh may swing behind straight down (deg).")]
        [Range(0f, 45f)] public float hipExtendMax = 20f;
        [Tooltip("Hip: sideways swing of the thigh, each way from its standing angle (deg).")]
        [Range(0f, 60f)] public float hipSideSwing = 30f;
        [Tooltip("Hip: roll of the thigh about its own length, each way from its standing angle (deg). Small values stop the knees turning inward.")]
        [Range(0f, 45f)] public float hipRoll = 10f;

        // ------------------------------------------------------------------ TNC-HAZLAB-02-R1: impact impulse

        [Header("Impact impulse override (TNC-HAZLAB-02-R1, TEMP)")]
        [Tooltip("Off (default): the Light/Heavy preset's own push is used. On: the impulse and upward bias below replace the preset's " +
                 "push. The preset's leg resistance, the damage (Health) and the projectile speed are never changed by this.")]
        public bool impulseOverride;
        [Tooltip("Total impact impulse (N·s) the hit adds to the ragdoll: the momentum change along the push direction. " +
                 "150 N·s ≈ 2 m/s on the 70 kg body. Split between the struck part and hips+torso by the active preset's ratio. " +
                 "Tested 0–500 N·s (TNC-HAZLAB-02-R1 ledger). Presets: Light 100, Heavy 300.")]
        [Range(0f, 600f)] public float impactImpulse = 300f;
        [Tooltip("Upward bias of the push (0 = along the shot, flat; 1 = 45° up). Presets: Light 0.05, Heavy 0.2.")]
        [Range(0f, 1f)] public float impactUpwardBias = 0.2f;
        [Tooltip("Off (default): the impulse is exactly the number set, whatever the projectile speed. On (TNC-HAZLAB-01/02 behaviour): " +
                 "the impulse is multiplied by projectile speed / reference speed (clamped 0.5–2).")]
        public bool impulseScalesWithSpeed;

        /// <summary>Total impulse (N·s) and upward bias the next hit uses, before any speed scaling.</summary>
        public float EffectiveImpulse => FamilyActive ? Families.For(ImpulseFamily).impulse : impulseOverride ? impactImpulse : Active.contactImpulse + Active.bodyImpulse;
        public float EffectiveUpwardBias => FamilyActive ? Families.For(ImpulseFamily).upwardBias : impulseOverride ? impactUpwardBias : Active.upwardShare;

        /// <summary>TNC-F06-006: per-family cannon tuning, set ONLY on the Hazard Lab's runtime copy (never serialized). Null or disabled =
        /// the behaviour above is unchanged (this is the case for the course's CourseRagdollBridge profile).</summary>
        [System.NonSerialized] public HazardLabCannonFamilies Families;
        /// <summary>TNC-F06-006: family of the most recent accepted hit, stamped by the lab before the reaction applies its push.</summary>
        [System.NonSerialized] public HazardKind ImpulseFamily;
        public bool FamilyActive => Families != null && Families.enabled;
        /// <summary>Share of the impulse applied at the struck body part (the rest goes to hips + torso): the active preset's ratio.</summary>
        public float ContactShare { get { float t = Active.contactImpulse + Active.bodyImpulse; return t > 1e-3f ? Active.contactImpulse / t : 0.5f; } }

        [Header("Impulse scaling (TEMP)")]
        [Tooltip("Only when 'impulse scales with speed' is on: impulse × shot speed / this reference speed (clamped 0.5–2).")]
        [Range(1f, 20f)] public float referenceSpeed = 8f;
        [Tooltip("Velocity caps for every ragdoll body (m/s, rad/s): stop explosive solver errors.")]
        [Range(2f, 40f)] public float maxBodySpeed = 15f;
        [Range(2f, 50f)] public float maxBodyAngularSpeed = 25f;

        [Header("Ragdoll (TEMP)")]
        [Range(30f, 120f)] public float totalMass = 70f;
        [Range(4, 30)] public int solverIterations = 12;
        [Range(1, 20)] public int solverVelocityIterations = 4;
        [Range(0f, 2f)] public float linearDamping = 0.05f;
        [Range(0f, 5f)] public float angularDamping = 0.6f;

        [Header("Recovery (TEMP)")]
        [Tooltip("Minimum knockdown hold (s): the body stays a ragdoll, without control, at least this long before the get-up may " +
                 "start. With 're-hit restarts hold' on, every impact on the knocked-down body starts this clock again.")]
        [Range(0.2f, 5f)] public float minRagdollSeconds = 1.2f;
        [Tooltip("TNC-HAZLAB-UX-01 (lab only, TEMP): every impact on an already knocked-down body (accepted re-hit, or a lab-only " +
                 "push-only re-impact) restarts the minimum knockdown hold. Off = the hold counts from the first knockdown (R1).")]
        public bool rehitRestartsHold = true;
        [Tooltip("Settled = hips slower than this (m/s) ...")]
        [Range(0.02f, 2f)] public float settleSpeed = 0.25f;
        [Tooltip("... for this long (s).")]
        [Range(0.05f, 3f)] public float settleHoldSeconds = 0.5f;
        [Tooltip("Recovery is attempted after this long even if the body never settles (s). It still needs a clear standing spot.")]
        [Range(1f, 15f)] public float maxRagdollSeconds = 6f;
        [Tooltip("Prototype pose blend from the fallen pose to standing (s). Not an authored get-up animation.")]
        [Range(0.1f, 3f)] public float blendSeconds = 0.7f;
        [Tooltip("Furthest a stand-up spot may be from the fallen hips (m) before falling back to the last safe spot.")]
        [Range(0.2f, 4f)] public float searchRadius = 1.6f;

        // ------------------------------------------------------------------ TNC-HAZLAB-02

        /// <summary>How a settled body gets up.</summary>
        public enum RecoveryMode
        {
            /// <summary>Default. Face-up / face-down get-up clip; the prototype standing blend only where the clip cannot play.</summary>
            AnimatedWithFallback,
            /// <summary>Always the TNC-HAZLAB-01 prototype standing blend (for comparison).</summary>
            PrototypeBlendOnly,
        }

        /// <summary>When the get-up hands the body back to locomotion.</summary>
        public enum GetUpExit
        {
            /// <summary>Default. When the measured pose is upright and still (see the plan's upright time), plus the settle time.</summary>
            UprightReadiness,
            /// <summary>At the last frame of the clip (frame range set on the FBX importer).</summary>
            ClipEnd,
        }

        [Header("Animated get-up (TNC-HAZLAB-02, TEMP)")]
        public RecoveryMode recoveryMode = RecoveryMode.AnimatedWithFallback;
        [Tooltip("Clips that start lying on the back (verified on the worn body). The variant index picks one.")]
        public AnimationClip[] faceUpClips = new AnimationClip[0];
        [Tooltip("Clips that start lying on the stomach (verified on the worn body). The variant index picks one.")]
        public AnimationClip[] faceDownClips = new AnimationClip[0];
        public int faceUpVariant;
        public int faceDownVariant;
        [Tooltip("TNC-HAZLAB-02-R1. Get-up duration target (s): from entering the animated recovery to control returning, blend-in, " +
                 "clip and blend-out included. The clip's leading still frames are trimmed and the playback speed is calculated from the " +
                 "retained motion. 0 = off (the manual speed below is used). The tumble before the get-up is not part of this time.")]
        [Range(0f, 8f)] public float getUpTargetSeconds = 2f;
        [Tooltip("Manual clip playback speed, used only when the duration target is 0 (1 = authored speed).")]
        [Range(0.5f, 2f)] public float getUpSpeed = 1f;
        [Tooltip("Blend from the fallen (ragdoll) pose into the playing clip (s). Presentation only: it overlaps the clip.")]
        [Range(0.05f, 1.5f)] public float getUpBlendIn = 0.8f; // 0.35 s swung a hand up to 18 cm per frame face-down (measured, TNC-HAZLAB-02)
        [Tooltip("Blend from the clip's last pose into standing locomotion (s). Adds to the time without control.")]
        [Range(0.05f, 1f)] public float getUpBlendOut = 0.6f; // 0.3 s moved a hand up to 11.5 cm per frame (measured, TNC-HAZLAB-02)
        public GetUpExit getUpExit = GetUpExit.UprightReadiness;
        [Tooltip("Extra clip time after the pose is measured upright and still, before the hand-off (s). Adds to the time without control.")]
        [Range(0f, 1f)] public float getUpSettleSeconds = 0.15f;
        [Tooltip("Belly direction · up: above +this = face-up, below −this = face-down, between = side-lying (prototype blend).")]
        [Range(0.05f, 0.9f)] public float sideThreshold = 0.35f;
        [Tooltip("Steepest ground a get-up clip is played on (deg); steeper ground uses the prototype blend.")]
        [Range(0f, 40f)] public float getUpMaxSlope = 12f;
        [Tooltip("Shrinks the body spheres used for the path check (m): a larger value tolerates brushing against walls.")]
        [Range(0f, 0.1f)] public float getUpClearanceSkin = 0.02f;
        [Tooltip("How far a body part's estimated surface may dip below the ground during the clip before the clip is refused (m). " +
                 "The estimate uses generous ragdoll-sized radii, so a limb resting on the floor in the mocap reads ~3–4 cm 'below'. TEMP.")]
        [Range(0.01f, 0.2f)] public float getUpPenetrationTolerance = 0.07f;
        [Tooltip("Humanoid foot IK from the clip (keeps the feet where the source animation put them).")]
        public bool getUpFootIK = true;

        // ------------------------------------------------------------------ TNC-HAZLAB-UX-01: repeat-hit test (lab only, TEMP)

        [Header("Repeat-hit test (TNC-HAZLAB-UX-01, lab only, TEMP)")]
        [Tooltip("Real projectiles fired by 'Fire ×N' (hotkey =). Shot 1 fires at once; the rest launch after the knockdown, aimed " +
                 "at the downed body. When the body is already down, every shot aims at it.")]
        [Range(1, 5)] public int volleyShots = 3;
        [Tooltip("Time between follow-up shot LAUNCHES (s). Shots ARRIVING closer together than Health's window (iFrameSeconds below; " +
                 "production 0.5 s) are rejected by Health (no damage) unless the Distinct hits rule applies. Arrival gaps differ from " +
                 "launch spacing because the body moves and each flight takes a different time.")]
        [Range(0.05f, 2f)] public float volleySpacing = 0.6f;
        [Tooltip("Launch distance of the follow-up shots (m). Shorter = less flight time, so the moving body is easier to hit.")]
        [Range(1.5f, 12f)] public float volleyDistance = 3f;
        [Tooltip("Delay from the knockdown to the first follow-up launch (s).")]
        [Range(0f, 2f)] public float volleyFirstDelay = 0.3f;
        [Tooltip("Follow-up shots aim where the moving body will be when they arrive (hips velocity × flight time, max 2.5 m).")]
        public bool volleyLead = true;
        [Tooltip("LAB-ONLY COMPARISON, off by default. On: a distinct shot that Health rejects inside its 0.5 s i-frames while the " +
                 "body is knocked down still pushes the ragdoll with the impulse (once per shot; the shot is then removed). Health is " +
                 "not changed: no damage, the i-frames stay. Making this the default needs HCD approval.")]
        public bool pushOnIFrameRejected;

        // ------------------------------------------------------------------ TNC-F06-007: lab-only post-hit window
        [Header("Hit protection (TNC-F06-007, lab only, TEMP)")]
        [Tooltip("LAB ONLY (HCD 2026-11-16, TEMP): post-hit i-frame window, in seconds, applied to the Hazard Lab's own PlayerHealth " +
                 "while the lab runs (restored when the lab is disabled). Production stays 0.5 s (APPROVED, GDD §4.3.1) and is not " +
                 "changed by this field. Ordinary hits arriving inside it are rejected (no damage); the Distinct hits rule skips it " +
                 "only for distinct projectiles while the body is down or getting up. Runtime edits are lost on Play exit unless " +
                 "'Save to profile' is pressed.")]
        [Range(0f, 1f)] public float iFrameSeconds = 0.10f;

        [Header("Panel layout (lab UI, TNC-HAZLAB-UX-01)")]
        [Tooltip("Panel size multiplier on top of the automatic screen-height scaling (1 = designed for 1080p).")]
        [Range(0.7f, 1.6f)] public float uiScale = 1f;
        [Tooltip("Panel width at 1080p, in pixels (scaled with the screen). Capped at half the Game view so the character stays clear.")]
        [Range(480f, 960f)] public float panelWidth = 640f;

        /// <summary>The selected clip for an orientation (null when none is assigned).</summary>
        public AnimationClip GetUpClip(bool faceUp)
        {
            var list = faceUp ? faceUpClips : faceDownClips;
            if (list == null || list.Length == 0) return null;
            int i = faceUp ? faceUpVariant : faceDownVariant;
            return list[((i % list.Length) + list.Length) % list.Length];
        }
    }
}
