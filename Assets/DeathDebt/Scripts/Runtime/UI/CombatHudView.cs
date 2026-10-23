using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// Greybox Health HUD (GDD Rev 2 §4.3.1, §9.1; G1_UX_Spec §1): "HP cur / max" value, bar with a damage chip and a
    /// critical-threshold notch, CRITICAL and INVULN text states (readable without colour), Guard chips, a "−N" float,
    /// a directional hit indicator, the low-intensity hit edge tint, off-screen threat arrows and QA status.
    /// Pure presentation: reads health, run, registry and comfort; never moves the camera.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class CombatHudView : MonoBehaviour
    {
        public PlayerHealth health;
        public RunStateMachine run;
        public HazardRegistry registry;
        public ComfortSettingsService comfort;
        public CameraComfortController eye;
        public PauseController pause;
        public HazardQASpawner qa;

        [Header("Hit edge feedback (GDD §8: contained, low intensity)")]
        [Range(0f, 0.3f)] public float hitEdgeOpacity = 0.15f;
        [Min(0.05f)] public float hitEdgeSeconds = 0.2f;

        [Header("Health HUD (TEMP greybox timings, G1_UX_Spec §1)")]
        [Min(0f)] public float chipHoldSeconds = 0.35f;
        [Min(0.01f)] public float chipShrinkSeconds = 0.25f;
        [Min(0.1f)] public float floatSeconds = 0.9f;
        [Min(0f)] public float floatRisePixels = 24f;
        [Min(0.1f)] public float hitDirSeconds = 0.6f;
        [Min(10f)] public float hitDirInset = 140f;

        [Header("Threat arrows")]
        [Min(10f)] public float arrowInset = 80f;
        [Range(0f, 0.2f)] public float onScreenMargin = 0.03f;

        readonly List<ThreatArrow> arrows = new List<ThreatArrow>();
        readonly List<VisualElement> guardChips = new List<VisualElement>();
        VisualElement hitEdge, threatLayer, hpBar, hpFill, hpChip, hpNotch, guardRow, floatLayer, hitDirLayer;
        Label qaStatus, hpValue, hpState, hpInvuln, hpFloat, hitDir;
        float hitEdgeTimer, chipTimer, floatTimer, hitDirTimer;
        float shownFraction = 1f, chipFraction = 1f;
        Vector3 hitDirFrom;

        void Start()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            hitEdge = root.Q("hit-edge");
            threatLayer = root.Q("threat-layer");
            qaStatus = root.Q<Label>("qa-status");
            hpValue = root.Q<Label>("hp-value");
            hpState = root.Q<Label>("hp-state");
            hpInvuln = root.Q<Label>("hp-invuln");
            hpBar = root.Q("hp-bar");
            hpFill = root.Q("hp-bar-fill");
            hpChip = root.Q("hp-bar-chip");
            hpNotch = root.Q("hp-bar-notch");
            guardRow = root.Q("guard-row");
            floatLayer = root.Q("hp-float-layer");
            hitDirLayer = root.Q("hit-dir-layer");
            hitDir = root.Q<Label>("hit-dir");
            hpFloat = new Label();
            hpFloat.AddToClassList("hp-float");
            hpFloat.pickingMode = PickingMode.Ignore;
            hpFloat.style.display = DisplayStyle.None;
            floatLayer.Add(hpFloat);

            health.HealthChanged += OnHealthChanged;
            health.GuardChanged += OnGuardChanged;
            health.Damaged += OnDamaged;
            health.Hit += OnHit;
            OnHealthChanged(health.Current, health.Max);
            OnGuardChanged(health.GuardCharges);
            chipFraction = shownFraction;
            hitEdge.style.opacity = 0f;
        }

        void OnDestroy()
        {
            if (health != null)
            {
                health.HealthChanged -= OnHealthChanged;
                health.GuardChanged -= OnGuardChanged;
                health.Damaged -= OnDamaged;
                health.Hit -= OnHit;
            }
        }

        /// <summary>The HP text currently shown (for tests and QA).</summary>
        public string HealthText => hpValue != null ? hpValue.text : "";
        public bool ShowsCritical => hpState != null && hpState.ClassListContains("hp-state--critical");
        public bool ShowsInvulnerable => hpInvuln != null && hpInvuln.ClassListContains("hp-invuln--on");

        void OnHealthChanged(int current, int max)
        {
            hpValue.text = $"HP {current} / {max}";
            shownFraction = max > 0 ? Mathf.Clamp01((float)current / max) : 0f;
            if (shownFraction > chipFraction) chipFraction = shownFraction; // heals don't leave a chip
            hpFill.style.width = Length.Percent(shownFraction * 100f);
            hpNotch.style.left = Length.Percent(health.lowHealthFraction * 100f);
            bool critical = health.IsLow;
            hpState.EnableInClassList("hp-state--critical", critical);
            hpBar.EnableInClassList("hp-bar--critical", critical);
        }

        void OnGuardChanged(int charges)
        {
            guardRow.EnableInClassList("guard-row--visible", charges > 0);
            while (guardChips.Count < health.maxGuardCharges)
            {
                var chip = new VisualElement { pickingMode = PickingMode.Ignore };
                chip.AddToClassList("guard-chip");
                guardRow.Add(chip);
                guardChips.Add(chip);
            }
            for (int i = 0; i < guardChips.Count; i++) guardChips[i].EnableInClassList("guard-chip--full", i < charges);
        }

        void OnDamaged(int amount, string cause)
        {
            hpFloat.text = $"−{amount}";
            hpFloat.style.display = DisplayStyle.Flex;
            floatTimer = floatSeconds;
            chipTimer = comfort.ReduceMotion ? 0f : chipHoldSeconds + chipShrinkSeconds;
            if (comfort.ReduceMotion) chipFraction = shownFraction;
        }

        void OnHit(HazardDefinition _)
        {
            if (comfort.HitEdgeFeedback) hitEdgeTimer = hitEdgeSeconds;
            if (health.LastHitFrom.HasValue)
            {
                hitDirFrom = health.LastHitFrom.Value;
                hitDirTimer = hitDirSeconds;
            }
        }

        void Update()
        {
            hitEdgeTimer = Mathf.Max(0f, hitEdgeTimer - Time.deltaTime);
            hitEdge.style.opacity = hitEdgeOpacity * Mathf.Clamp01(hitEdgeTimer / hitEdgeSeconds);
            UpdateHealthEffects();
            UpdateArrows();
            UpdateQaStatus();
        }

        void UpdateHealthEffects()
        {
            // Invulnerability: outline + INVULN text for the real window; the outline fades once (static with reduced motion).
            bool immune = health.IsImmune && !health.IsDefeated;
            hpInvuln.EnableInClassList("hp-invuln--on", immune);
            hpBar.EnableInClassList("hp-bar--invuln", immune);
            if (immune && !comfort.ReduceMotion)
                hpBar.style.borderTopColor = hpBar.style.borderBottomColor = hpBar.style.borderLeftColor = hpBar.style.borderRightColor =
                    new Color(1f, 1f, 1f, 0.35f + 0.65f * Mathf.Clamp01(health.ImmuneRemaining / Mathf.Max(0.01f, health.invulnerabilitySeconds)));
            else
                hpBar.style.borderTopColor = hpBar.style.borderBottomColor = hpBar.style.borderLeftColor = hpBar.style.borderRightColor = StyleKeyword.Null;

            // Damage chip: holds, then shrinks to the current fill.
            chipTimer = Mathf.Max(0f, chipTimer - Time.deltaTime);
            if (chipTimer < chipShrinkSeconds) chipFraction = Mathf.Lerp(shownFraction, chipFraction, chipTimer / chipShrinkSeconds);
            hpChip.style.width = Length.Percent(Mathf.Max(chipFraction, shownFraction) * 100f);

            // "−N" float rises (static with reduced motion), then hides.
            floatTimer = Mathf.Max(0f, floatTimer - Time.deltaTime);
            if (floatTimer <= 0f) hpFloat.style.display = DisplayStyle.None;
            else
            {
                float k = 1f - floatTimer / floatSeconds;
                hpFloat.style.top = comfort.ReduceMotion ? 20f : 30f - floatRisePixels * k;
                hpFloat.style.left = 8f;
                hpFloat.style.opacity = comfort.ReduceMotion ? 1f : 1f - k * k;
            }

            // Directional hit chevron: points from screen centre toward the contact, relative to facing (yaw only).
            hitDirTimer = Mathf.Max(0f, hitDirTimer - Time.deltaTime);
            var size = hitDirLayer.contentRect.size;
            if (hitDirTimer <= 0f || size.x <= 0f || eye == null) { hitDir.style.opacity = 0f; return; }
            var cam = eye.Camera.transform;
            var local = Quaternion.Inverse(Quaternion.Euler(0f, cam.eulerAngles.y, 0f)) * (hitDirFrom - cam.position);
            float theta = Mathf.Atan2(local.x, local.z);
            float halfW = size.x * 0.5f - hitDirInset, halfH = size.y * 0.5f - hitDirInset;
            hitDir.style.left = size.x * 0.5f + Mathf.Sin(theta) * halfW - 36f;
            hitDir.style.top = size.y * 0.5f - Mathf.Cos(theta) * halfH - 36f;
            hitDir.style.rotate = new Rotate(Angle.Degrees(theta * Mathf.Rad2Deg));
            hitDir.style.opacity = 0.85f * Mathf.Clamp01(hitDirTimer / hitDirSeconds);
        }

        void UpdateArrows()
        {
            int used = 0;
            bool inPlay = run == null || run.State == RunState.Ready || run.State == RunState.Wave;
            bool show = comfort.ThreatArrows && inPlay && !(pause != null && pause.IsPaused);
            if (show)
            {
                var cam = eye.Camera;
                var size = threatLayer.contentRect.size;
                foreach (var w in registry.ActiveWarnings) Place(cam, size, w.transform.position, w.Definition, ref used);
                foreach (var h in registry.ActiveHazards) Place(cam, size, h.transform.position, h.definition, ref used);
            }
            for (int i = used; i < arrows.Count; i++) arrows[i].style.display = DisplayStyle.None;
        }

        void Place(Camera cam, Vector2 size, Vector3 world, HazardDefinition def, ref int used)
        {
            var vp = cam.WorldToViewportPoint(world);
            bool onScreen = vp.z > 0f && vp.x > onScreenMargin && vp.x < 1f - onScreenMargin
                            && vp.y > onScreenMargin && vp.y < 1f - onScreenMargin;
            if (onScreen || size.x <= 0f) return;

            // Bearing relative to where the player is facing (yaw only), so pitch never flips arrows.
            var yaw = Quaternion.Euler(0f, cam.transform.eulerAngles.y, 0f);
            var local = Quaternion.Inverse(yaw) * (world - cam.transform.position);
            float theta = Mathf.Atan2(local.x, local.z);

            if (used == arrows.Count)
            {
                var a = new ThreatArrow();
                threatLayer.Add(a);
                arrows.Add(a);
            }
            var arrow = arrows[used++];
            arrow.Set(def.kind, def.color, theta * Mathf.Rad2Deg);
            arrow.style.display = DisplayStyle.Flex;
            float halfW = size.x * 0.5f - arrowInset, halfH = size.y * 0.5f - arrowInset;
            float aw = arrow.resolvedStyle.width > 0 ? arrow.resolvedStyle.width : 48f;
            arrow.style.left = size.x * 0.5f + Mathf.Sin(theta) * halfW - aw * 0.5f;
            arrow.style.top = size.y * 0.5f - Mathf.Cos(theta) * halfH - aw * 0.5f;
            arrow.style.rotate = new Rotate(Angle.Degrees(theta * Mathf.Rad2Deg));
        }

        void UpdateQaStatus()
        {
            bool on = qa != null && qa.enabled;
            qaStatus.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (!on) return;
            qaStatus.text = $"QA  F1 Cube · F2 Half-Moon · F3 Cone · F4 trickle {(qa.TrickleOn ? "ON" : "off")} · F5 invulnerable {(health.Invulnerable ? "ON" : "off")}" +
                            $" · F6 end wave · F7 short waves {(qa.ShortWaves ? "ON" : "off")}";
        }
    }
}
