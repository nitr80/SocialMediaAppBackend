using System.ComponentModel.DataAnnotations;

namespace SocialMediaAppBackend.DTOs.Auth;

public class LoginDto
{
    private string _username = null!;

    [Required]
    [MaxLength(100)]
    public required string Username
    {
        get => _username;
        set => _username = value?.Trim() ?? null!;
    }

    [Required]
    [MaxLength(72)]
    public required string Password { get; set; }
}