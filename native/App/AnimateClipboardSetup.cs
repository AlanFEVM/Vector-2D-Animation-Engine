using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace VectorAnimationEngine;

internal static class AnimateClipboardSetup
{
    private const string ManagedHeader = "// V2D clipboard SHA256 ";
    private static readonly string[] Scripts =
        ["V2DTimeline.jsfl", "V2D - Copy Frames.jsfl", "V2D - Copy Layers.jsfl"];

    internal static async Task EnsureAsync()
    {
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (local.Length == 0 || !InstallCommands(local) || roaming.Length == 0) return;

            // Animate persists its active preset at exit. Never race that write or close the editor.
            var prefs = Path.Combine(roaming, "Adobe", "Animate", "2024");
            if (!NeedsPreset(prefs)) return;
            var processes = Process.GetProcessesByName("Animate");
            try
            {
                await Task.WhenAll(processes.Select(p => p.WaitForExitAsync())).ConfigureAwait(false);
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
            ConfigureShortcuts(prefs, AnimateRunning);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Could not configure Animate clipboard commands: {ex.Message}");
        }
    }

    private static bool AnimateRunning()
    {
        var processes = Process.GetProcessesByName("Animate");
        foreach (var process in processes) process.Dispose();
        return processes.Length != 0;
    }

    internal static bool InstallCommands(string local)
    {
        var root = Path.Combine(local, "Adobe", "Animate 2024");
        if (!Directory.Exists(root)) return false;
        ProjectTemporaryResources.RejectReparsePath(root);
        var installed = false;
        foreach (var locale in Directory.EnumerateDirectories(root, "??_??"))
        {
            var config = Path.Combine(locale, "Configuration");
            if (!Directory.Exists(config)) continue;
            var commands = Path.Combine(config, "Commands");
            ProjectTemporaryResources.RejectReparsePath(commands);
            // The keymap is shared by all locales. Check each complete bundle before enabling it.
            var changes = new List<(string Path, string? Previous, string Content)>();
            foreach (var name in Scripts)
            {
                var path = Path.Combine(name == Scripts[0] ? config : commands, name);
                ProjectTemporaryResources.RejectReparsePath(path);
                var script = ReadResource(name).ReplaceLineEndings("\n");
                var content = ManagedHeader + Digest(script) + "\n" + script;
                var previous = File.Exists(path) ? ReadSmallFile(path) : null;
                if (previous is not null)
                {
                    var existing = previous.TrimStart('\uFEFF').ReplaceLineEndings("\n");
                    if (existing == content || existing == script) continue;
                    var newline = existing.IndexOf('\n');
                    if (newline < 0 || existing[..newline] != ManagedHeader + Digest(existing[(newline + 1)..]))
                    {
                        AppLog.Warn($"Leaving a modified Animate command in place: {name}");
                        return false;
                    }
                }
                changes.Add((path, previous, content));
            }
            if (!Directory.Exists(commands)) Directory.CreateDirectory(commands);
            foreach (var change in changes)
                WriteChecked(change.Path, change.Previous, change.Content);
            installed = true;
        }
        return installed;
    }

    private static bool NeedsPreset(string prefs)
    {
        var shortcuts = Path.Combine(prefs, "Shortcuts");
        ProjectTemporaryResources.RejectReparsePath(shortcuts);
        // Existing presets (even inactive ones) or a previous setup mean the user's choice wins.
        return Directory.Exists(prefs) && !File.Exists(Path.Combine(prefs, "Settings.xml.v2d.bak"))
            && (!Directory.Exists(shortcuts) || !Directory.EnumerateFiles(shortcuts, "*.xml").Any());
    }

    internal static void ConfigureShortcuts(string prefs, Func<bool> isRunning)
    {
        if (!NeedsPreset(prefs) || isRunning()) return;
        var settings = Path.Combine(prefs, "Settings.xml");
        if (!File.Exists(settings)) return;
        var original = ReadSmallFile(settings);
        var xml = original.TrimStart('\uFEFF');
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var root = XElement.Load(reader);
        if (root.Name != "prop.map" || (string?)root.Attribute("version") != "4") return;
        var pair = root.Element("prop.list")?.Elements("prop.pair")
            .SingleOrDefault(p => (string?)p.Element("key") == "currentShortcutSet");
        if (pair?.Element("ustring")?.Value != "") return;

        // Only patch the empty preference. Keep all other bytes, including BOM and line endings.
        const string key = "<key>currentShortcutSet</key>";
        const string empty = "<ustring></ustring>";
        var start = original.IndexOf(key, StringComparison.Ordinal);
        if (start < 0 || start != original.LastIndexOf(key, StringComparison.Ordinal)) return;
        var value = start + key.Length;
        while (value < original.Length && char.IsWhiteSpace(original[value])) value++;
        if (!original.AsSpan(value).StartsWith(empty, StringComparison.Ordinal)) return;
        var updated = original.Insert(value + "<ustring>".Length, "V2D");
        var shortcuts = Path.Combine(prefs, "Shortcuts");
        Directory.CreateDirectory(shortcuts);
        var preset = Path.Combine(shortcuts, "V2D.xml");
        var backup = settings + ".v2d.bak";
        ProjectTemporaryResources.RejectReparsePath(backup);
        if (Path.Exists(backup) || !NeedsPreset(prefs) || isRunning()) return;
        var keymap = ReadResource("V2D.xml");
        WriteChecked(preset, null, keymap);
        try
        {
            if (isRunning()) throw new IOException("Animate opened during keyboard setup.");
            WriteChecked(settings, original, updated, backup);
        }
        catch
        {
            // A failed activation should be retryable without touching an edited preset.
            if (!isRunning() && File.Exists(preset) && ReadSmallFile(preset) == keymap)
                File.Delete(preset);
            throw;
        }
        AppLog.Info("Installed the V2D Animate 2024 keyboard preset.");
    }

    private static string Digest(string script) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script)));

    private static string ReadResource(string name)
    {
        using var stream = typeof(AnimateClipboardSetup).Assembly
            .GetManifestResourceStream("VectorAnimationEngine.Animate." + name)
            ?? throw new InvalidDataException($"Missing Animate resource: {name}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string ReadSmallFile(string path)
    {
        ProjectTemporaryResources.RejectReparsePath(path);
        if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("Unexpected Animate file size.");
        return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path));
    }

    private static void WriteChecked(string path, string? previous, string content, string? backup = null)
    {
        ProjectTemporaryResources.RejectReparsePath(path);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                stream.Write(Encoding.UTF8.GetBytes(content));
            if (previous is null) File.Move(temporary, path);
            else if (ReadSmallFile(path) == previous) File.Replace(temporary, path, backup);
            else throw new IOException("Animate preferences changed during setup.");
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
