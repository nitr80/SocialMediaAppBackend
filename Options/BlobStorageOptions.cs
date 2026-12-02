using System.ComponentModel.DataAnnotations;

namespace SocialMediaAppBackend.Options;

public class BlobStorageOptions
{
    public const string SectionName = "BlobStorage";

    [MaxLength(255)]
    public string BucketName { get; set; } = string.Empty;

    [MaxLength(64)]
    public string Region { get; set; } = "auto";

    [MaxLength(255)]
    public string AccessKey { get; set; } = string.Empty;

    [MaxLength(255)]
    public string SecretKey { get; set; } = string.Empty;

    [Url]
    public string? ServiceUrl { get; set; }

    [Url]
    public string? PublicBaseUrl { get; set; }

    public bool ForcePathStyle { get; set; } = false;
}
