using System;
using System.Collections.Generic;
using DeathDebt.Core.Objectives;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-004 (pure C#, no UnityEngine): the INDIVIDUAL objective state of every contestant in the current minigame — items
    /// collected or seconds accumulated, and whether each has qualified. Shared minigame state (clock, zone location, item spawns)
    /// lives elsewhere; this ledger only answers "how far is contestant X". Contestant ids: <see cref="Human"/> for the player,
    /// the NPC's roster index (0..18) otherwise. One ledger per scene; <see cref="Begin"/> clears it for each minigame/attempt.
    /// </summary>
    public sealed class ContestantObjectiveLedger
    {
        public const int Human = -1;

        sealed class Entry
        {
            public int items;
            public double seconds;
            public bool qualified;
        }

        readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();

        /// <summary>Collection or AreaControl while a minigame is tracked; Survival = idle (nothing is credited).</summary>
        public ObjectiveType Mode { get; private set; } = ObjectiveType.Survival;
        public int RequiredItems { get; private set; } = 1;
        public double RequiredSeconds { get; private set; } = 1;
        /// <summary>Items credited this minigame, all contestants together (GD-02: the competition's throughput).</summary>
        public int Transactions { get; private set; }
        public int QualifiedCount { get; private set; }
        public bool Active => Mode == ObjectiveType.Collection || Mode == ObjectiveType.AreaControl;

        /// <summary>A contestant reached the requirement (raised once per contestant per minigame).</summary>
        public event Action<int> Qualified;

        /// <summary>Starts tracking a minigame: every contestant back to zero.</summary>
        public void Begin(ObjectiveType mode, int requiredItems, double requiredSeconds)
        {
            entries.Clear();
            Mode = mode;
            RequiredItems = Math.Max(1, requiredItems);
            RequiredSeconds = requiredSeconds > 0 ? requiredSeconds : 1;
            Transactions = 0;
            QualifiedCount = 0;
        }

        /// <summary>Stops tracking (mode end, restart). Values stay readable until the next <see cref="Begin"/>.</summary>
        public void End() { Mode = ObjectiveType.Survival; }

        Entry Get(int id)
        {
            if (!entries.TryGetValue(id, out var e)) { e = new Entry(); entries[id] = e; }
            return e;
        }

        /// <summary>Credits one collected item to <paramref name="id"/> alone. False when not a Collection minigame or (when
        /// <paramref name="refuseIfQualified"/>) the contestant has already qualified.</summary>
        public bool CreditItem(int id, bool refuseIfQualified)
        {
            if (Mode != ObjectiveType.Collection) return false;
            var e = Get(id);
            if (refuseIfQualified && e.qualified) return false;
            e.items++;
            Transactions++;
            if (!e.qualified && e.items >= RequiredItems) MarkQualified(id, e);
            return true;
        }

        /// <summary>Adds occupation seconds to <paramref name="id"/> alone (capped at the requirement). AreaControl only.</summary>
        public void AddSeconds(int id, double dt)
        {
            if (Mode != ObjectiveType.AreaControl || !(dt > 0)) return;
            var e = Get(id);
            if (e.qualified) return;
            e.seconds = Math.Min(RequiredSeconds, e.seconds + dt);
            if (e.seconds >= RequiredSeconds) MarkQualified(id, e);
        }

        void MarkQualified(int id, Entry e)
        {
            e.qualified = true;
            QualifiedCount++;
            Qualified?.Invoke(id);
        }

        public int Items(int id) => entries.TryGetValue(id, out var e) ? e.items : 0;
        public double Seconds(int id) => entries.TryGetValue(id, out var e) ? e.seconds : 0;
        public bool IsQualified(int id) => entries.TryGetValue(id, out var e) && e.qualified;

        /// <summary>0..1 progress of <paramref name="id"/> toward qualification in the current mode.</summary>
        public double Progress01(int id)
        {
            if (IsQualified(id)) return 1;
            double v = Mode == ObjectiveType.Collection ? (double)Items(id) / RequiredItems
                     : Mode == ObjectiveType.AreaControl ? Seconds(id) / RequiredSeconds : 0;
            return v < 0 ? 0 : v > 1 ? 1 : v;
        }
    }

    /// <summary>
    /// TNC-NPC-004: the HUMAN's objective for an individual Collection / Area Control minigame (installed through
    /// RunStateMachine.ObjectiveFactoryOverride). It reads the human's entry of the shared <see cref="ContestantObjectiveLedger"/>
    /// and never ends early: reaching the requirement only qualifies the human; the minigame resolves when its clock runs out —
    /// Succeeded if the human qualified, Failed (TimeExpired, the level's normal failure penalty) otherwise. Dying fails it
    /// at once (base rule). Area time is counted only while <c>humanInActiveZone()</c> is true, i.e. the human alone stands in
    /// the ACTIVE zone (never during its cooldown).
    /// </summary>
    public sealed class IndividualObjectiveEvaluator : ObjectiveEvaluatorBase
    {
        readonly ContestantObjectiveLedger ledger;
        readonly Func<bool> humanInActiveZone;
        readonly bool refuseIfQualified;

        /// <summary>Raised once, inside the tick that reaches the time limit and BEFORE the status changes, so NPC outcomes are
        /// applied while the minigame world still exists.</summary>
        public event Action<IndividualObjectiveEvaluator> TimeLimitReached;

        public IndividualObjectiveEvaluator(ObjectiveSpec spec, ContestantObjectiveLedger ledger, Func<bool> humanInActiveZone, bool refuseIfQualified)
            : base(spec)
        {
            this.ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
            this.humanInActiveZone = humanInActiveZone;
            this.refuseIfQualified = refuseIfQualified;
        }

        public ObjectiveType Mode => Spec.type;
        public double TimeLimit => Spec.timeLimitSeconds;
        public bool HumanQualified => ledger.IsQualified(ContestantObjectiveLedger.Human);
        public ContestantObjectiveLedger Ledger => ledger;

        public override double Progress01 => ledger.Progress01(ContestantObjectiveLedger.Human);

        protected override void FillProgress(ObjectiveProgress p)
        {
            if (Spec.type == ObjectiveType.Collection)
            {
                p.Collected = ledger.Items(ContestantObjectiveLedger.Human);
                p.RequiredCount = ledger.RequiredItems;
            }
            else
            {
                p.ZoneSeconds = ledger.Seconds(ContestantObjectiveLedger.Human);
                p.RequiredZoneSeconds = ledger.RequiredSeconds;
            }
        }

        public override void Tick(double dt, ObjectiveFrame frame)
        {
            if (!IsRunning || !(dt > 0)) return;
            double step = Math.Min(dt, Spec.timeLimitSeconds - Elapsed);
            if (step > 0 && Spec.type == ObjectiveType.AreaControl && humanInActiveZone != null && humanInActiveZone())
                ledger.AddSeconds(ContestantObjectiveLedger.Human, step);
            Elapsed += Math.Max(0, step);
            if (Elapsed < Spec.timeLimitSeconds) return;
            Elapsed = Spec.timeLimitSeconds;
            TimeLimitReached?.Invoke(this);
            if (HumanQualified) Succeed();
            else Fail(ObjectiveFailReason.TimeExpired);
        }

        /// <summary>The human reached an item: credited to the human only (RunStateMachine then sees Collected rise).</summary>
        public override void ReportItemCollected(string itemId)
        {
            if (IsRunning && itemId != null) ledger.CreditItem(ContestantObjectiveLedger.Human, refuseIfQualified);
        }

        protected override void OnReset() { }
    }
}
