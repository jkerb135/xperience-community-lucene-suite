using System.Diagnostics;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Measures code for timing tests so that other work on a busy machine distorts the result as little as possible.</summary>
internal static class Benchmark
{
    /// <summary>
    /// Runs <paramref name="round"/> several times and returns its lowest result: a busy machine slows a round down, never speeds one up.
    /// Each round starts after a full garbage collection and runs with the calling thread at the highest priority, which is restored afterwards.
    /// </summary>
    /// <param name="rounds">How many rounds to run.</param>
    /// <param name="round">One measurement, in milliseconds.</param>
    /// <returns>The lowest measurement.</returns>
    public static double BestOf(int rounds, Func<double> round)
    {
        var thread = Thread.CurrentThread;
        var priority = thread.Priority;
        thread.Priority = ThreadPriority.Highest;
        try
        {
            return Enumerable.Range(0, rounds).Min(_ =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                return round();
            });
        }
        finally
        {
            thread.Priority = priority;
        }
    }

    /// <summary>Times <paramref name="action"/> over many runs, after warm-up runs that are not timed.</summary>
    /// <param name="action">The code to time.</param>
    /// <param name="percentile">The percentile to return, from 0 to 1 (0.5 is the median).</param>
    /// <param name="samples">How many timed runs.</param>
    /// <param name="warmUp">How many untimed runs first.</param>
    /// <returns>The duration at <paramref name="percentile"/>, in milliseconds.</returns>
    public static double Percentile(Action action, double percentile, int samples = 200, int warmUp = 20)
    {
        for (int i = 0; i < warmUp; i++)
        {
            action();
        }

        var timings = new double[samples];
        for (int i = 0; i < timings.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            action();
            timings[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Array.Sort(timings);
        return timings[(int)(timings.Length * percentile)];
    }
}
