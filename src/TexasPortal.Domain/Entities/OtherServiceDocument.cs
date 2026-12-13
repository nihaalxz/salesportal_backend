using System;

namespace TexasPortal.Domain.Entities;

public class OtherServiceDocument
{
    public long Id { get; set; }
    public long OtherServiceId { get; set; }
    public string DocumentType { get; set; } = null!;
    public string FileName { get; set; } = null!;
    public string DocumentPath { get; set; } = null!;
    public string? ContentType { get; set; }
    public long FileSizeBytes { get; set; }
    public long UploadedBy { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    // Navigation properties
    public OtherService OtherService { get; set; } = null!;
}
