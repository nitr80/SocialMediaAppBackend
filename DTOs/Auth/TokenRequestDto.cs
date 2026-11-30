using System.ComponentModel.DataAnnotations;

namespace SocialMediaAppBackend.DTOs.Auth;

public class TokenRequestDto
{
    [Required]
    [MaxLength(128)]
    public string RefreshToken { get; set; } = string.Empty;
}