using System.ComponentModel.DataAnnotations;

namespace SocialMediaAppBackend.DTOs.Auth;

public class RegisterDto
{
    private string _username = null!;
    private string _email = null!;

    [Required]
    [MaxLength(100)]
    [RegularExpression(@"^[a-zA-Z0-9_.]{3,100}$",
        ErrorMessage = "Username must be 3-100 characters and contain only letters, numbers, underscores, and periods")]
    public required string Username
    {
        get => _username;
        set => _username = value?.Trim() ?? null!;
    }

    [Required]
    [EmailAddress]
    [MaxLength(254)]
    public required string Email
    {
        get => _email;
        set => _email = value?.Trim() ?? null!;
    }

    [Required]
    [MinLength(8, ErrorMessage = "Password must be at least 8 characters long")]
    [MaxLength(72, ErrorMessage = "Password cannot exceed 72 characters")]
    [RegularExpression(@"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[!@#$%^&*()-+]).+$",
        ErrorMessage = "Password must contain at least one uppercase letter, one lowercase letter, one number, and one special character")]
    public required string Password { get; set; }
}