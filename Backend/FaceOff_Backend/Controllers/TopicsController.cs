using FaceOff_Backend.Domain;
using FaceOff_Backend.Services.Storage;
using Microsoft.AspNetCore.Mvc;

namespace FaceOff_Backend.Controllers;

[ApiController]
[Route("api/topics")]
public sealed class TopicsController(FileStore fileStore) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Topic>>> Get(CancellationToken cancellationToken)
    {
        var topics = await fileStore.GetTopicsAsync(cancellationToken);
        return Ok(topics);
    }
}
