namespace TizenAmbilight
{
    static partial class Ambilight
    {
        // ---- progressive backoff for the ON-but-failing case ----
        // When the panel reports ON but captures keep failing, hammering a fixed 200 ms only makes
        // the burst worse. Step the pause up and reset it on the first usable frame:
        //     200 -> 500 -> 1000 -> 2000 ms, capped at the last entry.
        static readonly int[] FailBackoffLadderMs = { FailSleepMs, 500, 1000, 2000 };

        /// <summary>The sleep the loop should use right now for a frame-less iteration (ON path).</summary>
        static int BackoffSleep(Stats st)
        {
            long i = st.BackoffStep;
            if (i < 0) i = 0;
            if (i >= FailBackoffLadderMs.Length) i = FailBackoffLadderMs.Length - 1;
            return FailBackoffLadderMs[(int)i];
        }

        /// <summary>Step one rung down the ladder after a frame-less iteration (capped).</summary>
        static void BackoffAdvance(Stats st)
        {
            if (st.BackoffStep < FailBackoffLadderMs.Length - 1) st.BackoffStep++;
        }
    }
}
