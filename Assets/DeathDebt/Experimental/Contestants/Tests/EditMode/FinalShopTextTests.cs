using NUnit.Framework;
using UnityEngine.UIElements;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>TNC-FINAL-001 FINAL-BUG-001 L1: the A7 shop restyle must not accumulate text, whatever the number of passes.</summary>
    public class FinalShopTextTests
    {
        const string Debt = "Choose ONE: buy a card [1] [2], repay debt [3] [4], or save [5]. Heal [H] is separate.";
        const string Cleared = "Choose ONE: buy a card [1] [2] or save [5]. Debt is cleared. Heal [H] is separate.";

        [Test] public void ThreeCardHint_AddsSuffixOnce_BothVariants()
        {
            foreach (var src in new[] { Debt, Cleared })
            {
                string once = TncA7Show.ThreeCardHint(src);
                StringAssert.Contains(TncA7Show.ThirdCardHintSuffix, once);
                Assert.AreEqual(src.Length + TncA7Show.ThirdCardHintSuffix.Length, once.Length);
                string many = once;
                for (int i = 0; i < 1000; i++) many = TncA7Show.ThreeCardHint(many);
                Assert.AreEqual(once, many, "re-applying the hint must be a no-op");
            }
        }

        [Test] public void ThreeCardHint_LeavesOtherTextAlone()
        {
            Assert.AreEqual("Choice made: X. [Enter] to continue.", TncA7Show.ThreeCardHint("Choice made: X. [Enter] to continue."));
            Assert.IsNull(TncA7Show.ThreeCardHint(null));
            Assert.AreEqual("", TncA7Show.ThreeCardHint(""));
        }

        [Test] public void ApplyShopText_500Passes_TextAndElementCountStable()
        {
            var ov = new VisualElement();
            var hint = new Label(Debt); var receipt = new Label("MINIGAME 1 · RACE · COMPLETE"); var other = new Label("Cash $1,000 · AT RISK");
            ov.Add(hint); ov.Add(receipt); ov.Add(other);
            TncA7Show.ApplyShopText(ov, "RACE 1 · ROUND ONE");
            string h1 = hint.text, r1 = receipt.text, o1 = other.text; int n1 = ov.Query<VisualElement>().ToList().Count;
            for (int i = 0; i < 500; i++) TncA7Show.ApplyShopText(ov, "RACE 1 · ROUND ONE");
            Assert.AreEqual(h1, hint.text); Assert.AreEqual(r1, receipt.text); Assert.AreEqual(o1, other.text);
            Assert.AreEqual(n1, ov.Query<VisualElement>().ToList().Count);
            Assert.AreEqual("RACE 1 · ROUND ONE · COMPLETE", receipt.text);
            // A LoopHudView refresh rewrites the source text; the next pass derives from it again (no stale growth).
            hint.text = Cleared; TncA7Show.ApplyShopText(ov, "RACE 2 · X"); TncA7Show.ApplyShopText(ov, "RACE 2 · X");
            Assert.AreEqual(TncA7Show.ThreeCardHint(Cleared), hint.text);
        }
    }
}
