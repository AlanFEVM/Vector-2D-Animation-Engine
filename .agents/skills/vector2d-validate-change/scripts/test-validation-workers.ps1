# Isolate synthetic actions and the scheduler in a fresh process. No product DLL is loaded.
$ErrorActionPreference = 'Stop'
$source = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '..\..\..\..\native\App\Benchmark.RegressionBatch.cs')
Add-Type -TypeDefinition ($source + @'

internal static partial class Benchmark
{
    internal static void ExerciseScheduler()
    {
        var sequence = "";
        RunIndependent("serial", () => sequence += "A", () => sequence += "B");
        if (sequence != "AB") throw new Exception("Serial order changed.");

        RegressionWorkers = 2;
        using var ready = new System.Threading.CountdownEvent(2);
        int active = 0, calls = 0;
        void Work()
        {
            if (System.Threading.Interlocked.Increment(ref active) > 2)
                throw new Exception("Worker limit exceeded.");
            if (System.Threading.Interlocked.Increment(ref calls) <= 2) ready.Signal();
            if (!ready.Wait(TimeSpan.FromSeconds(10))) throw new Exception("Cases did not overlap.");
            System.Threading.Interlocked.Decrement(ref active);
        }
        RunIndependent("overlap", Work, Work, Work, Work, Work, Work);
        if (calls != 6 || active != 0) throw new Exception("Missing or unfinished work.");

        using var started = new System.Threading.ManualResetEventSlim();
        using var release = new System.Threading.ManualResetEventSlim();
        bool finished = false;
        void Fail()
        {
            if (!started.Wait(TimeSpan.FromSeconds(10))) throw new Exception("Missing sibling.");
            release.Set();
            throw new InvalidOperationException("fixture failure");
        }
        void Sibling()
        {
            started.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new Exception("Missing failure.");
            System.Threading.Thread.Sleep(30);
            finished = true;
        }
        try
        {
            RunIndependent("failure", Fail, Sibling);
            throw new Exception("Lost failure.");
        }
        catch (AggregateException error) when (error.GetBaseException().Message == "fixture failure")
        {
            if (!finished) throw new Exception("Failure returned before its sibling finished.");
        }
    }
}

public static class SchedulerFixture
{
    public static void Run() => Benchmark.ExerciseScheduler();
}
'@)
[VectorAnimationEngine.SchedulerFixture]::Run()
