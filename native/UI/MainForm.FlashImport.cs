namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private void ImportFlashProjectFromDialog(bool animationOnly = false)
    {
        if (!CommitTextEdit()) return;
        using var dialog = new OpenFileDialog
        {
            Title = UiLocalization.T(animationOnly ? "Import Flash Animation…" : "Import Flash Project"),
            Filter = "Flash / Animate (*.fla;*.xfl;DOMDocument.xml)|*.fla;*.xfl;DOMDocument.xml|Flash visual bridge (manifest.json)|manifest.json",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        FlashDocumentImportResult? imported = null;
        var opened = false;
        var failureStage = "Checking the Flash source";
        Cursor = Cursors.WaitCursor;
        try
        {
            var installTools = FlashLegacyConversionBridge.IsLegacyBinaryFla(dialog.FileName)
                && FlashLegacyXflConverter.FindInstalled() is null;
            if (installTools)
            {
                Cursor = Cursors.Default;
                var answer = ModernMessageDialog.Show(this, UiLocalization.T(
                    "Download missing Flash conversion tools from GitHub? V2D will verify and install JPEXS FLA Convert and, if needed, Temurin Java in its local tools folder (up to 43 MiB). Conversion runs locally. Choose No to use the Adobe bridge."),
                    UiLocalization.T("Flash Import"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer != DialogResult.Yes)
                {
                    if (answer == DialogResult.No)
                    {
                        failureStage = "Preparing the Adobe conversion bridge";
                        PrepareLegacyFlashBridge(dialog.FileName);
                    }
                    return;
                }
            }
            // Parse the complete source before opening the converted project.
            Cursor = Cursors.Default;
            Exception? importError = null;
            failureStage = "Reading and converting the Flash document";
            using (var progress = new FlashImportProgressDialog())
            {
                var sourcePath = Path.GetFullPath(dialog.FileName);
                progress.Shown += async (_, _) =>
                {
                    try
                    {
                        if (installTools)
                        {
                            failureStage = "Installing Flash conversion tools";
                            await FlashLegacyTools.InstallMissingAsync(progress, progress.Cancellation);
                            if (progress.CancellationRequested) return;
                            failureStage = "Reading and converting the Flash document";
                        }
                        imported = await Task.Run(() => LoadFlashImportSource(sourcePath, progress, animationOnly));
                    }
                    catch (OperationCanceledException) when (progress.CancellationRequested)
                    {
                        AppLog.Info("Flash import canceled during conversion.");
                    }
                    catch (Exception exception) { importError = exception; }
                    finally { progress.Complete(); }
                };
                progress.ShowDialog(this);
                if (progress.CancellationRequested) return;
            }
            if (importError is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(importError).Throw();
            if (imported is null) throw new InvalidDataException("The Flash import did not produce a project.");
            failureStage = "Opening the converted V2D project";
            OpenImportedFlashProject(imported, dialog.FileName);
            opened = true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Unable to import Flash project: {dialog.FileName}", exception);
            using var failure = new FlashImportErrorDialog(exception, dialog.FileName, null, failureStage);
            Cursor = Cursors.Default;
            if (Path.GetExtension(dialog.FileName).Equals(".fla", StringComparison.OrdinalIgnoreCase)
                && failureStage is "Reading and converting the Flash document" or "Installing Flash conversion tools")
                failure.OfferVisualBridge();
            if (failure.ShowDialog(this) == DialogResult.Retry) PrepareFlashVisualBridge(dialog.FileName);
        }
        finally
        {
            FlashDocumentImporter.DeleteTemporaryImages(imported?.TemporaryFiles);
            if (!opened && imported is not null && !ReferenceEquals(_project, imported.Project))
                ProjectTemporaryResources.DiscardUnopenedImport(imported.Project.Id);
            Cursor = Cursors.Default;
        }
    }

    private void OpenImportedFlashProject(FlashDocumentImportResult imported, string sourcePath)
    {
        if (imported.Diagnostics.Count > 0)
        {
            var report = new System.Text.StringBuilder();
            foreach (var group in imported.Diagnostics.GroupBy(item => item.Code))
            {
                var first = group.First();
                // Keep the report small even for long legacy conversion logs.
                var message = first.Message.Split('\n', 2)[0].TrimEnd();
                report.AppendLine($"{group.Key} (×{group.Count()})  {first.Location}").AppendLine(message).AppendLine();
                AppLog.Info($"Flash import {group.Key} (×{group.Count()}): " +
                    string.Join("\r\n", group.Take(20).Select(item => $"{item.Location}  {item.Message}")));
            }
            _flashReports.Add(imported.Project, report.ToString().TrimEnd());
        }

        var previousTab = _activeProjectTabIndex;
        AddProjectTab();
        try
        {
            LoadProjectDocument(imported.Project, string.Empty);
            _workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
            ApplyProjectPlaybackSettingsToCurrentContext();
            SetFrame(0);
            var aspect = _stage.Width / (float)Math.Max(1, _stage.Height);
            var visibleWidth = VectorUnits.FromPixels(Math.Max(imported.Width, imported.Height * aspect)) * 1.04f;
            _stage.SetVisibleWorldWidth(visibleWidth);
            var referenceScale = Math.Clamp(_stage.Width / (visibleWidth * 0.035f), 0.25f, 8f);
            var sourceAtStageOrigin = !Path.GetExtension(sourcePath).Equals(".json", StringComparison.OrdinalIgnoreCase)
                && imported.Project.Scenes[0].Canvas is null;
            _stage.RestoreViewState(_stage.CaptureViewState() with
            {
                ReferenceZoomScale = referenceScale,
                ReferenceTargetX = sourceAtStageOrigin ? VectorUnits.FromPixels(imported.Width / 2) : 0,
                ReferenceTargetY = (sourceAtStageOrigin ? -VectorUnits.FromPixels(imported.Height / 2) : 0)
                    - _stage.Height * 0.08f / (referenceScale * 0.035f),
                ReferenceTargetZ = 0
            });
            SetProjectDirty(true);
            AppLog.Info($"Opened Flash project: {sourcePath}; diagnostics={imported.Diagnostics.Count}");
        }
        catch
        {
            _projectTabs.RemoveAt(_activeProjectTabIndex);
            ActivateProjectTab(previousTab);
            throw;
        }
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<VectorProject, string> _flashReports = new();
    private ToolStripStatusLabel? _flashReportStatus;

    private void RefreshFlashImportReport()
    {
        if (!_flashReports.TryGetValue(_project, out _))
        {
            if (_flashReportStatus is not null) _flashReportStatus.Visible = false;
            return;
        }
        if (_flashReportStatus is null)
        {
            _flashReportStatus = StatusLabel("");
            _flashReportStatus.IsLink = true;
            _flashReportStatus.LinkColor = _flashReportStatus.ForeColor;
            _flashReportStatus.Click += (_, _) =>
            {
                if (_flashReports.TryGetValue(_project, out var text))
                    ModernMessageDialog.Show(this, text, UiLocalization.T("Flash import report"),
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            _statusBar.Items.Add(_flashReportStatus);
        }
        _flashReportStatus.Text = UiLocalization.T("Flash import report");
        _flashReportStatus.Visible = true;
    }

    internal static string ValidateFlashProjectDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory))
            throw new InvalidDataException(UiLocalization.T("Choose an empty folder for the new V2D project."));
        directory = Path.GetFullPath(directory);
        for (var current = directory; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            if ((Directory.Exists(current) || File.Exists(current))
                && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The V2D project folder cannot cross a reparse point.");
        if (File.Exists(directory) || (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any()))
            throw new InvalidDataException(UiLocalization.T("Choose an empty folder for the new V2D project."));
        return directory;
    }

    internal static string SaveImportedFlashProject(FlashDocumentImportResult imported, string directory)
        => SaveImportedFlashProject(imported, directory, null);

    private static string SaveImportedFlashProject(FlashDocumentImportResult imported, string directory,
        IProgress<ProjectSaveProgress>? progress)
    {
        // Recheck after parsing and dialogs: never adopt an existing managed project.
        directory = ValidateFlashProjectDirectory(directory);
        return ProjectVaultStore.Save(imported.Project,
            Path.Combine(directory, SafeProjectFileName(imported.Name).TrimEnd('.', ' ') + ProjectVaultStore.ProjectExtension), progress);
    }

    private static FlashDocumentImportResult LoadFlashImportSource(string sourcePath, IProgress<FlashParseProgress>? progress = null,
        bool animationOnly = false)
    {
        var directory = Path.GetDirectoryName(sourcePath)!;
        if (Path.GetFileName(sourcePath).Equals("converted.fla", StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(directory, "conversion-status.txt")))
        {
            var plan = new FlashLegacyConversionPlan(Path.Combine(directory, "legacy-source.fla"),
                Path.Combine(directory, "convert.jsfl"), sourcePath, Path.Combine(directory, "conversion-status.txt"));
            if (!FlashLegacyConversionBridge.TryGetCompletedPath(plan, out _, out var error))
                throw new InvalidDataException(error);
        }
        if (!Path.GetExtension(sourcePath).Equals(".json", StringComparison.OrdinalIgnoreCase))
            return FlashDocumentImporter.LoadDirect(sourcePath, animationOnly, progress);
        if (File.Exists(Path.Combine(directory, "visual-conversion-status.txt")))
        {
            var plan = new FlashVisualConversionPlan(Path.Combine(directory, "source-copy.fla"),
                Path.Combine(directory, "export-frames.jsfl"), sourcePath, Path.Combine(directory, "visual-conversion-status.txt"));
            if (!FlashVisualConversionBridge.TryGetCompletedPath(plan, out _, out var error))
                throw new InvalidDataException(error);
        }
        var bundle = AnimationBundleImporter.Load(sourcePath);
        return new(bundle.Project, bundle.Name, bundle.Fps, bundle.FrameCount,
            bundle.Width / VectorUnits.UnitsPerPixel, bundle.Height / VectorUnits.UnitsPerPixel,
            [new FlashImportDiagnostic("visual-animation-baked", bundle.Name,
                UiLocalization.T("Visual frames are imported as whole SVG objects. Original library structure, editable tweens, audio, and scripts are not retained."))]);
    }

    private void PrepareFlashVisualBridgeFromDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Title = UiLocalization.T("Create Flash Visual Bridge"),
            Filter = "Flash / Animate (*.fla)|*.fla", CheckFileExists = true, Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        PrepareFlashVisualBridge(dialog.FileName);
    }

    private void PrepareFlashVisualBridge(string sourcePath)
    {
        if (ModernMessageDialog.Show(this,
            UiLocalization.T("This bridge requires Adobe Animate 2020 or newer. It exports static SVG frames to preserve visual animation; library structure, editable tweens, audio and scripts are not transferred. Adobe may alter deprecated features. Review the exported frames before using the V2D project."),
            UiLocalization.T("Flash Import"), MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
        using var folder = new FolderBrowserDialog
        {
            Description = UiLocalization.T("Choose an empty folder for the Flash conversion bridge."),
            UseDescriptionForTitle = true, ShowNewFolderButton = true
        };
        if (folder.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            var plan = FlashVisualConversionBridge.Prepare(Path.GetFullPath(sourcePath), folder.SelectedPath);
            ModernMessageDialog.Show(this,
                UiLocalization.T("In Adobe Animate, run the JSFL script using Commands > Run Command. After success, import manifest.json here and save as a V2D project.")
                + $"\r\n\r\n{plan.ScriptPath}\r\n\r\n{plan.ExpectedManifestPath}",
                UiLocalization.T("Flash Import"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Unable to prepare Flash visual bridge: {sourcePath}", exception);
            using var failure = new FlashImportErrorDialog(exception, sourcePath, folder.SelectedPath, "Preparing the Adobe conversion bridge");
            Cursor = Cursors.Default;
            failure.ShowDialog(this);
        }
        finally { Cursor = Cursors.Default; }
    }

    private void PrepareLegacyFlashBridge(string sourcePath)
    {
        if (ModernMessageDialog.Show(this,
            UiLocalization.T("The Adobe bridge requires a compatible installation of Flash CS5 or newer or Animate. It creates a JSFL script and a copy of the original FLA."),
            UiLocalization.T("Flash Import"), MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information) != DialogResult.OK) return;
        using var folder = new FolderBrowserDialog
        {
            Description = UiLocalization.T("Choose an empty folder for the Flash conversion bridge."),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };
        if (folder.ShowDialog(this) != DialogResult.OK) return;
        var plan = FlashLegacyConversionBridge.Prepare(Path.GetFullPath(sourcePath), folder.SelectedPath);
        ModernMessageDialog.Show(this,
            UiLocalization.T("In Flash or Animate, run the script below using Commands > Run Command. After conversion, choose Insert > Import Flash Animation or Import Flash Project and select converted.fla.")
            + $"\r\n\r\n{plan.ScriptPath}\r\n\r\n{plan.ExpectedFlaPath}",
            UiLocalization.T("Flash Import"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
