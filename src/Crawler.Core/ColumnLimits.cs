namespace Crawler.Core;

/// <summary>Column sizes of the database (DESIGN.md section 3). Text that is longer must be cut before it is saved.</summary>
public static class ColumnLimits
{
    /// <summary>Jobs.Url and Pages.NormalizedUrl. Longer URLs are rejected (job) or not stored (links).</summary>
    public const int Url = 2048;

    /// <summary>Jobs.FailureReason and Pages.Error: text for people, so cutting it is harmless.</summary>
    public const int Message = 1000;

    public static string? Truncate(string? text, int maxLength = Message) =>
        text is null || text.Length <= maxLength ? text : string.Concat(text.AsSpan(0, maxLength - 3), "...");
}
