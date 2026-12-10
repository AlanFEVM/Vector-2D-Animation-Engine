namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    internal static void RunMinecraftPerformanceRegression()
    {
        var ran = false;
        RunMinecraftPerformanceRegressionCore(ref ran);
        if (!ran) throw new InvalidOperationException("The Minecraft scene extension must be included in this build.");
    }

    static partial void RunMinecraftPerformanceRegressionCore(ref bool ran);
}
