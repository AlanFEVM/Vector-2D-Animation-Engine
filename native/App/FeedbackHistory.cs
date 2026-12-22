using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VectorAnimationEngine;

// Contact details are sent only to the feedback service. The receipt grants
// access to replies, so protect the entire record under the Windows profile.
internal sealed record FeedbackRecord(
    string Receipt, DateTimeOffset SavedAt, string Title, string Details,
    int? Category, string Version, int Status, string? Reply, DateTimeOffset? CheckedAt);

internal sealed class FeedbackHistory(string directory)
{
    public FeedbackHistory() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Vector2DAnimationEngine", "Feedback")) { }

    internal static bool IsReceipt(string? value) => value is { Length: 32 } && value.All(Uri.IsHexDigit);

    private string FileName(string receipt) => Path.Combine(directory,
        Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(receipt))) + ".feedback");

    public List<FeedbackRecord> Load(out bool incomplete)
    {
        incomplete = false;
        var records = new List<FeedbackRecord>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(directory, "*.feedback"))
            {
                try
                {
                    var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                    var record = JsonSerializer.Deserialize<FeedbackRecord>(bytes);
                    if (record is null || !IsReceipt(record.Receipt) || record.Status is < 1 or > 3 ||
                        record.Category is < 0 or > 2 || record.Title is null || record.Details is null ||
                        !string.Equals(FileName(record.Receipt), path, StringComparison.OrdinalIgnoreCase))
                        throw new JsonException();
                    records.Add(record);
                }
                catch (Exception ex) when (IsStorageError(ex))
                {
                    incomplete = true;
                }
            }
        }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (IsStorageError(ex)) { incomplete = true; }
        return records.OrderByDescending(item => item.SavedAt).ToList();
    }

    public bool TrySave(FeedbackRecord record)
    {
        var path = FileName(record.Receipt);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(record), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            try { File.Delete(temp); }
            catch (Exception cleanup) when (IsStorageError(cleanup)) { }
            return false;
        }
    }

    public bool TryRemove(string receipt)
    {
        try { File.Delete(FileName(receipt)); return true; }
        catch (Exception ex) when (IsStorageError(ex)) { return false; }
    }

    private static bool IsStorageError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException;
}
