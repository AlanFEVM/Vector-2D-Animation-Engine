using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    internal static int RegressionWorkers { get; set; } = 1;

    // Only opt in independent cases. UI, shared state and all measured sections stay on
    // the calling thread, outside a batch. Parallel.For joins in-flight cases even on failure.
    private static void RunIndependent(string name, params Action[] cases) =>
        RunBatch(name, cases, test => test());

    private static void RunIndependentFiles(string name, string root, params Action<string>[] cases) =>
        RunBatch(name, cases, test => test(RegressionWorkers == 1
            ? root
            : Directory.CreateDirectory(Path.Combine(root, test.Method.Name)).FullName));

    private static void RunBatch<T>(string name, T[] cases, Action<T> invoke) where T : Delegate
    {
        var timer = Stopwatch.StartNew();
        var gate = new object();
        var failed = new List<string>();
        int active = 0, peak = 0, completed = 0;
        long slowestTicks = -1;
        string slowest = "";

        void Run(int index)
        {
            var test = cases[index];
            lock (gate) peak = Math.Max(peak, ++active);
            var start = Stopwatch.GetTimestamp();
            try
            {
                invoke(test);
            }
            catch
            {
                lock (gate) failed.Add(test.Method.Name);
                Console.Error.WriteLine($"regression_failure batch={name} case={test.Method.Name}");
                throw;
            }
            finally
            {
                var elapsed = Stopwatch.GetTimestamp() - start;
                lock (gate)
                {
                    active--;
                    completed++;
                    if (elapsed > slowestTicks)
                    {
                        slowestTicks = elapsed;
                        slowest = test.Method.Name;
                    }
                }
            }
        }

        try
        {
            if (RegressionWorkers == 1)
            {
                for (var i = 0; i < cases.Length; i++) Run(i);
            }
            else
            {
                Parallel.For(0, cases.Length, new ParallelOptions { MaxDegreeOfParallelism = RegressionWorkers }, Run);
            }
        }
        finally
        {
            Console.WriteLine("regression_batch " + JsonSerializer.Serialize(new
            {
                Name = name, Total = cases.Length, Completed = completed, FailedCases = failed, PeakWorkers = peak,
                DurationMilliseconds = Math.Round(timer.Elapsed.TotalMilliseconds, 2),
                SlowestCase = slowest,
                SlowestMilliseconds = Math.Round(1000d * slowestTicks / Stopwatch.Frequency, 2)
            }));
        }
    }
}
