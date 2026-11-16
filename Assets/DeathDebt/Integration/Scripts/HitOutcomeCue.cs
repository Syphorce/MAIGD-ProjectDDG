using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt.Integration
{
    /// <summary>
    /// TNC-INTEG-004 (HCD-01). Minimal readable outcome text for hazard contacts, presentation only (TEMP copy/position, not
    /// HCD-approved; F08 owns final hit presentation). Telemetry showed Half-Moon contacts are registered and deduct Health, but a
    /// shot that arrives inside the APPROVED 0.5 s post-hit immunity is ignored and, by the shared rule, flies on through the
    /// player with no flash, so it reads as "a hit that did nothing". This cue names every outcome near the screen centre:
    /// an accepted hit shows "-25 HALF-MOON" (damage and hazard name), an immunity-ignored contact shows "IMMUNE", a Guard block
    /// shows "BLOCKED". It never changes damage, immunity, hit rules or Health; it only listens to <see cref="PlayerHealth"/>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Death Debt/Integration/Hit Outcome Cue (INTEG-004)")]
    public sealed class HitOutcomeCue : MonoBehaviour
    {
        public PlayerHealth health;
        [Tooltip("The HUD document to draw on (the LoopHudView document).")]
        public UIDocument hud;
        [Tooltip("Seconds the text stays up. TEMP.")]
        [Min(0.1f)] public float showSeconds = 0.7f;
        [Tooltip("Vertical position, % of screen height. TEMP.")]
        [Range(30f, 80f)] public float topPercent = 58f;
        [Range(12, 48)] public int fontSize = 26;
        public Color hitColor = new Color(1f, 0.35f, 0.3f, 1f);
        public Color immuneColor = new Color(0.75f, 0.85f, 1f, 1f);

        Label label;
        float hideAt, lastImmuneAt = -10f;

        /// <summary>QA: cues shown per outcome this session.</summary>
        public int HitCues { get; private set; }
        public int ImmuneCues { get; private set; }
        public int BlockedCues { get; private set; }
        public string LastText => label != null ? label.text : "";
        public bool Showing => label != null && label.style.display == DisplayStyle.Flex;

        void OnEnable()
        {
            if (health == null) return;
            health.Damaged += OnDamaged;
            health.HitResolved += OnResolved;
        }

        void OnDisable()
        {
            if (health == null) return;
            health.Damaged -= OnDamaged;
            health.HitResolved -= OnResolved;
        }

        bool hazardHitPending; // HitResolved is raised before Damaged in the same call (PlayerHealth contract)

        void OnDamaged(int amount, string cause)
        {
            // Hazard and impact damage only (penalties have their own receipt text).
            if (!hazardHitPending) return;
            hazardHitPending = false;
            Show("-" + amount + " " + (cause ?? "").Replace("Cannon ", "").ToUpperInvariant(), hitColor);
            HitCues++;
        }

        void OnResolved(HitResult r, HitSource source)
        {
            hazardHitPending = false;
            if (source != HitSource.Hazard && source != HitSource.Impact) return;
            if (r.damageApplied > 0) { hazardHitPending = true; return; }
            if (r.outcome == HitOutcome.IgnoredInvulnerable)
            {
                // One shot touches several trigger boxes in the same step: one cue per 0.25 s.
                if (Time.time - lastImmuneAt < 0.25f) return;
                lastImmuneAt = Time.time;
                // While a damage number is still up (immunity follows a hit), extend it instead of replacing it.
                if (Showing && label.text.StartsWith("-") && !label.text.EndsWith("IMMUNE")) Show(label.text + "  ·  IMMUNE", hitColor);
                else Show("IMMUNE", immuneColor);
                ImmuneCues++;
            }
            else if (r.outcome == HitOutcome.AbsorbedByGuard)
            {
                Show("BLOCKED", immuneColor);
                BlockedCues++;
            }
        }

        void Show(string text, Color c)
        {
            if (!Build()) return;
            label.text = text;
            label.style.color = c;
            label.style.top = new Length(topPercent, LengthUnit.Percent);
            label.style.fontSize = fontSize;
            label.style.display = DisplayStyle.Flex;
            hideAt = Time.time + showSeconds;
        }

        void Update()
        {
            if (label != null && label.style.display == DisplayStyle.Flex && Time.time >= hideAt) label.style.display = DisplayStyle.None;
        }

        bool Build()
        {
            if (label != null && label.panel != null) return true;
            if (hud == null || hud.rootVisualElement == null) return false;
            label = new Label { name = "integ004-hit-outcome", pickingMode = PickingMode.Ignore };
            label.style.position = Position.Absolute;
            label.style.left = 0; label.style.right = 0;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.display = DisplayStyle.None;
            hud.rootVisualElement.Add(label);
            return true;
        }
    }
}
