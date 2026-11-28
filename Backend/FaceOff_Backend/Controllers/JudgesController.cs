using FaceOff_Backend.Contracts;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Storage;
using FaceOff_Backend.Services.Validation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FaceOff_Backend.Controllers;

[ApiController]
[Route("api/judges")]
public sealed class JudgesController(FileStore fileStore, IOptions<LimitsOptions> limits) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Judge>>> Get(CancellationToken cancellationToken)
    {
        var judges = await fileStore.GetJudgesAsync(cancellationToken);
        return Ok(judges);
    }

    [HttpPost]
    public async Task<ActionResult<Judge>> Create(CreateJudgeRequest request, CancellationToken cancellationToken)
    {
        var errors = LibraryInputValidator.ValidateProfile(request.Name, request.Persona, request.Taste, limits.Value);
        if (errors.Count > 0)
        {
            var problem = new ProblemDetails { Status = StatusCodes.Status400BadRequest, Title = "Validation failed." };
            problem.Extensions["errors"] = errors;
            return BadRequest(problem);
        }

        var judge = new Judge
        {
            Name = request.Name!,
            Persona = request.Persona!,
            Taste = request.Taste!
        };
        if (!await fileStore.CreateJudgeAsync(judge, cancellationToken))
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = $"A judge or player named '{judge.Name}' already exists."
            });
        }

        return Created("/api/judges", judge);
    }
}
