namespace Crawler.Core.Entities;

/// <summary>Every table has these columns (UTC). They are set by AuditInterceptor, never by hand.</summary>
public abstract class AuditableEntity
{
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
