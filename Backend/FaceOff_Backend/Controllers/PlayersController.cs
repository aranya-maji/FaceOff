using FaceOff_Backend.Contracts;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Storage;
using FaceOff_Backend.Services.Validation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FaceOff_Backend.Controllers;

[ApiController]
[Route("api/players")]
public sealed class PlayersController(FileStore fileStore, IOptions<LimitsOptions> limits) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Player>>> Get(CancellationToken cancellationToken)
    {
        var players = await fileStore.GetPlayersAsync(cancellationToken);
        return Ok(players);
    }

    [HttpGet("{name}")]
    public async Task<ActionResult<Player>> GetByName(string name, CancellationToken cancellationToken)
    {
        var players = await fileStore.GetPlayersAsync(cancellationToken);
        var player = players.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        return player is null ? NotFound() : Ok(player);
    }

    [HttpPost]
    public async Task<ActionResult<Player>> Create(CreatePlayerRequest request, CancellationToken cancellationToken)
    {
        var errors = LibraryInputValidator.ValidateProfile(request.Name, request.Persona, request.Taste, limits.Value);
        if (errors.Count > 0)
        {
            var problem = new ProblemDetails { Status = StatusCodes.Status400BadRequest, Title = "Validation failed." };
            problem.Extensions["errors"] = errors;
            return BadRequest(problem);
        }

        var player = new Player
        {
            Name = request.Name!,
            Persona = request.Persona!,
            Taste = request.Taste!,
            StrongTopics = request.StrongTopics ?? [],
            TopicStats = new Dictionary<string, List<PlayerTopicStat>>(StringComparer.Ordinal),
            LessonNotes = new Dictionary<string, PlayerTopicNotes>(StringComparer.Ordinal)
        };
        if (!await fileStore.CreatePlayerAsync(player, cancellationToken))
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = $"A judge or player named '{player.Name}' already exists."
            });
        }

        return CreatedAtAction(nameof(GetByName), new { name = player.Name }, player);
    }
}
