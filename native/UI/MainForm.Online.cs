using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using static VectorAnimationEngine.UiLocalization;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private static readonly Uri ProductWebsite = new("https://vector2d-animation.pages.dev/");

    internal async Task CheckForUpdatesOnStartupAsync()
    {
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        using var lifetime = new CancellationTokenSource();
        void Cancel(object? sender, EventArgs e) => lifetime.Cancel();
        Disposed += Cancel;
        try
        {
            var latest = await OnlineDialog.LatestDownloadAsync(lifetime.Token);
            if (lifetime.IsCancellationRequested || IsDisposed || Disposing || !IsHandleCreated ||
                latest is null || latest.Value.Version <= ReleaseNotesCatalog.CurrentVersion) return;

            // Keep the workbench interactive. Only an explicit click opens the website.
            _menuBar.Items.Add(new ToolStripMenuItem("Update available", null,
                (_, _) => OpenProductWebsite(this, "#versions"))
            {
                ToolTipText = string.Format(T("A new version is available: {0}"), latest.Value.Version)
            });
            LayoutTopBar();
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException)
        {
            if (!lifetime.IsCancellationRequested)
                AppLog.Warn($"Startup update check failed ({error.GetType().Name}).");
        }
        finally
        {
            Disposed -= Cancel;
        }
    }

    private void AddOnlineHelpCommands(ToolStripMenuItem help)
    {
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add("Check for Updates…", null, (_, _) =>
        {
            using var dialog = new OnlineDialog("Check for Updates…", 340);
            dialog.BuildUpdateCheck();
            dialog.ShowDialog(this);
        });
        help.DropDownItems.Add("Visit Website", null, (_, _) => OpenProductWebsite(this));
        help.DropDownItems.Add("Submit Feedback…", null, (_, _) =>
        {
            using var dialog = new OnlineDialog("Submit Feedback…", 550);
            dialog.BuildFeedbackForm();
            dialog.ShowDialog(this);
        });
        help.DropDownItems.Add("Track Feedback…", null, (_, _) =>
        {
            using var dialog = new OnlineDialog("Track Feedback…", 390);
            dialog.BuildFeedbackLookup();
            dialog.ShowDialog(this);
        });
    }

    private static void OpenProductWebsite(IWin32Window owner, string page = "")
    {
        var uri = new Uri(ProductWebsite, page);
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ModernMessageDialog.Show(owner, T("The browser could not be opened.") + "\r\n" + uri,
                T("Visit Website"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private sealed class OnlineDialog : ModernDialogForm
    {
        private sealed record Catalog([property: System.Text.Json.Serialization.JsonRequired] OnlineRelease? Latest);
        private sealed record OnlineRelease(string Version, string Description, string Url, string Sha256);
        private sealed record Submission(string Receipt);
        private sealed record FeedbackProgress(int Status, string? Reply);

        private static readonly HttpClient Client = new(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        })
        {
            BaseAddress = ProductWebsite,
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = 2 * 1024 * 1024
        };

        private readonly CancellationTokenSource _lifetime = new();
        private readonly TableLayoutPanel _fields = new()
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 0,
            BackColor = Theme.Panel, Margin = Padding.Empty
        };
        private readonly TextBox _result = new()
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None, BackColor = Theme.Panel, ForeColor = Theme.Text,
            AccessibleName = T("Message details")
        };
        private readonly Button _action;

        public OnlineDialog(string title, int height) : base(T(title), new Size(600, height))
        {
            MinimumSize = new Size(480, height - 40);
            _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
            _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            DialogContent.Controls.Add(_fields);
            CancelButton = AddDialogAction(T("Close"), DialogResult.Cancel);
            _action = AddDialogAction("", DialogResult.None, DialogActionStyle.Primary, () => false);
            _action.Width = 158;
            FormClosed += (_, _) => _lifetime.Cancel();
        }

        public static async Task<(Version Version, string Description)?> LatestDownloadAsync(CancellationToken token)
        {
            var catalog = await RequestAsync<Catalog>("api/catalog", null, token);
            if (catalog.Latest is not { } latest) return null;
            if (!ReleaseNotesManifestCodec.TryParseStrictVersion(latest.Version, out var version) ||
                latest.Sha256 is not { Length: 64 } || !latest.Sha256.All(Uri.IsHexDigit) ||
                latest.Url != $"https://github.com/AlanFEVM/Vector-2D-Animation-Engine/releases/download/v{version}/VectorAnimationEngine-{version}-win-x64.exe")
                throw new JsonException();
            return (version, latest.Description);
        }

        public void BuildUpdateCheck()
        {
            var installed = ReleaseNotesCatalog.CurrentVersion;
            AddResult(string.Format(T("Installed version: {0}"), installed));
            _action.Text = T("Open downloads");
            _action.Click += (_, _) => OpenProductWebsite(this, "#versions");
            Shown += async (_, _) => await RunAsync(async token =>
            {
                if (await LatestDownloadAsync(token) is not { } latest)
                    return T("No downloads are currently available.");
                if (latest.Version <= installed)
                    return string.Format(T("Latest download: {0}"), latest.Version) + "\r\n\r\n" +
                        T("No newer version is available.");
                return string.Format(T("A new version is available: {0}"), latest.Version) + "\r\n\r\n" + latest.Description;
            });
        }

        public void BuildFeedbackForm()
        {
            var type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            type.Items.AddRange([T("Bug report"), T("Feature request"), T("Usage question")]);
            type.SelectedIndex = 0;
            Theme.StyleComboBox(type);
            AddField("Feedback type", type);
            var subject = new ModernTextInput { MaxLength = 120 };
            AddField("Subject", subject);
            var details = new TextBox { Multiline = true, MaxLength = 4000, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
            Theme.StyleTextBox(details);
            AddField("Feedback details", details, 132);
            var contact = new ModernTextInput { MaxLength = 160 };
            AddField("Contact (optional)", contact);
            var version = ReleaseNotesCatalog.CurrentVersion.ToString();
            AddResult(string.Format(T("Your feedback includes the desktop app version ({0})."), version));
            _action.Text = T("Submit feedback");
            string? receipt = null;
            string? requestId = null;
            void ResetRequest(object? sender, EventArgs e) => requestId = null;
            subject.TextChanged += ResetRequest;
            details.TextChanged += ResetRequest;
            contact.TextChanged += ResetRequest;
            type.SelectedIndexChanged += ResetRequest;
            _action.Click += async (_, _) =>
            {
                if (receipt is not null)
                {
                    try { Clipboard.SetText(receipt); }
                    catch (ExternalException) { _result.Focus(); _result.SelectAll(); }
                    return;
                }
                var title = subject.Text.Trim();
                var text = details.Text.Trim();
                if (title.Length == 0 || text.Length == 0)
                {
                    _result.Text = T("Include a subject and feedback details.");
                    return;
                }
                // If a response was lost, retry the same submission without filing a second report.
                requestId ??= Guid.NewGuid().ToString("N");
                var body = new { requestId, title, text, contact = contact.Text.Trim(), type = type.SelectedIndex, source = "桌面软件", version };
                await RunAsync(async token =>
                {
                    var submission = await RequestAsync<Submission>("api/feedback", body, token);
                    if (!IsReceipt(submission.Receipt)) throw new JsonException();
                    receipt = submission.Receipt;
                    return T("Feedback submitted. Save this private receipt to check for replies.") + "\r\n" + receipt;
                });
                if (receipt is null || IsDisposed) return;
                _action.Text = T("Copy receipt");
                subject.ReadOnly = details.ReadOnly = contact.ReadOnly = true;
                type.Enabled = false;
            };
        }

        public void BuildFeedbackLookup()
        {
            var receipt = new ModernTextInput();
            AddField("Receipt code", receipt);
            AddResult(T("Feedback status"));
            _action.Text = T("Check status");
            AcceptButton = _action;
            _action.Click += async (_, _) =>
            {
                var code = receipt.Text.Trim().ToLowerInvariant();
                if (!IsReceipt(code))
                {
                    _result.Text = T("Enter the 32-character receipt code.");
                    return;
                }
                await RunAsync(async token =>
                {
                    var progress = await RequestAsync<FeedbackProgress>("api/track", new { receipt = code }, token);
                    var status = progress.Status switch
                    {
                        1 => T("Awaiting review"),
                        2 => T("Being reviewed"),
                        3 => T("Resolved"),
                        _ => throw new JsonException()
                    };
                    return status + "\r\n\r\n" + progress.Reply;
                }, tracking: true);
            };
        }

        private static bool IsReceipt(string? value) => value is { Length: 32 } && value.All(Uri.IsHexDigit);

        private void AddField(string label, Control field, int height = 42)
        {
            var row = _fields.RowCount++;
            _fields.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            field.Dock = DockStyle.Fill;
            field.AccessibleName = T(label);
            _fields.Controls.Add(new Label
            {
                Dock = DockStyle.Fill, Text = T(label), ForeColor = Theme.Text,
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, row);
            _fields.Controls.Add(field, 1, row);
        }

        private void AddResult(string title)
        {
            var row = _fields.RowCount++;
            _fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            var label = new Label
            {
                Dock = DockStyle.Fill, Text = title, ForeColor = Theme.Muted,
                TextAlign = ContentAlignment.MiddleLeft
            };
            _fields.Controls.Add(label, 0, row);
            _fields.SetColumnSpan(label, 2);
            _fields.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _fields.Controls.Add(_result, 0, _fields.RowCount++);
            _fields.SetColumnSpan(_result, 2);
        }

        private static async Task<TResponse> RequestAsync<TResponse>(string path, object? body, CancellationToken token)
            where TResponse : class
        {
            using var response = body is null
                ? await Client.GetAsync(path, token)
                : await Client.PostAsJsonAsync(path, body, token);
            response.EnsureSuccessStatusCode();
            var value = await response.Content.ReadFromJsonAsync<TResponse>(token);
            token.ThrowIfCancellationRequested();
            return value ?? throw new JsonException();
        }

        private async Task RunAsync(Func<CancellationToken, Task<string>> request, bool tracking = false)
        {
            var token = _lifetime.Token;
            _action.Enabled = false;
            _fields.Enabled = false;
            _result.Text = T("Contacting the server…");
            string message;
            try { message = await request(token); }
            catch (OperationCanceledException) { message = T("Request timed out."); }
            catch (JsonException) { message = T("Unexpected response from the server."); }
            catch (HttpRequestException error)
            {
                message = error.StatusCode switch
                {
                    HttpStatusCode.NotFound when tracking => T("Receipt not found. Check the code."),
                    { } status => string.Format(T("Request failed (HTTP {0})."), (int)status),
                    _ => T("Could not connect. Check your network connection.")
                };
            }
            if (token.IsCancellationRequested || IsDisposed) return;
            _fields.Enabled = true;
            _action.Enabled = true;
            _result.Text = message;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _lifetime.Dispose();
            base.Dispose(disposing);
        }
    }
}
