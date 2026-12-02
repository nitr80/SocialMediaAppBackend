using System.ComponentModel.DataAnnotations;

namespace SocialMediaAppBackend.Options;

public class JwtOptions
{
    [Required]
    public string Key { get; set; } = null!;

    [Required]
    public string Issuer { get; set; } = null!;

    [Required]
    public string Audience { get; set; } = null!;

    [Range(1, int.MaxValue)]
    public int AccessTokenMinutes { get; set; } = 60;

    [Range(1, int.MaxValue)]
    public int RefreshTokenDays { get; set; } = 7;
}
