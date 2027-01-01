namespace VectorAnimationEngine;

internal static class Program
{
    private static readonly TimeSpan EditorRestartInstanceWait = TimeSpan.FromSeconds(10);

#if !EXCLUDE_BENCHMARKS
    private sealed record BenchmarkCommand(string LogMessage, Action Execute, bool SupportsWorkers = false);

    private static readonly IReadOnlyDictionary<string, BenchmarkCommand> BenchmarkCommands =
        new Dictionary<string, BenchmarkCommand>(StringComparer.OrdinalIgnoreCase)
        {
            ["--bench"] = new("Running default benchmark", Benchmark.RunDefaultStress),
            ["--bench-freehand"] = new("Running freehand benchmark", Benchmark.RunFreehandStress, SupportsWorkers: true),
            ["--bench-pressure"] = new("Running pressure brush benchmark", Benchmark.RunPressureBrushRegression, SupportsWorkers: true),
            ["--bench-timeline"] = new("Running timeline regression benchmark", Benchmark.RunTimelineRegression, SupportsWorkers: true),
            ["--bench-render"] = new("Running stage renderer regression benchmark", Benchmark.RunStageRendererRegression),
            ["--bench-minecraft"] = new("Running Minecraft scene performance regression", Benchmark.RunMinecraftPerformanceRegression),
            ["--bench-gpu-optics"] = new("Running GPU optical parity benchmark", Benchmark.RunGpuOpticsRegression),
            ["--bench-collision"] = new("Running collision-project performance benchmark", Benchmark.RunCollisionProjectPerformance),
            ["--bench-selection-perf"] = new("Running large selection performance regression", Benchmark.RunLargeSelectionFrameRateRegression),
            ["--bench-realistic-interaction"] = new("Running realistic-scale interaction benchmark", Benchmark.RunRealisticInteractionBenchmark)
        };
#endif

    [STAThread]
    private static void Main(string[] args)
    {
        AppLog.Initialize(args);
        LauncherShutdownSignal.Configure(args);
        InstallCrashHandlers();
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;

        if (TryRunBenchmark(args) || TryValidateReleaseNotes(args)) return;

        var startupProjectPath = TryGetStartupProjectPath(args);
        var restartToken = EditorRestartStore.GetRequestedToken(args);
        var instanceWait = string.IsNullOrWhiteSpace(restartToken)
            ? TimeSpan.Zero
            : EditorRestartInstanceWait;
        if (instanceWait > TimeSpan.Zero)
        {
            AppLog.Info($"Editor restart is waiting up to {instanceWait.TotalSeconds:0} seconds for the previous native instance to exit.");
        }
        if (!SingleInstanceLease.TryAcquire(instanceWait, out var instanceLease))
        {
            InstanceActivation.Forward(startupProjectPath);
            AppLog.Warn(instanceWait > TimeSpan.Zero
                ? "The previous native instance did not exit before the editor-restart startup timed out."
                : "A native application instance is already active; skipping duplicate startup.");
            return;
        }

        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var settings = ApplicationSettingsStore.Load();
            Theme.ConfigureCornerStyle(settings.WindowCornerStyle);
            Theme.ConfigureColorAdjustments(
                settings.ColorTheme,
                settings.ThemeHueDegrees,
                settings.ThemeSaturationPercent,
                settings.ThemeBrightnessPercent,
                settings.AccentHueDegrees,
                settings.AccentSaturationPercent,
                settings.AccentBrightnessPercent);
            UiLocalization.SetLanguage(settings.Language);
            ProjectFileAssociation.Ensure();
#if !EXCLUDE_BENCHMARKS
            if (settings.AutoConfigureAnimateClipboard) _ = Task.Run(AnimateClipboardSetup.EnsureAsync);
#endif
            ProjectPackageStore.CleanupStaleWorkspaces();
            var inputFocusDismissalFilter = new InputFocusDismissalFilter();
            Application.AddMessageFilter(inputFocusDismissalFilter);
            using (instanceLease)
            {
                try
                {
                    var restartPrepared = EditorRestartStore.TryPrepareConsume(restartToken, out var restartState);
                    Action? completeRestartHandoff = restartPrepared
                        ? () => EditorRestartStore.CompletePreparedConsume(restartToken)
                        : null;
                    Application.Run(new AppHost(restartState, completeRestartHandoff, startupProjectPath, settings.StartupScreen));
                }
                finally
                {
                    Application.RemoveMessageFilter(inputFocusDismissalFilter);
                }
            }
            AppLog.Info("Application exited normally");
            AppLog.Flush();
        }
        catch (Exception ex)
        {
            var report = CrashReporter.Capture("Fatal application exception", ex, isTerminating: true);
            AppLog.Flush();
            ModernMessageDialog.Show(
                null,
                UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
                    ? $"应用程序已崩溃。诊断报告已保存到：\n\n{(string.IsNullOrEmpty(report) ? AppLog.LogPath : report)}"
                    : $"The application crashed. A diagnostic report was saved to:\n\n{(string.IsNullOrEmpty(report) ? AppLog.LogPath : report)}",
                "Vector 2D Animation Engine",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Installs every managed crash channel this process can observe. Native access violations and
    /// stack overflows cannot be caught in managed code, so the log and crash-report paths are also
    /// flushed on the way out to leave the best possible trail.
    /// </summary>
    private static void InstallCrashHandlers()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        // UI-thread exceptions: the message loop keeps running, so this is a recoverable crash.
        Application.ThreadException += (_, e) =>
        {
            var report = CrashReporter.Capture("Unhandled UI thread exception", e.Exception, isTerminating: false);
            ReportCrashToUser(e.Exception, report, terminating: false);
        };

        // A background thread exception that nothing handled. This terminates the process.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var exception = e.ExceptionObject as Exception;
            if (exception is null)
            {
                AppLog.Crash(
                    $"Unhandled domain exception with a non-Exception object of type " +
                    $"{e.ExceptionObject?.GetType().FullName ?? "null"}. Terminating: {e.IsTerminating}",
                    exception: null);
                AppLog.Flush();
                return;
            }

            var report = CrashReporter.Capture("Unhandled domain exception", exception, e.IsTerminating);
            AppLog.Flush();
            ReportCrashToUser(exception, report, terminating: e.IsTerminating);
        };

        // A faulted Task whose exception was never observed. Usually not fatal, but it is exactly
        // the kind of silent failure that later surfaces as an unexplained crash.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        // Capture the originating stack of exceptions that are later swallowed or rethrown. This is
        // opt-in because first-chance handling is expensive and produces a large volume.
        if (IsEnabled(Environment.GetEnvironmentVariable("V2D_LOG_FIRST_CHANCE_EXCEPTIONS")))
        {
            AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
                AppLog.Warn($"First-chance exception: {AppLog.DescribeException(e.Exception)}");
            AppLog.Info("First-chance exception logging is enabled.");
        }

        AppLog.Info("Crash handlers installed.");
    }

    private static bool IsEnabled(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && !value.Equals("0", StringComparison.Ordinal)
        && !value.Equals("false", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Surfaces a crash report path after the log has been flushed. Kept defensive: a failure while
    /// reporting must not replace the original exception or block termination.
    /// </summary>
    private static void ReportCrashToUser(Exception? exception, string reportPath, bool terminating)
    {
        var detail = string.IsNullOrEmpty(reportPath)
            ? AppLog.LogPath
            : reportPath;
        AppLog.Crash($"Crash report available at: {detail}", exception: null);

        if (!terminating) return;
        try
        {
            ModernMessageDialog.Show(
                null,
                UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
                    ? $"应用程序遇到未处理的错误。诊断报告已保存到：\n\n{detail}"
                    : $"The application hit an unhandled error. A diagnostic report was saved to:\n\n{detail}",
                "Vector 2D Animation Engine",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        catch
        {
            // A terminating path may be unable to show UI; the log already has the report path.
        }
    }

    /// <summary>
    /// 识别命令行中双击打开的工程文件（.v2d 单文件容器或旧版 .v2dProject 清单）。
    /// 形如 --option 的开关参数一律忽略。
    /// </summary>
    private static string? TryGetStartupProjectPath(IReadOnlyList<string> args)
    {
        foreach (var argument in args)
        {
            if (string.IsNullOrWhiteSpace(argument) || argument.StartsWith('-')) continue;
            string fullPath;
            try
            {
                if (!File.Exists(argument)) continue;
                fullPath = Path.GetFullPath(argument);
            }
            catch
            {
                continue;
            }

            var extension = Path.GetExtension(fullPath);
            if (string.Equals(extension, ProjectPackageStore.PackageExtension, StringComparison.OrdinalIgnoreCase)
                || string.Equals(extension, ProjectVaultStore.ProjectExtension, StringComparison.OrdinalIgnoreCase))
            {
                return fullPath;
            }
        }

        return null;
    }

    private static bool TryRunBenchmark(IReadOnlyList<string> args)
    {
#if EXCLUDE_BENCHMARKS
        if (args.Count == 0) return false;
        if (!args[0].Equals("--bench", StringComparison.OrdinalIgnoreCase)
            && !args[0].StartsWith("--bench-", StringComparison.OrdinalIgnoreCase)) return false;
        const string message = "Benchmarks require a source build. Run .agents/skills/vector2d-validate-change/scripts/invoke-validation.ps1 from the repository.";
        AppLog.Warn(message);
        Console.Error.WriteLine(message);
        Environment.ExitCode = 1;
#else
        if (args.Count == 0 || !BenchmarkCommands.TryGetValue(args[0], out var command)) return false;
        AppLog.Info(command.LogMessage);
        Benchmark.IsRunning = true;
        var priorGpu = Environment.GetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU");
        if (!string.Equals(args[0], "--bench-gpu-optics", StringComparison.OrdinalIgnoreCase))
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU", "1");
        try
        {
            if (args.Count > 1 && args[1] == "--workers")
            {
                if (!command.SupportsWorkers || args.Count != 3 ||
                    !int.TryParse(args[2], out var workers) || workers is < 1 or > 8)
                    throw new ArgumentException("--workers requires 1 to 8 for Timeline, Freehand or Pressure.");
                Benchmark.RegressionWorkers = workers;
            }
            command.Execute();
        }
        catch (Exception exception)
        {
            AppLog.Error($"Benchmark failed: {args[0]}", exception);
            Console.Error.WriteLine(exception);
            Environment.ExitCode = 1;
        }
        finally
        {
            Benchmark.RegressionWorkers = 1;
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU", priorGpu);
        }
#endif
        return true;
    }

    private static bool TryValidateReleaseNotes(IReadOnlyList<string> args)
    {
        if (args.Count == 0
            || !string.Equals(args[0], "--validate-release-notes", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            _ = ReleaseNotesCatalog.AllEntries;
            _ = ReleaseNotesCatalog.Current;
            _ = ReleaseNotesCatalog.Acknowledgements;
            const string pluginsArgument = "--plugins=";
            if (args.Count > 1 && args[1].StartsWith(pluginsArgument, StringComparison.Ordinal))
                ValidateBundledPlugins(args[1][pluginsArgument.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries));
            AppLog.Info($"Embedded release notes validated for version {ReleaseNotesCatalog.CurrentVersion}.");
        }
        catch (Exception error)
        {
            AppLog.Error("Release payload validation failed", error);
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
        }
        AppLog.Flush();
        return true;
    }

    private static void ValidateBundledPlugins(string[] ids)
    {
        // Validate the actual embedded selection without seeding the publisher's user profile.
        var hasMinecraft = ids.Contains("minecraft-scene");
        var assembly = typeof(PluginStore).Assembly;
        if (hasMinecraft != (assembly.GetManifestResourceInfo("MinecraftScene.Resources.V2DPlugin") is not null)
            || hasMinecraft != File.Exists(Path.Combine(AppContext.BaseDirectory, "MinecraftScene.dll"))
            || hasMinecraft != File.Exists(Path.Combine(AppContext.BaseDirectory, "Extensions", "MinecraftScene", "minecraft-scene.v2dextension")))
            throw new InvalidDataException("Minecraft Scene payload does not match the selection.");
        var temp = Directory.CreateTempSubdirectory("v2d-check-plugins-");
        try
        {
            var store = new PluginStore(temp.FullName);
            store.InstallBundledPlugins();
            if (!store.List().Select(p => p.Manifest.Id).Order(StringComparer.Ordinal)
                .SequenceEqual(ids.Where(id => id != "minecraft-scene").Order(StringComparer.Ordinal)))
                throw new InvalidDataException("Embedded plugins did not pass installation or match the selection.");
        }
        finally { temp.Delete(recursive: true); }
    }
}
