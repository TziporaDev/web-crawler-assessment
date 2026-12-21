namespace Crawler.Core.Entities;

/// <summary>A link from one page to another.</summary>
public class Edge : AuditableEntity
{
    public Guid JobId { get; set; }
    public long ParentPageId { get; set; }
    public long ChildPageId { get; set; }
}
