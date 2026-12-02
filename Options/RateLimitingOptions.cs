using System.ComponentModel.DataAnnotations;

namespace SocialMediaAppBackend.Options;

public class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    [Range(1, int.MaxValue)]
    public int AuthPermitLimit { get; set; } = 10;

    [Range(1, int.MaxValue)]
    public int WritePermitLimit { get; set; } = 30;

    [Range(1, int.MaxValue)]
    public int UploadPermitLimit { get; set; } = 5;
}
