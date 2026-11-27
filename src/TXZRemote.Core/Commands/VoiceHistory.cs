using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Commands;

public static class VoiceHistory
{
    public static IReadOnlyList<VoiceHistoryEntry> Update(
        IReadOnlyList<VoiceHistoryEntry> entries,
        string text,
        DateTimeOffset? now = null,
        int limit = 50)
    {
        var value = JsText.Trim(text);
        if (value.Length == 0)
        {
            return entries;
        }

        var timestamp = now ?? DateTimeOffset.UtcNow;
        var updated = entries.ToList();
        var index = updated.FindIndex(
            entry => string.Equals(entry.Text, value, StringComparison.Ordinal));
        if (index >= 0)
        {
            var current = updated[index];
            updated[index] = current with
            {
                UseCount = current.UseCount + 1,
                LastUsed = timestamp
            };
        }
        else
        {
            updated.Add(new VoiceHistoryEntry(value, 1, timestamp, false));
        }

        var sorted = updated
            .OrderByDescending(entry => entry.IsFavorite)
            .ThenByDescending(entry => entry.LastUsed)
            .ToList();
        var favorites = sorted.Where(entry => entry.IsFavorite).ToList();
        var others = sorted.Where(entry => !entry.IsFavorite).ToList();
        var ordinaryLimit = Math.Max(0, limit - favorites.Count);
        favorites.AddRange(others.Take(ordinaryLimit));
        return favorites;
    }

    public static IReadOnlyList<VoiceHistoryEntry> ToggleFavorite(
        IReadOnlyList<VoiceHistoryEntry> entries,
        string text,
        DateTimeOffset? now = null)
    {
        var value = JsText.Trim(text);
        if (value.Length == 0)
        {
            return entries;
        }

        var timestamp = now ?? DateTimeOffset.UtcNow;
        var updated = entries.ToList();
        var index = updated.FindIndex(
            entry => string.Equals(entry.Text, value, StringComparison.Ordinal));
        if (index >= 0)
        {
            var current = updated[index];
            updated[index] = current with { IsFavorite = !current.IsFavorite };
        }
        else
        {
            updated.Add(new VoiceHistoryEntry(value, 0, timestamp, true));
        }

        return updated
            .OrderByDescending(entry => entry.IsFavorite)
            .ThenByDescending(entry => entry.LastUsed)
            .ToList();
    }

    public static bool IsFavorite(
        IReadOnlyList<VoiceHistoryEntry> entries,
        string text)
    {
        var value = JsText.Trim(text);
        return entries.Any(
            entry => string.Equals(entry.Text, value, StringComparison.Ordinal) &&
                entry.IsFavorite);
    }
}
