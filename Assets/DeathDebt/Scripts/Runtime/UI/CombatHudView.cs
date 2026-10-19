using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// Hearts/shield meter, low-intensity hit edge feedback, off-screen threat arrows, defeat results and QA status
    /// (GDD v1.1 §3.1, §6.1, §8). Pure presentation: reads health, defeat, registry and comfort; never moves the camera.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class CombatHudView : MonoBehaviour
    {
        public PlayerHealthAndShield health;
        public DefeatController defeat;
        public HazardRegistry registry;
        public ComfortSettingsService comfort;
        public CameraComfortController eye;
        public PauseController pause;
        public HazardQASpawner qa;

        [Header("Hit edge feedback (GDD §8: contained, low intensity)")]
        [Range(0f, 0.3f)] public float hitEdgeOpacity = 0.15f;
        [Min(0.05f)] public float hitEdgeSeconds = 0.2f;

        [Header("Threat arrows")]
        [Min(10f)] public float arrowInset = 80f;
        [Range(0f, 0.2f)] public float onScreenMargin = 0.03f;

        readonly List<HeartIcon> hearts = new List<HeartIcon>();
        readonly List<ThreatArrow> arrows = new List<ThreatArrow>();
        VisualElement heartsRow, shieldRow, hitEdge, threatLayer, defeatOverlay;
        Label heartsCount, finalHit, survived, qaStatus;
        float hitEdgeTimer;

        void Start()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            heartsRow = root.Q("hearts-row");
            shieldRow = root.Q("shield-row");
            heartsCount = root.Q<Label>("hearts-count");
            hitEdge = root.Q("hit-edge");
            threatLayer = root.Q("threat-layer");
            defeatOverlay = root.Q("defeat-overlay");
            finalHit = root.Q<Label>("final-hit");
            survived = root.Q<Label>("survived");
            qaStatus = root.Q<Label>("qa-status");
            root.Q<Button>("retry-button").clicked += defeat.Retry;

            for (int i = 0; i < health.maxHearts; i++)
            {
                var icon = new HeartIcon();
                heartsRow.Add(icon);
                hearts.Add(icon);
            }

            health.HeartsChanged += OnHeartsChanged;
            health.ShieldChanged += OnShieldChanged;
            health.Hit += OnHit;
            defeat.ResultsChanged += OnResultsChanged;
            OnHeartsChanged(health.Hearts);
            OnShieldChanged(health.ShieldCharges);
            OnResultsChanged(defeat.IsShowingResults);
            hitEdge.style.opacity = 0f;
        }

        void OnDestroy()
        {
            if (health != null)
            {
                health.HeartsChanged -= OnHeartsChanged;
                health.ShieldChanged -= OnShieldChanged;
                health.Hit -= OnHit;
            }
            if (defeat != null) defeat.ResultsChanged -= OnResultsChanged;
        }

        void OnHeartsChanged(int count)
        {
            for (int i = 0; i < hearts.Count; i++) hearts[i].Filled = i < count;
            heartsCount.text = $"{count}/{health.maxHearts}";
        }

        void OnShieldChanged(int charges)
        {
            shieldRow.Clear();
            for (int i = 0; i < charges; i++) shieldRow.Add(new ShieldIcon());
        }

        void OnHit(HazardDefinition _)
        {
            if (comfort.HitEdgeFeedback) hitEdgeTimer = hitEdgeSeconds;
        }

        void OnResultsChanged(bool showing)
        {
            defeatOverlay.style.display = showing ? DisplayStyle.Flex : DisplayStyle.None;
            if (!showing) return;
            finalHit.text = defeat.FinalHazard != null ? $"Final hit: {defeat.FinalHazard.displayName}" : "Final hit: —";
            survived.text = $"Survived {defeat.AttemptSeconds:0.0} s";
        }

        void Update()
        {
            hitEdgeTimer = Mathf.Max(0f, hitEdgeTimer - Time.deltaTime);
            hitEdge.style.opacity = hitEdgeOpacity * Mathf.Clamp01(hitEdgeTimer / hitEdgeSeconds);
            UpdateArrows();
            UpdateQaStatus();
        }

        void UpdateArrows()
        {
            int used = 0;
            bool show = comfort.ThreatArrows && !defeat.IsShowingResults && !(pause != null && pause.IsPaused);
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
            qaStatus.text = $"QA  F1 Cube · F2 Half-Moon · F3 Cone · F4 trickle {(qa.TrickleOn ? "ON" : "off")} · F5 invulnerable {(health.Invulnerable ? "ON" : "off")}";
        }
    }
}
