using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// GDD §3.4 narrative minimum (ART-03 pre-playtest closure): creates the DRAFT beat content asset (never overwrites an
    /// existing one, so edited text survives) and wires a <see cref="NarrativeDirector"/> onto the scene's meta UI.
    /// Every line is DRAFT / [PLACEHOLDER]: §3.2.2 says no Host line is approved. Amounts come from the game ({tokens}).
    /// </summary>
    public static class NarrativeContentBuilder
    {
        public const string AssetPath = "Assets/DeathDebt/Settings/Narrative_Beats_DRAFT.asset";
        const string Draft = "DRAFT [PLACEHOLDER] - HCD approval required (GDD §3.2.2: no line is approved)";

        [MenuItem("Death Debt/ART-03/Create Draft Narrative Beats + Wire Into Active Scene")]
        public static void CreateAndWire()
        {
            var set = CreateMissing();
            var view = Object.FindFirstObjectByType<MetaFlowView>();
            var run = Object.FindFirstObjectByType<RunStateMachine>();
            if (view == null || run == null) { Debug.LogError("[Narrative] The active scene has no MetaFlowView / RunStateMachine."); return; }
            var d = view.GetComponent<NarrativeDirector>();
            if (d == null) d = Undo.AddComponent<NarrativeDirector>(view.gameObject);
            Undo.RecordObject(d, "Wire narrative");
            d.run = run;
            d.view = view;
            d.beats = set;
            EditorUtility.SetDirty(d);
            EditorSceneManager.MarkSceneDirty(view.gameObject.scene);
            Debug.Log($"[Narrative] wired {set.beats.Count} draft beats into '{view.gameObject.scene.name}' on '{view.name}'.");
        }

        public static NarrativeBeatSet CreateMissing()
        {
            var set = AssetDatabase.LoadAssetAtPath<NarrativeBeatSet>(AssetPath);
            if (set != null) return set;
            set = ScriptableObject.CreateInstance<NarrativeBeatSet>();
            set.beats = DraftBeats();
            AssetDatabase.CreateAsset(set, AssetPath);
            AssetDatabase.SaveAssets();
            return set;
        }

        static NarrativeBeatSet.Card C(string speaker, string text) => new NarrativeBeatSet.Card { speaker = speaker, text = text };

        static NarrativeBeatSet.Beat B(string id, NarrativeTrigger t, HostFace face, bool once, params NarrativeBeatSet.Card[] cards) =>
            new NarrativeBeatSet.Beat { id = id, trigger = t, face = face, oncePerProfile = once, reviewStatus = Draft, cards = new List<NarrativeBeatSet.Card>(cards) };

        static List<NarrativeBeatSet.Beat> DraftBeats() => new List<NarrativeBeatSet.Beat>
        {
            B("TNC.INTRO.001", NarrativeTrigger.FirstLaunch, HostFace.Public, true,
                C("", "You bet everything you had. Then everything you could borrow. You lost it all."),
                C("", "Your debt: {debt}. The lender sold your contract to the show."),
                C("HOST", "Welcome, contestant! Survive the games. Earn your way out. The whole world is watching!")),
            B("TNC.EPISODE.001", NarrativeTrigger.RunStart, HostFace.Public, false,
                C("HOST", "Lights up! Our contestants take the floor. Tonight's Competition: {competition}!")), // TNC-A7 slide 2 (HCD): was "Tonight's debt: {debt}"
            B("TNC.PAYOUT.RECEIPT.001", NarrativeTrigger.FirstPayout, HostFace.Public, true,
                C("HOST", "A fine opening! Give our contestant a hand!"),
                C("", "Payout {payout}. The House takes {deduction} automatically toward your debt. You carry {kept}.")),
            B("TNC.INTERMISSION.RULES.001", NarrativeTrigger.FirstIntermission, HostFace.Private, true,
                C("", "Between games the cameras cut away. Choose one: BUY a card, REPAY debt, or SAVE your cash."),
                C("", "HEAL is separate: it costs carried cash and restores health."),
                C("HOST", "Take your time. The next game will not.")),
            B("TNC.OBJECTIVE.FAIL.001", NarrativeTrigger.ObjectiveFailed, HostFace.Public, false,
                C("HOST", "Ooh, so close! The objective was not met."),
                C("", "Penalty: {penaltyCash} taken from carried cash, {penaltyHp} health.")),
            B("TNC.FAILURE.001", NarrativeTrigger.RunDeath, HostFace.Narration, false,
                C("", "Run over. Carried cash lost: {forfeited}. Payments already made to the debt stay paid. Debt: {debt}.")),
            B("TNC.NORMAL.VICTORY.001", NarrativeTrigger.NormalVictory, HostFace.Private, false,
                C("", "Path complete. Banked {banked} to your wallet. Debt: {debt}."),
                C("HOST", "Your winnings are safe. For tonight.")),
            B("TNC.FINALE.UNLOCK.001", NarrativeTrigger.DebtZero, HostFace.Private, true,
                C("", "Debt: {debt}. The ledger says you owe nothing."),
                C("HOST", "The debt is settled. One final challenge remains.")),
            B("TNC.FINALE.OFFER.001", NarrativeTrigger.FinaleOffer, HostFace.Public, false,
                C("HOST", "The Final Gauntlet is ready! Enter now, or not yet. Win it, and you walk free.")),
            B("TNC.FINALE.LOST.001", NarrativeTrigger.FinaleLost, HostFace.Public, false,
                C("HOST", "Not tonight! The Final Gauntlet stays unlocked."),
                C("", "Complete another normal path and the offer returns.")),
        };
    }
}
