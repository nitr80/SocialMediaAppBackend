using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using SocialMediaAppBackend.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SocialMediaAppBackend.Results;
using SocialMediaAppBackend.Services.Interfaces;

[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/Posts/{postId}/Likes")]
[Authorize]
public class LikesController : ControllerBase
{
    private readonly ILikesService _likesService;

    public LikesController(ILikesService likesService)
    {
        _likesService = likesService;
    }

    [HttpGet]
    public async Task<ActionResult<bool>> Get(int postId, CancellationToken cancellationToken = default)
    {
        Result<bool> result = await _likesService.GetLike(postId, User.GetUserId(), cancellationToken);

        return result.ToActionResult(this);
    }

    [HttpGet("/v{version:apiVersion}/Posts/me/Likes")]
    public async Task<ActionResult<List<int>>> GetAll(CancellationToken cancellationToken = default)
    {
        Result<List<int>> result = await _likesService.GetAllLikedPostIdsByUserId(User.GetUserId(), cancellationToken);

        return result.ToActionResult(this);
    }

    [EnableRateLimiting("write")]
    [HttpPost]
    public async Task<ActionResult> LikePostResource(int postId, CancellationToken cancellationToken = default)
    {
        Result<bool> result = await _likesService.LikePost(postId, User.GetUserId(), cancellationToken);

        return result.ToActionResult(this);
    }

    [EnableRateLimiting("write")]
    [HttpDelete]
    public async Task<ActionResult> UnlikePostResource(int postId, CancellationToken cancellationToken = default)
    {
        Result<bool> result = await _likesService.UnlikePost(postId, User.GetUserId(), cancellationToken);

        if (!result.Success)
        {
            return result.ToActionResult(this);
        }

        return NoContent();
    }
}