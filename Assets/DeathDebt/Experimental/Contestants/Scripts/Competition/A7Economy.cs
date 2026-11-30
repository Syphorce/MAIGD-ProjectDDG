namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 (slide 8): the human's run-scoped economy boosts bought as intermission cards (Cash Boost, Treasure Boost, Contract Boost).
    /// Pure data; written by the card effect application, read where each payout is credited (cash pickup, chest claim, Contract bonus).
    /// Reset at every new run. Values TEMP (see the card assets).
    /// </summary>
    public static class A7Economy
    {
        public static readonly CardEconomyModifiers Human = new CardEconomyModifiers();
        public static void ResetForRun() => Human.Reset();
    }
}
