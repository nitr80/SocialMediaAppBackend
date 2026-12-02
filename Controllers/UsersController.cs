using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using SocialMediaAppBackend.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SocialMediaAppBackend.DTOs.User;
using SocialMediaAppBackend.Mappings;
using SocialMediaAppBackend.Models;
using SocialMediaAppBackend.Results;
using SocialMediaAppBackend.Services.Interfaces;

namespace SocialMediaAppBackend.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/[controller]")]
public class UsersController : ControllerBase
{
    private const long MaxProfilePictureRequestSize = 6L * 1024 * 1024;

    private readonly IUsersService _usersService;

    public UsersController(IUsersService usersService)
    {
        _usersService = usersService;
    }

    [Authorize]
    [HttpGet("{id}")]
    public async Task<ActionResult> GetById(int id, CancellationToken cancellationToken = default)
    {
        Result<User> result = await _usersService.GetUserById(id, cancellationToken);

        if (!result.Success)
        {
            return result.ToActionResult(this);
        }

        if (id == User.GetUserId())
        {
            return Ok(UserMappings.ToResponseDto(result.Data!));
        }

        return Ok(UserMappings.ToPublicDto(result.Data!));
    }

    [Authorize]
    [EnableRateLimiting("write")]
    [HttpPatch("me/Bio")]
    public async Task<ActionResult> AddOrUpdateBio(UserBioRequestDto userBioRequestDto, CancellationToken cancellationToken = default)
    {
        Result<bool> result = await _usersService.AddOrUpdateBio(UserMappings.ToBioString(userBioRequestDto), User.GetUserId(), cancellationToken);

        return result.ToActionResult(this);
    }

    [Authorize]
    [EnableRateLimiting("upload")]
    [RequestSizeLimit(MaxProfilePictureRequestSize)]
    [HttpPatch("me/ProfilePicture")]
    public async Task<ActionResult> AddOrUpdateProfilePicture(IFormFile image, CancellationToken cancellationToken = default)
    {
        Result<string> result = await _usersService.AddOrUpdateProfilePicture(image, User.GetUserId(), cancellationToken);

        return result.ToActionResult(this);
    }

    [Authorize]
    [HttpGet]
    public async Task<ActionResult<List<UserPublicDto>>> SearchUsername([FromQuery] string? search, CancellationToken cancellationToken = default)
    {
        Result<List<UserPublicDto>> result = await _usersService.SearchUsername(search, User.GetUserId(), cancellationToken);

        return result.ToActionResult(this);
    }
}