using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-REWARD-CHEST, DEMO ONLY. When <see cref="CourseRun"/> posts a result that granted the bonus, the chest
    /// appears, its lid opens and the reward line is written to <see cref="CourseRun.RewardText"/> for the result
    /// panel. It never writes to a profile, the economy or the card system; the power-up is a name drawn for display.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CourseRewardChest : CoursePiece
    {
        [Header("Visual")]
        [Tooltip("The chest model: a CHILD of this object. Hidden until the bonus is earned.")]
        public GameObject chestVisual;
        [Tooltip("Optional lid transform. It swings open from its authored (closed) rotation.")]
        public Transform lid;
        [Tooltip("Rotation (degrees) added to the lid's closed local rotation when fully open.")]
        public Vector3 lidOpenEuler = new Vector3(-70f, 0f, 0f);
        [Tooltip("Seconds the lid takes to open (TEMP). 0 = opens instantly. Safe 0-2.")]
        public float openSeconds = 0.6f;

        [Header("Reward text (DEMO: shown only, never saved or granted)")]
        [Tooltip("Cards the power-up NAME is drawn from (display only). Empty = the text says 'one power-up' without a name.")]
        public CardDefinition[] powerUpPool;
        [Tooltip("Appended to the reward line so nobody mistakes it for a saved reward. Plain ASCII only (HUD font).")]
        public string demoSuffix = "(DEMO - not saved)";

        // Seed mix from the spec: the same run (door seed + run number) always names the same power-up.
        const int SeedMultiplier = 31;
        // Multiplier CourseRun itself uses when it has no ruleset.
        const decimal FallbackMultiplier = 2m;

        CourseRun subscribedRun;
        Quaternion lidClosed;
        bool lidCaptured;
        bool opening;
        float openElapsed;
        bool warnedPersistent;

        // ---- QA ------------------------------------------------------------------------------------
        public int Grants { get; private set; }
        public bool Shown { get; private set; }
        public string LastRewardText { get; private set; }
        public string LastPowerUpName { get; private set; }

        void Awake()
        {
            CaptureLid();
            Hide();
        }

        protected override void OnCourseInitialize()
        {
            if (!ReferenceEquals(subscribedRun, null) && subscribedRun == Run) return;
            Unsubscribe();
            if (Run == null) return;
            Run.ResultPosted += OnResultPosted;
            subscribedRun = Run;
        }

        void OnDestroy()
        {
            Unsubscribe();
        }

        void Unsubscribe()
        {
            // ReferenceEquals: the run may already be destroyed, but its managed event still holds our handler.
            if (!ReferenceEquals(subscribedRun, null)) subscribedRun.ResultPosted -= OnResultPosted;
            subscribedRun = null;
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            Hide();
            if (scope != CourseResetScope.FullRestart) return;
            Grants = 0;
            LastRewardText = null;
            LastPowerUpName = null;
        }

        // The reward is shown on the result screen, where CourseRun has already paused the pieces, so this piece
        // deliberately ignores PieceActive.
        void OnResultPosted(CourseResult result, bool grantedNow)
        {
            if (!grantedNow) return;

            string powerUp = PickPowerUpName(result);
            string text = "Bonus earned: " + MultiplierText() + "x level cash ("
                          + result.bonusCash.ToString(CultureInfo.InvariantCulture) + ") + one power-up"
                          + (powerUp != null ? ": " + powerUp : "")
                          + (string.IsNullOrEmpty(demoSuffix) ? "" : " " + demoSuffix);
            text = Ascii(text);

            if (Run != null) Run.RewardText = text;
            LastRewardText = text;
            LastPowerUpName = powerUp;
            Grants++;
            Show();

            if (!warnedPersistent && Run != null && Run.ruleset != null && !Run.ruleset.demoRewardOnly)
            {
                warnedPersistent = true;
                Debug.LogWarning("[CourseRewardChest] " + name + ": the ruleset asks for a persistent reward, which is not implemented in this build. The reward is shown as DEMO only.", this);
            }
        }

        string MultiplierText()
        {
            decimal m = Run != null && Run.ruleset != null ? Run.ruleset.BonusMultiplierDecimal : FallbackMultiplier;
            return m.ToString(CultureInfo.InvariantCulture);
        }

        string PickPowerUpName(CourseResult result)
        {
            if (powerUpPool == null) return null;
            var valid = new List<CardDefinition>(powerUpPool.Length);
            foreach (var card in powerUpPool) if (card != null) valid.Add(card);
            if (valid.Count == 0) return null;
            var rng = new DeterministicRng(result.doorSeed * SeedMultiplier + result.runIndex);
            var pick = valid[rng.Range(valid.Count)];
            return Ascii(string.IsNullOrEmpty(pick.displayName) ? pick.name : pick.displayName);
        }

        // ---- Visual --------------------------------------------------------------------------------
        void Update()
        {
            if (!opening) return;
            openElapsed += Time.deltaTime;
            float t = openSeconds > 0f ? Mathf.Clamp01(openElapsed / openSeconds) : 1f;
            SetLid(t);
            if (t >= 1f) opening = false;
        }

        void Show()
        {
            if (chestVisual != null) chestVisual.SetActive(true);
            Shown = true;
            openElapsed = 0f;
            opening = true;
            SetLid(openSeconds > 0f ? 0f : 1f);
        }

        void Hide()
        {
            opening = false;
            openElapsed = 0f;
            SetLid(0f);
            if (chestVisual != null) chestVisual.SetActive(false);
            Shown = false;
        }

        void CaptureLid()
        {
            if (lidCaptured || lid == null) return;
            lidClosed = lid.localRotation;
            lidCaptured = true;
        }

        void SetLid(float t01)
        {
            if (lid == null) return;
            CaptureLid();
            // Scaling the Euler offset (not slerping) keeps the swing direction for any authored angle.
            lid.localRotation = lidClosed * Quaternion.Euler(lidOpenEuler * Mathf.SmoothStep(0f, 1f, t01));
        }

        static string Ascii(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            // The HUD font only guarantees printable ASCII (space .. tilde).
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s) sb.Append(ch >= ' ' && ch <= '~' ? ch : '?');
            return sb.ToString();
        }

        public override string ValidateConfiguration()
        {
            if (chestVisual == null) return "reward chest has no chestVisual";
            if (chestVisual == gameObject || transform.IsChildOf(chestVisual.transform))
                return "reward chest chestVisual must be a child of the chest piece, not the piece or its parent";
            if (openSeconds < 0f) return "reward chest openSeconds must be >= 0";
            return null;
        }
    }
}
