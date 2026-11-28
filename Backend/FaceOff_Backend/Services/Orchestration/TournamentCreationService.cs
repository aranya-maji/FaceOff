using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using FaceOff_Backend.Contracts;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Logging;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Bracket;
using FaceOff_Backend.Services.Ollama;
using FaceOff_Backend.Services.Prompts;
using FaceOff_Backend.Services.Storage;
using FaceOff_Backend.Services.Validation;
using Microsoft.Extensions.Options;

namespace FaceOff_Backend.Services.Orchestration;

public sealed class TournamentCreationService(
    FileStore fileStore,
    SetupValidator setupValidator,
    BracketBuilder bracketBuilder,
    IOllamaClient ollamaClient,
    CallLogger callLogger,
    IOptions<OllamaOptions> ollamaOptions)
{
    public async Task<TournamentOperationResult> CreateAsync(TournamentSetup request, CancellationToken cancellationToken)
    {
        var topics = await fileStore.GetTopicsAsync(cancellationToken);
        var validationErrors = setupValidator.Validate(request, topics);
        if (validationErrors.Count > 0)
        {
            return new TournamentOperationResult(null, validationErrors);
        }

        var savedJudgesTask = fileStore.GetJudgesAsync(cancellationToken);
        var savedPlayersTask = fileStore.GetPlayersAsync(cancellationToken);
        await Task.WhenAll(savedJudgesTask, savedPlayersTask);
        var savedJudgeNames = savedJudgesTask.Result
            .Select(judge => judge.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var savedPlayerNames = savedPlayersTask.Result
            .Select(player => player.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var profileErrors = new List<FieldError>();
        for (var index = 0; index < request.Judges!.Count; index++)
        {
            var name = request.Judges[index]?.Name;
            if (!string.IsNullOrWhiteSpace(name) && !savedJudgeNames.Contains(name))
            {
                profileErrors.Add(new FieldError($"judges[{index}].name", "Judge name must exist in Judges.json."));
            }
        }

        for (var index = 0; index < request.Players!.Count; index++)
        {
            var name = request.Players[index]?.Name;
            if (!string.IsNullOrWhiteSpace(name) && !savedPlayerNames.Contains(name))
            {
                profileErrors.Add(new FieldError($"players[{index}].name", "Player name must exist in Players.json."));
            }
        }

        if (profileErrors.Count > 0)
        {
            return new TournamentOperationResult(null, profileErrors);
        }

        var topic = topics.Single(item => item.Name == request.Topic);
        var setup = new TournamentSetupSnapshot
        {
            CreatedAt = DateTimeOffset.UtcNow,
            Topic = topic.Name,
            TopicDescription = topic.Description,
            MaxWords = topic.MaxWords,
            HostName = request.HostName!,
            GlobalStipulation = request.GlobalStipulation ?? string.Empty,
            FormatText = request.FormatText ?? string.Empty,
            Aggregation = request.Aggregation!,
            Scale = 10,
            Judges = request.Judges!.Select(judge => new Judge
            {
                Name = judge.Name,
                Persona = judge.Persona,
                Taste = judge.Taste
            }).ToList(),
            Players = request.Players!.Select(player => new TournamentPlayerSnapshot
            {
                Name = player.Name,
                Persona = player.Persona,
                Taste = player.Taste,
                StrongTopics = player.StrongTopics?.ToList() ?? []
            }).ToList()
        };

        setup = await fileStore.CreateTournamentDraftAsync(setup, cancellationToken);
        var hostReply = await RequestBracketAsync(setup, setup.FormatText, cancellationToken);
        if (!hostReply.IsValid)
        {
            var state = await fileStore.GetTournamentStateAsync(setup.Id, cancellationToken);
            return new TournamentOperationResult(state,
                [new FieldError("formatText", hostReply.Error ?? "The host could not create a valid bracket.")]);
        }

        var bracketResult = BuildChart(setup, hostReply.Value!);
        if (bracketResult.Chart is null)
        {
            var state = await fileStore.GetTournamentStateAsync(setup.Id, cancellationToken);
            return new TournamentOperationResult(state, [new FieldError("formatText", bracketResult.Error!)]);
        }

        await fileStore.WriteTournamentAsync(setup, bracketResult.Chart, cancellationToken);
        return new TournamentOperationResult(
            await fileStore.GetTournamentStateAsync(setup.Id, cancellationToken), []);
    }

    public async Task<TournamentOperationResult> RebuildBracketAsync(
        string tournamentId,
        string? formatText,
        CancellationToken cancellationToken)
    {
        var state = await fileStore.GetTournamentStateAsync(tournamentId, cancellationToken);
        if (state is null)
        {
            return new TournamentOperationResult(null, [], NotFound: true);
        }

        if (state.Status is not (TournamentStatus.Drafting or TournamentStatus.BracketReady))
        {
            return new TournamentOperationResult(state,
                [new FieldError("status", "The bracket can only be rebuilt before the tournament is Ready.")],
                Conflict: true);
        }

        var requestedFormat = formatText ?? string.Empty;
        var hostReply = await RequestBracketAsync(state.Setup, requestedFormat, cancellationToken);
        if (!hostReply.IsValid)
        {
            return new TournamentOperationResult(state,
                [new FieldError("formatText", hostReply.Error ?? "The host could not create a valid bracket.")]);
        }

        var bracketResult = BuildChart(state.Setup, hostReply.Value!);
        if (bracketResult.Chart is null)
        {
            return new TournamentOperationResult(state, [new FieldError("formatText", bracketResult.Error!)]);
        }

        state.Setup.FormatText = requestedFormat;
        state.Setup.RoundStipulations = new Dictionary<string, string>(StringComparer.Ordinal);
        await fileStore.WriteTournamentAsync(state.Setup, bracketResult.Chart, cancellationToken);
        return new TournamentOperationResult(
            await fileStore.GetTournamentStateAsync(tournamentId, cancellationToken), []);
    }

    public async Task<TournamentOperationResult> SetStipulationsAsync(
        string tournamentId,
        IReadOnlyDictionary<string, string?>? stipulations,
        CancellationToken cancellationToken)
    {
        var state = await fileStore.GetTournamentStateAsync(tournamentId, cancellationToken);
        if (state is null)
        {
            return new TournamentOperationResult(null, [], NotFound: true);
        }

        if (state.Chart is null)
        {
            return new TournamentOperationResult(state,
                [new FieldError("stipulations", "A valid bracket must exist before per-round stipulations are set.")],
                Conflict: true);
        }

        if (state.Status is not (TournamentStatus.BracketReady or TournamentStatus.Ready))
        {
            return new TournamentOperationResult(state,
                [new FieldError("status", "Stipulations can only be set before the tournament starts.")],
                Conflict: true);
        }

        var normalizedStipulations = new Dictionary<int, string>();
        var errors = new List<FieldError>();
        foreach (var (key, value) in stipulations ?? new Dictionary<string, string?>())
        {
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var round) ||
                round < 1 || round > state.Chart.Rounds.Count)
            {
                errors.Add(new FieldError(key, $"Round must be between 1 and {state.Chart.Rounds.Count}."));
                continue;
            }

            if (!normalizedStipulations.TryAdd(round, value ?? string.Empty))
            {
                errors.Add(new FieldError(key, "Round stipulation was supplied more than once."));
            }
        }

        if (errors.Count > 0)
        {
            return new TournamentOperationResult(state, errors);
        }

        var savedStipulations = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var round in state.Chart.Rounds)
        {
            var value = normalizedStipulations.GetValueOrDefault(round.Round, string.Empty);
            round.Stipulation = value;
            savedStipulations[round.Round.ToString(CultureInfo.InvariantCulture)] = value;
        }

        state.Setup.RoundStipulations = savedStipulations;
        state.Chart.Status = TournamentStatus.Ready;
        await fileStore.WriteTournamentAsync(state.Setup, state.Chart, cancellationToken);
        return new TournamentOperationResult(
            await fileStore.GetTournamentStateAsync(tournamentId, cancellationToken), []);
    }

    private async Task<JsonValidationResult<HostBracketReply>> RequestBracketAsync(
        TournamentSetupSnapshot setup,
        string formatText,
        CancellationToken cancellationToken)
    {
        var prompt = PromptBuilder.BuildHostBracket(
            setup.HostName,
            setup.Topic,
            setup.Players.Select(player => player.Name).ToList(),
            formatText);
        var userPrompt = prompt.User;
        var maxAttempts = Math.Max(0, ollamaOptions.Value.MaxRetries) + 1;
        var lastError = "The host did not return a valid bracket.";

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var timer = Stopwatch.StartNew();
            string responseText;
            JsonValidationResult<HostBracketReply> validation;
            try
            {
                responseText = await ollamaClient.ChatJsonAsync(
                    ollamaOptions.Value.Models.Bracket,
                    prompt.System,
                    userPrompt,
                    ollamaOptions.Value.Temperatures.Bracket,
                    cancellationToken);
                validation = JsonReplyValidator.ValidateHostBracket(responseText);
                lastError = validation.Error ?? string.Empty;
            }
            catch (Exception exception) when (
                exception is HttpRequestException or JsonException or InvalidDataException or TaskCanceledException &&
                !cancellationToken.IsCancellationRequested)
            {
                responseText = exception.Message;
                lastError = $"Ollama bracket call failed: {exception.Message}";
                validation = JsonValidationResult<HostBracketReply>.Failure(lastError);
            }
            finally
            {
                timer.Stop();
            }

            await callLogger.LogAsync(setup.Id, new CallLogEntry(
                "host",
                setup.HostName,
                "HOST_BRACKET",
                attempt,
                ollamaOptions.Value.Models.Bracket,
                $"{prompt.System}\n\n{userPrompt}",
                responseText,
                timer.ElapsedMilliseconds,
                validation.IsValid ? "valid" : validation.Error ?? "invalid"), cancellationToken);

            if (validation.IsValid)
            {
                return validation;
            }

            if (attempt < maxAttempts)
            {
                userPrompt = $"{prompt.User}\n\nThe previous reply failed validation: {lastError}\n" +
                             "Correct the reply and return valid JSON only.";
            }
        }

        return JsonValidationResult<HostBracketReply>.Failure(
            $"Host bracket failed after {maxAttempts} attempt(s): {lastError}");
    }

    private (TournamentChart? Chart, string? Error) BuildChart(TournamentSetupSnapshot setup, HostBracketReply hostReply)
    {
        if (!Enum.TryParse<TournamentStructure>(hostReply.Structure, ignoreCase: false, out var structure))
        {
            return (null, "The host selected an unsupported tournament structure.");
        }

        try
        {
            var chart = bracketBuilder.Build(
                structure,
                setup.Players.Select(player => player.Name).ToList(),
                hostReply.Summary);
            chart.Status = TournamentStatus.BracketReady;
            return (chart, null);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return (null, $"The code-built bracket was invalid: {exception.Message}");
        }
    }
}
