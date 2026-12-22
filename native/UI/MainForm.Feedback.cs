using System.Runtime.InteropServices;
using System.Text.Json;
using static VectorAnimationEngine.UiLocalization;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private sealed partial class OnlineDialog
    {
        private readonly FeedbackHistory _history = new();

        private static string CategoryName(int category) => category switch
        {
            0 => T("Bug report"),
            1 => T("Feature request"),
            2 => T("Usage question"),
            _ => throw new JsonException()
        };

        private static string StatusName(int status) => status switch
        {
            1 => T("Awaiting review"),
            2 => T("Being reviewed"),
            3 => T("Resolved"),
            _ => throw new JsonException()
        };

        private void Row(Control control, int height, SizeType sizing = SizeType.Absolute)
        {
            control.Dock = DockStyle.Fill;
            control.Margin = Padding.Empty;
            _fields.RowStyles.Add(new RowStyle(sizing, height));
            _fields.Controls.Add(control, 0, _fields.RowCount++);
        }

        private static TableLayoutPanel Pair(Control left, Control right, int width)
        {
            var row = new TableLayoutPanel { ColumnCount = 2, RowCount = 1 };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.Dock = right.Dock = DockStyle.Fill;
            left.Margin = Padding.Empty;
            right.Margin = new Padding(8, 0, 0, 0);
            row.Controls.Add(left, 0, 0);
            row.Controls.Add(right, 1, 0);
            return row;
        }

        private static Label Caption(string text, bool secondary = false) => new()
        {
            Text = text, AutoEllipsis = true, UseMnemonic = false,
            TextAlign = secondary ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft,
            ForeColor = secondary ? Theme.PanelSecondaryText : Theme.Text
        };

        private void MessageRow(string hint)
        {
            _result.ScrollBars = ScrollBars.None;
            _result.ForeColor = Theme.PanelSecondaryText;
            _result.Text = hint;
            Row(_result, 50);
            _result.Margin = new Padding(0, 10, 0, 0);
        }

        private static void CopyCode(string code, Control field, Action selectAll)
        {
            try { Clipboard.SetText(code); }
            catch (ExternalException) { field.Focus(); selectAll(); }
        }

        public void BuildFeedbackForm()
        {
            var version = ReleaseNotesCatalog.CurrentVersion.ToString();
            Row(Pair(Caption(T("Feedback type")), Caption("Vector 2D  ·  v" + version, true), 180), 26);
            var categories = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, AccessibleName = T("Feedback type") };
            categories.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            int type = 0;
            string? requestId = null;
            for (var index = 0; index < 3; index++)
            {
                var id = index;
                var button = new SegmentedButton
                {
                    Text = CategoryName(id), Dock = DockStyle.Fill, ShowSelectionIndicator = true,
                    AccessibleRole = AccessibleRole.RadioButton, Margin = new Padding(id == 0 ? 0 : 6, 0, 0, 0)
                };
                Theme.StyleSegmentedButton(button, id == type);
                button.Click += (_, _) =>
                {
                    if (type == id) return;
                    type = id;
                    requestId = null;
                    foreach (Button item in categories.Controls)
                        Theme.StyleSegmentedButton(item, item == button);
                };
                categories.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
                categories.Controls.Add(button, id, 0);
            }
            Row(categories, 36);
            Row(Caption(T("Subject")), 32);
            var subject = new ModernTextInput
            {
                MaxLength = 120, AccessibleName = T("Subject"), PlaceholderText = T("Summarize your feedback")
            };
            Row(subject, 36);
            var count = Caption("0 / 4000", true);
            Row(Pair(Caption(T("Feedback details")), count, 120), 32);
            var details = new ModernTextInput
            {
                Multiline = true, MaxLength = 4000, AccessibleName = T("Feedback details"),
                PlaceholderText = T("What did you expect? What happened instead?")
            };
            Row(details, 100, SizeType.Percent);
            Row(Caption(T("Contact (optional)")), 32);
            var contact = new ModernTextInput
            {
                MaxLength = 160, AccessibleName = T("Contact (optional)"), PlaceholderText = T("Email or another way to reach you")
            };
            Row(contact, 36);
            var hint = T("Includes the app version. Your report and receipt are saved on this device.");
            MessageRow(hint);
            _action.Text = T("Submit feedback");
            string? receipt = null;
            void Edited(object? sender, EventArgs e)
            {
                requestId = null;
                _result.Text = hint;
            }
            subject.TextChanged += Edited;
            details.TextChanged += Edited;
            details.TextChanged += (_, _) => count.Text = $"{details.Text.Length} / 4000";
            contact.TextChanged += Edited;
            Shown += (_, _) => subject.Focus();
            // Once the POST is sent, closing before the response can lose the only receipt.
            FormClosing += (_, e) =>
            {
                if (!_action.Enabled && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    _result.Text = T("Waiting for the receipt. The window can close when the request finishes.");
                }
            };
            _action.Click += async (_, _) =>
            {
                if (receipt is not null)
                {
                    CopyCode(receipt, _result, _result.SelectAll);
                    return;
                }
                var title = subject.Text.Trim();
                var text = details.Text.Trim();
                if (title.Length == 0 || text.Length == 0)
                {
                    _result.Text = T("Include a subject and feedback details.");
                    (title.Length == 0 ? subject : details).Focus();
                    return;
                }
                // Retry a lost response with the same id until a field changes.
                requestId ??= Guid.NewGuid().ToString("N");
                var body = new { requestId, title, text, contact = contact.Text.Trim(), type, source = "桌面软件", version };
                await RunAsync(async token =>
                {
                    var submission = await RequestAsync<Submission>("api/feedback", body, token);
                    if (!FeedbackHistory.IsReceipt(submission.Receipt)) throw new JsonException();
                    receipt = submission.Receipt.ToLowerInvariant();
                    var record = new FeedbackRecord(receipt, DateTimeOffset.UtcNow, title, text, type, version, 1, null, null);
                    var message = _history.TrySave(record)
                        ? T("Submitted. Open Track Feedback to see replies.")
                        : T("Submitted, but local save failed. Copy your receipt now.");
                    return message + "\r\n" + receipt;
                });
                if (receipt is null || IsDisposed) return;
                _action.Text = T("Copy receipt");
                subject.ReadOnly = details.ReadOnly = contact.ReadOnly = true;
                var confirmed = Caption(CategoryName(type) + "  ·  " + T("Awaiting review"));
                confirmed.ForeColor = Theme.AccentLabel;
                confirmed.BackColor = Theme.AccentSurface;
                confirmed.Padding = new Padding(10, 0, 0, 0);
                confirmed.Margin = Padding.Empty;
                confirmed.Dock = DockStyle.Fill;
                categories.Dispose();
                _fields.Controls.Add(confirmed, 0, 1);
            };
        }

        public void BuildFeedbackLookup()
        {
            var records = _history.Load(out var incomplete);
            var history = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = T("On this device") };
            Theme.StyleComboBox(history);
            Theme.StyleComboBoxSelection(history, Font.Size, 36);
            var remove = new Button { Text = T("Remove locally") };
            Theme.StyleStandardButton(remove);
            Row(Caption(T("On this device")), 26);
            Row(Pair(history, remove, 144), 36);
            Row(Caption(T("Receipt code")), 32);
            var receipt = new ModernTextInput
            {
                AccessibleName = T("Receipt code"), PlaceholderText = T("Paste a 32-character receipt")
            };
            var copy = new Button { Text = T("Copy receipt") };
            Theme.StyleStandardButton(copy);
            Row(Pair(receipt, copy, 144), 36);
            var status = Caption("");
            status.ForeColor = Theme.AccentLabel;
            var checkedAt = Caption("", true);
            Row(Pair(status, checkedAt, 210), 38);
            var reply = new ModernTextInput { Multiline = true, ReadOnly = true, AccessibleName = T("Public reply") };
            Row(reply, 50, SizeType.Percent);
            var original = Caption(T("Feedback details"));
            var originalRow = _fields.RowCount;
            Row(original, 34);
            var details = new ModernTextInput { Multiline = true, ReadOnly = true, AccessibleName = T("Feedback details") };
            Row(details, 50, SizeType.Percent);
            if (!records.Any(item => item.Category is not null))
            {
                MinimumSize = new Size(MinimumSize.Width, 390);
                Height = 430;
            }
            var hint = T("Select a saved report or paste a receipt. Check status to get the latest reply.");
            MessageRow(incomplete ? T("Some local records could not be read.") : hint);
            _action.Text = T("Check status");
            AcceptButton = _action;

            string Code() => receipt.Text.Trim().ToLowerInvariant();
            FeedbackRecord? Find(string code) => records.Find(item => item.Receipt == code);
            void Display(FeedbackRecord? item)
            {
                remove.Enabled = item is not null;
                copy.Enabled = FeedbackHistory.IsReceipt(Code());
                status.Text = item is null ? T("Public reply") : T("Public reply") + "  ·  " + StatusName(item.Status);
                checkedAt.Text = item?.CheckedAt is { } time
                    ? string.Format(T("Checked {0:g}"), time.ToLocalTime()) : "";
                reply.ForeColor = string.IsNullOrWhiteSpace(item?.Reply) ? Theme.PanelSecondaryText : Theme.Text;
                reply.Text = item is null ? T("Check status to see a reply.")
                    : string.IsNullOrWhiteSpace(item.Reply) ? T("No reply yet.") : item.Reply;
                var hasOriginal = item?.Category is not null;
                original.Visible = details.Visible = hasOriginal;
                _fields.RowStyles[originalRow].Height = hasOriginal ? 34 * DeviceDpi / 96f : 0;
                _fields.RowStyles[originalRow + 1].Height = hasOriginal ? 50 : 0;
                original.Text = item?.Category is int category ? $"{CategoryName(category)}  ·  v{item.Version}" : T("Feedback details");
                details.Text = item?.Category is null ? "" : item.Title + "\r\n\r\n" + item.Details;
            }

            bool updating = false;
            void Populate(FeedbackRecord? selected)
            {
                updating = true;
                history.Items.Clear();
                foreach (var item in records)
                {
                    var title = item.Title.Length == 0 ? T("Receipt code") + " …" + item.Receipt[^6..] : item.Title;
                    history.Items.Add($"{item.SavedAt.ToLocalTime():yyyy-MM-dd}   ·   {title}");
                }
                history.Items.Add(records.Count == 0 ? T("No saved reports") : T("Use another receipt"));
                history.Enabled = records.Count > 0;
                Theme.UpdateComboBoxDropDownHeight(history);
                history.SelectedIndex = selected is null ? records.Count : records.IndexOf(selected);
                receipt.Text = selected?.Receipt ?? "";
                updating = false;
                Display(selected);
            }
            Populate(records.FirstOrDefault());
            if (records.Count == 0) Shown += (_, _) => receipt.Focus();
            history.SelectedIndexChanged += (_, _) =>
            {
                if (updating) return;
                var item = records.ElementAtOrDefault(history.SelectedIndex);
                updating = true;
                receipt.Text = item?.Receipt ?? "";
                updating = false;
                Display(item);
                _result.Text = hint;
                if (item is null) receipt.Focus();
            };
            receipt.TextChanged += (_, _) =>
            {
                if (updating) return;
                var item = Find(Code());
                updating = true;
                history.SelectedIndex = item is null ? records.Count : records.IndexOf(item);
                updating = false;
                Display(item);
                _result.Text = hint;
            };
            copy.Click += (_, _) => CopyCode(Code(), receipt, receipt.SelectAll);
            remove.Click += (_, _) =>
            {
                if (Find(Code()) is not { } item || ModernMessageDialog.Show(this,
                    T("Delete the local copy? The server keeps the report. Keep your receipt to check it again."),
                    T("Remove locally"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                if (!_history.TryRemove(item.Receipt))
                {
                    _result.Text = T("Could not remove the local copy.");
                    return;
                }
                records.Remove(item);
                Populate(records.FirstOrDefault());
                _result.Text = hint;
            };
            _action.Click += async (_, _) =>
            {
                var code = Code();
                if (!FeedbackHistory.IsReceipt(code))
                {
                    _result.Text = T("Enter the 32-character receipt code.");
                    receipt.Focus();
                    return;
                }
                await RunAsync(async token =>
                {
                    var progress = await RequestAsync<FeedbackProgress>("api/track", new { receipt = code }, token);
                    if (progress.Status is < 1 or > 3) throw new JsonException();
                    var now = DateTimeOffset.UtcNow;
                    var previous = Find(code);
                    var item = previous is null
                        ? new FeedbackRecord(code, now, "", "", null, "", progress.Status, progress.Reply, now)
                        : previous with { Status = progress.Status, Reply = progress.Reply, CheckedAt = now };
                    if (previous is null) records.Insert(0, item);
                    else records[records.IndexOf(previous)] = item;
                    Populate(item);
                    return _history.TrySave(item) ? T("Status updated and saved on this device.")
                        : T("Status updated, but local save failed. Keep your receipt.");
                }, tracking: true);
            };
        }
    }
}
