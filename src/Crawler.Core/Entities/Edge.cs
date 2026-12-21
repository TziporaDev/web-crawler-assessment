namespace Crawler.Core.Entities;

/// <summary>A link from one page to another.</summary>
public class Edge : AuditableEntity
{
    public Guid JobId { get; set; }
    public long ParentPageId { get; set; }
    public long ChildPageId { get; set; }

    /// <summary>Set it for a page that is not saved yet: EF then fills <see cref="ChildPageId"/>.</summary>
    public Page? ChildPage { get; set; }
}
