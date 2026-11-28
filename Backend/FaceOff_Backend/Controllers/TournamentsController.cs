using FaceOff_Backend.Contracts;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Services.Ollama;
using FaceOff_Backend.Services.Orchestration;
using FaceOff_Backend.Services.Storage;
using Microsoft.AspNetCore.Mvc;

namespace FaceOff_Backend.Controllers;

[ApiController]
[Route("api/tournaments")]
public sealed class TournamentsController(
    TournamentCreationService tournamentCreationService,
    FileStore fileStore,
    IOllamaClient ollamaClient,
    TournamentRunner tournamentRunner) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TournamentHistoryItem>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<TournamentHistoryItem>>> GetHistory(CancellationToken cancellationToken)
    {
        var tournaments = await fileStore.GetTournamentHistoryAsync(cancellationToken);
        return Ok(tournaments);
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(TournamentState), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TournamentState>> Get(string id, CancellationToken cancellationToken)
    {
        var state = await fileStore.GetTournamentStateAsync(id, cancellationToken);
        return state is null ? NotFound() : Ok(state);
    }

    [HttpGet("{id}/matches/{matchId}")]
    [ProducesResponseType(typeof(TournamentMatchDetails), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TournamentMatchDetails>> GetMatch(
        string id,
        string matchId,
        CancellationToken cancellationToken)
    {
        var state = await fileStore.GetTournamentStateAsync(id, cancellationToken);
        var matchLocation = state?.Chart?.Rounds
            .SelectMany(round => round.Matches.Select(match => (Round: round.Round, Match: match)))
            .FirstOrDefault(item => string.Equals(item.Match.Id, matchId, StringComparison.Ordinal));
        if (state?.Chart is null || matchLocation is null || matchLocation.Value.Match is null)
        {
            return NotFound();
        }

        var (roundNumber, match) = matchLocation.Value;
        var scores = await fileStore.GetMatchScoresAsync(id, roundNumber, matchId, cancellationToken);
        var result = new TournamentMatchDetails(
            match.Id,
            roundNumber,
            match.A,
            match.B,
            await fileStore.GetMatchEntryAsync(id, roundNumber, matchId, match.A, cancellationToken),
            await fileStore.GetMatchEntryAsync(id, roundNumber, matchId, match.B, cancellationToken),
            scores?.FirstPlayer ?? match.FirstPlayer,
            scores?.Judges ?? [],
            scores?.Aggregates ?? match.Aggregates,
            scores?.Tie ?? match.TieVote,
            scores?.TieVotes ?? [],
            await fileStore.GetMatchNarrationAsync(id, roundNumber, matchId, cancellationToken));
        return Ok(result);
    }

    [HttpPost]
    public async Task<IActionResult> Create(TournamentSetup request, CancellationToken cancellationToken)
    {
        var result = await tournamentCreationService.CreateAsync(request, cancellationToken);
        if (result.Succeeded)
        {
            return Created($"/api/tournaments/{result.State!.Id}", result.State);
        }

        var problem = CreateProblem(StatusCodes.Status422UnprocessableEntity, "Tournament setup could not be completed.", result.Errors);
        if (result.State is not null)
        {
            problem.Extensions["tournamentId"] = result.State.Id;
        }

        return UnprocessableEntity(problem);
    }

    [HttpPost("{id}/start")]
    public async Task<IActionResult> Start(string id, CancellationToken cancellationToken)
    {
        var state = await fileStore.GetTournamentStateAsync(id, cancellationToken);
        if (state is null)
        {
            return NotFound();
        }

        if (state.Status != TournamentStatus.Ready)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Tournament is not ready to start."
            });
        }

        var health = await ollamaClient.GetHealthAsync(cancellationToken);
        if (!health.OllamaRunning || health.Missing.Count > 0)
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Ollama is unavailable or required models are missing.",
                Detail = health.OllamaRunning
                    ? "Pull the configured models before starting the tournament."
                    : "Start Ollama before starting the tournament."
            };
            problem.Extensions["missingModels"] = health.Missing;
            problem.Extensions["availableModels"] = health.AvailableModels;
            return StatusCode(StatusCodes.Status503ServiceUnavailable, problem);
        }

        if (!tournamentRunner.TryQueue(id))
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Another tournament is already running."
            });
        }

        return Accepted($"/api/tournaments/{id}", new { id, status = TournamentStatus.Running });
    }

    [HttpPost("{id}/resume")]
    public async Task<IActionResult> Resume(string id, CancellationToken cancellationToken)
    {
        var state = await fileStore.GetTournamentStateAsync(id, cancellationToken);
        if (state is null)
        {
            return NotFound();
        }

        if (state.Status is not (TournamentStatus.PausedError or TournamentStatus.Paused))
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Tournament is not paused."
            });
        }

        var health = await ollamaClient.GetHealthAsync(cancellationToken);
        if (!health.OllamaRunning || health.Missing.Count > 0)
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Ollama is unavailable or required models are missing.",
                Detail = health.OllamaRunning
                    ? "Pull the configured models before resuming the tournament."
                    : "Start Ollama before resuming the tournament."
            };
            problem.Extensions["missingModels"] = health.Missing;
            problem.Extensions["availableModels"] = health.AvailableModels;
            return StatusCode(StatusCodes.Status503ServiceUnavailable, problem);
        }

        if (!tournamentRunner.TryQueue(id))
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Another tournament is already running."
            });
        }

        return Accepted($"/api/tournaments/{id}", new { id, status = TournamentStatus.Running });
    }

    [HttpPost("{id}/rebuild-bracket")]
    public async Task<IActionResult> RebuildBracket(
        string id,
        RebuildBracketRequest request,
        CancellationToken cancellationToken)
    {
        var result = await tournamentCreationService.RebuildBracketAsync(id, request.FormatText, cancellationToken);
        if (result.NotFound)
        {
            return NotFound();
        }

        if (result.Conflict)
        {
            return Conflict(CreateProblem(StatusCodes.Status409Conflict, "Tournament state does not allow bracket rebuilding.", result.Errors));
        }

        if (!result.Succeeded)
        {
            var problem = CreateProblem(StatusCodes.Status422UnprocessableEntity, "The bracket could not be rebuilt.", result.Errors);
            if (result.State is not null)
            {
                problem.Extensions["tournamentId"] = result.State.Id;
            }

            return UnprocessableEntity(problem);
        }

        return Ok(result.State);
    }

    [HttpPut("{id}/stipulations")]
    public async Task<IActionResult> SetStipulations(
        string id,
        Dictionary<string, string?> stipulations,
        CancellationToken cancellationToken)
    {
        var result = await tournamentCreationService.SetStipulationsAsync(id, stipulations, cancellationToken);
        if (result.NotFound)
        {
            return NotFound();
        }

        if (result.Conflict)
        {
            return Conflict(CreateProblem(StatusCodes.Status409Conflict, "Tournament state does not allow stipulation updates.", result.Errors));
        }

        if (!result.Succeeded)
        {
            return BadRequest(CreateProblem(StatusCodes.Status400BadRequest, "Stipulations are invalid.", result.Errors));
        }

        return Ok(result.State);
    }

    private static ProblemDetails CreateProblem(int status, string title, IReadOnlyList<FieldError> errors)
    {
        var problem = new ProblemDetails { Status = status, Title = title };
        problem.Extensions["errors"] = errors;
        return problem;
    }
}
