using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// ART-03 world-space money panel. Read-only: shows the same cash (<see cref="RunSession.CarriedCash"/>) and debt
    /// (<see cref="EconomyService.Debt"/>) the Loop HUD shows, read from the same <see cref="RunStateMachine"/> owner.
    /// It never writes the economy, keeps no balance of its own, and defines no goal or denominator.
    /// Hidden during the ending, like the HUD money panel.
    /// </summary>
    public class WorldMoneyDisplay : MonoBehaviour
    {
        [Tooltip("Seconds between text refreshes (presentation only).")]
        [Min(0.02f)] public float refreshSeconds = 0.2f;
        [Tooltip("Character size in meters (TextMesh).")]
        public float characterSize = 0.18f;

        RunStateMachine run;
        TextMesh text;
        float next;
        string last;

        void Awake()
        {
            text = gameObject.GetComponent<TextMesh>();
            if (text == null) text = gameObject.AddComponent<TextMesh>();
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.font = font;
            text.fontSize = 64;
            text.characterSize = characterSize;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.color = new Color(1f, 0.78f, 0.3f);
            var r = gameObject.GetComponent<MeshRenderer>();
            if (r != null && font != null) r.sharedMaterial = font.material;
        }

        void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + refreshSeconds;
            if (run == null) run = FindFirstObjectByType<RunStateMachine>();
            string s = "";
            if (run != null && run.State != RunState.Ending)
            {
                long cash = run.Session != null ? run.Session.CarriedCash : 0;
                long debt = run.Economy != null ? run.Economy.Debt : Core.Profile.ProfileData.StartingDebt;
                s = $"CASH {LoopHudView.Money(cash)}\nDEBT {LoopHudView.Money(debt)}";
            }
            if (s != last) { text.text = s; last = s; }
        }
    }
}
