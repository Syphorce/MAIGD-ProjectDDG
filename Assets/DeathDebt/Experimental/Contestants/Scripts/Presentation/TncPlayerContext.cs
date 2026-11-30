using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>TNC-FINAL-001 A04: what the HUMAN player is doing right now (not the global competition state).</summary>
    public enum PlayerContext
    {
        /// <summary>No authority is driving the context (labs, legacy scenes): every presenter keeps its pre-A04 behaviour.</summary>
        Unknown = 0,
        Menu,
        /// <summary>Race intro / countdown (the race has not started for the human yet).</summary>
        Intro,
        /// <summary>The human is racing a course (module introductions and collapse warnings belong here).</summary>
        Race,
        /// <summary>The human has qualified and is at the finish / in the Treasure Dig while NPCs may still be racing.</summary>
        TreasureDig,
        /// <summary>The race resolved (results banner) before the shop.</summary>
        RaceComplete,
        Shop,
        FinalGauntlet,
        Victory,
        Defeat,
        Results,
    }

    /// <summary>What a presentation element belongs to (A04): which contexts may show it.</summary>
    public enum PresentationScope
    {
        /// <summary>Always relevant to the human (their own events: "YOU fell…", payouts).</summary>
        Any = 0,
        /// <summary>Race-only information for a human who is still racing (collapse warnings, GO!, NPC qualifications, timeouts).</summary>
        Race,
        /// <summary>Treasure Dig information (dig open, treasure found).</summary>
        Dig,
    }

    /// <summary>
    /// TNC-FINAL-001 Addendum A04: the single authority for the human player's presentation context. Presenters ask it whether
    /// something is still relevant, and listen to <see cref="Changed"/> to clear what belonged to the previous context. Every change
    /// bumps <see cref="ContextId"/>; anything queued or delayed under an older id is stale and must not be shown
    /// (<see cref="IsStale"/>). A new run bumps <see cref="RunEpoch"/>. The context is derived from the run state, the finale and the
    /// HUMAN's qualification only: NPC progress and the global race clock never change it (the human can be digging while NPCs race).
    /// Driven by <see cref="TncA7Show"/> (the production A7 path). Without a driver it stays <see cref="PlayerContext.Unknown"/> and
    /// every query answers "legacy behaviour" (labs and older scenes are unchanged). Pure C# apart from the log line.
    /// </summary>
    public static class TncPlayerContext
    {
        public static PlayerContext Current { get; private set; }
        /// <summary>Bumped on every context change.</summary>
        public static int ContextId { get; private set; }
        /// <summary>Bumped on every new run (and race restart).</summary>
        public static int RunEpoch { get; private set; }
        /// <summary>The stage (minigame index) the current context belongs to; -1 when none.</summary>
        public static int StageIndex { get; private set; } = -1;
        /// <summary>(previous, next). Raised after <see cref="Current"/> / <see cref="ContextId"/> changed. (previous == next) means a
        /// new run began (<see cref="BeginRun"/>).</summary>
        public static event Action<PlayerContext, PlayerContext> Changed;
        /// <summary>QA: the last context changes, newest last (at most 64).</summary>
        public static readonly List<string> History = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { ResetForTests(); }

        /// <summary>Back to Unknown with fresh counters (tests; domain reload).</summary>
        public static void ResetForTests()
        {
            Current = PlayerContext.Unknown; ContextId = 0; RunEpoch = 0; StageIndex = -1; Changed = null; History.Clear();
        }

        /// <summary>True when an authority drives the context.</summary>
        public static bool Driven => Current != PlayerContext.Unknown;

        /// <summary>Is the human racing (or is there no authority, so legacy behaviour applies)?</summary>
        public static bool HumanRacing => Current == PlayerContext.Unknown || Current == PlayerContext.Race;

        /// <summary>Has the human left the race it was introduced in (dig, results, shop, finale, end screens)? False while Unknown,
        /// Menu, Intro or Race.</summary>
        public static bool RaceConcludedForHuman =>
            Current == PlayerContext.TreasureDig || Current == PlayerContext.RaceComplete || Current == PlayerContext.Shop ||
            Current == PlayerContext.FinalGauntlet || Current == PlayerContext.Victory || Current == PlayerContext.Defeat ||
            Current == PlayerContext.Results;

        /// <summary>May an element of <paramref name="scope"/> be shown in the current context?</summary>
        public static bool Allows(PresentationScope scope) => Allows(Current, scope);

        public static bool Allows(PlayerContext ctx, PresentationScope scope)
        {
            if (ctx == PlayerContext.Unknown || scope == PresentationScope.Any) return true;
            if (scope == PresentationScope.Race) return ctx == PlayerContext.Race || ctx == PlayerContext.Intro;
            if (scope == PresentationScope.Dig) return ctx == PlayerContext.TreasureDig;
            return true;
        }

        /// <summary>Something captured <paramref name="contextId"/> earlier: is the context it belonged to over?</summary>
        public static bool IsStale(int contextId) => Driven && contextId != ContextId;

        /// <summary>
        /// The context for a run state. <paramref name="inFinale"/>: the Final Gauntlet is being played (intro or live);
        /// <paramref name="humanQualified"/>: the human finished the current course (dig / safe zone); <paramref name="finaleResolved"/>:
        /// the finale has a result (its resolve banner belongs to the results).
        /// </summary>
        public static PlayerContext Derive(RunState state, bool inFinale, bool humanQualified, bool finaleResolved)
            => Derive(state, inFinale, humanQualified, finaleResolved, false);

        /// <summary>
        /// RC5 (QA-UI3 D-UI3-01): <paramref name="afterFinalShop"/> = the final shop has been left. The run passes through Resolve once
        /// more to bank the victory; that moment belongs to the victory, never to Race 3 (its header flashed back for one frame).
        /// </summary>
        public static PlayerContext Derive(RunState state, bool inFinale, bool humanQualified, bool finaleResolved, bool afterFinalShop)
        {
            switch (state)
            {
                case RunState.Resolve when afterFinalShop && !inFinale && !finaleResolved: return PlayerContext.Victory;
                case RunState.Ready: return PlayerContext.Menu;
                case RunState.Intro: return inFinale ? PlayerContext.FinalGauntlet : PlayerContext.Intro;
                case RunState.Wave: return inFinale ? PlayerContext.FinalGauntlet : humanQualified ? PlayerContext.TreasureDig : PlayerContext.Race;
                case RunState.Resolve: return inFinale || finaleResolved ? PlayerContext.Results : PlayerContext.RaceComplete;
                case RunState.Intermission: return PlayerContext.Shop;
                case RunState.Victory: return PlayerContext.Victory;
                case RunState.Defeat: return PlayerContext.Defeat;
                case RunState.FinaleResult: case RunState.Ending: return PlayerContext.Results;
                case RunState.Cards: return PlayerContext.Shop;
                default: return PlayerContext.Unknown;
            }
        }

        /// <summary>Sets the context (no-op when unchanged). Returns true when it changed.</summary>
        public static bool Set(PlayerContext next, int stageIndex)
        {
            if (next == Current) { StageIndex = stageIndex; return false; } // same activity: no change event (from == to is reserved for BeginRun)
            var prev = Current;
            Current = next; StageIndex = stageIndex; ContextId++;
            History.Add($"{Time.unscaledTime:0.00} #{ContextId} {prev} -> {next} (stage {stageIndex}, run {RunEpoch})");
            if (History.Count > 64) History.RemoveAt(0);
            Changed?.Invoke(prev, next);
            return true;
        }

        /// <summary>A new run (or race restart) begins: everything from the previous run is stale.</summary>
        public static void BeginRun()
        {
            RunEpoch++;
            ContextId++;
            History.Add($"{Time.unscaledTime:0.00} run {RunEpoch} begins (#{ContextId})");
            if (History.Count > 64) History.RemoveAt(0);
            Changed?.Invoke(Current, Current);
        }

        /// <summary>The authority stopped (scene unload / director disabled): back to legacy behaviour.</summary>
        public static void Release()
        {
            if (Current == PlayerContext.Unknown) return;
            Set(PlayerContext.Unknown, -1);
        }
    }

    /// <summary>
    /// TNC-FINAL-001 A04: the one-time module introduction state shared by every module-title renderer (world sign
    /// <see cref="TncModuleTitle"/> and the HUD banner in <see cref="TncA7Show"/>), so they always agree. Per run (reset with
    /// <see cref="TncModuleTitleHub.Epoch"/>): Unvisited → Introducing → Consumed (sticky). When the human's race is over
    /// (<see cref="TncPlayerContext.RaceConcludedForHuman"/>) nothing may be introduced and every introduction still running ends.
    /// </summary>
    public static class TncModulePresentation
    {
        public enum Intro { Unvisited = 0, Introducing = 1, Consumed = 2 }

        static readonly Dictionary<int, Intro> states = new Dictionary<int, Intro>();
        static int epoch = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { states.Clear(); epoch = -1; }

        // A new run resets the shared state through EITHER signal: the title hub's epoch (RunStarted / Restarted, bound by the world
        // signs) or the context authority's run epoch (bound by TncA7Show), so a course without world signs still resets.
        static int Epoch => TncModuleTitleHub.Epoch * 7919 + TncPlayerContext.RunEpoch;

        static void Sync()
        {
            if (epoch == Epoch) return;
            epoch = Epoch;
            states.Clear();
        }

        static int Key(UnityEngine.Object module) => module != null ? module.GetInstanceID() : 0;

        public static Intro Get(UnityEngine.Object module)
        {
            Sync();
            return module != null && states.TryGetValue(Key(module), out var s) ? s : Intro.Unvisited;
        }

        /// <summary>May this module be introduced now (never consumed this run, and the human is racing)?</summary>
        public static bool MayIntroduce(UnityEngine.Object module) => module != null && Get(module) != Intro.Consumed && TncPlayerContext.HumanRacing;

        public static void MarkIntroducing(UnityEngine.Object module)
        {
            if (module == null) return;
            Sync();
            if (Get(module) == Intro.Unvisited) states[Key(module)] = Intro.Introducing;
        }

        public static void MarkConsumed(UnityEngine.Object module)
        {
            if (module == null) return;
            Sync();
            states[Key(module)] = Intro.Consumed;
        }

        /// <summary>QA: how many modules are introducing / consumed this run.</summary>
        public static int Count(Intro s) { Sync(); int n = 0; foreach (var v in states.Values) if (v == s) n++; return n; }
    }
}
