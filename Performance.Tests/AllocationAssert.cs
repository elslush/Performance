using System.Diagnostics;

namespace Performance.Tests;

/// <summary>Checks that code allocates nothing on the managed heap.</summary>
internal static class AllocationAssert
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Repeats <paramref name="action"/> until a round allocates nothing, and fails if none does.
    /// </summary>
    /// <remarks>
    /// A single round is not enough to judge by. While other tests run, the runtime's counter now and then rises
    /// by up to 8 KB around code that allocates nothing. Code that is not optimized yet may also box values, and
    /// the runtime puts optimizing off for as long as new code keeps starting. Code that does allocate does so
    /// every time, so one round without any is proof.
    /// </remarks>
    public static void AllocatesNothing(Action action)
    {
        long least = long.MaxValue;
        var clock = Stopwatch.StartNew();
        do
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            if (least == 0) return;

            Thread.Sleep(10);
        }
        while (clock.Elapsed < Patience);

        Assert.Fail($"Every round allocated, the best one {least} bytes.");
    }
}
