using System.Collections.Concurrent;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FaceOff_Backend.Contracts;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Options;
using Microsoft.Extensions.Options;

namespace FaceOff_Backend.Services.Storage;

public sealed class FileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _configPath;
    private readonly string _tournamentsPath;
    private readonly ILogger<FileStore>? _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _fileLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _tournamentLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _createTournamentLock = new(1, 1);
    private readonly SemaphoreSlim _profileLock = new(1, 1);
    private readonly object _historyCacheGate = new();
    private List<TournamentHistoryItem>? _historyCache;
    private DateTimeOffset _historyCacheExpiresAt;
    private long _historyCacheVersion;

    public FileStore(IOptions<StorageOptions> options, IWebHostEnvironment environment, ILogger<FileStore>? logger = null)
    {
        _logger = logger;
        var rootPath = options.Value.RootPath;
        //var localDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var localDataPath = "";
        var fullRootPath = Path.GetFullPath(string.IsNullOrWhiteSpace(rootPath)
            ? Path.Combine(localDataPath, "FaceOff")
            : Path.IsPathRooted(rootPath)
                ? rootPath
                : Path.Combine(localDataPath, rootPath));
        var contentRootPath = Path.GetFullPath(environment.ContentRootPath);
        if (IsPathWithin(fullRootPath, contentRootPath))
        {
            _logger?.LogWarning("Storage root {ConfiguredRoot} is inside the project directory; using {FallbackRoot} instead.",
                fullRootPath, Path.Combine(localDataPath, "FaceOff"));
            fullRootPath = Path.GetFullPath(Path.Combine(localDataPath, "FaceOff"));
        }

        if (!string.IsNullOrWhiteSpace(rootPath) && !Path.IsPathRooted(rootPath))
        {
            var legacyRootPath = Path.GetFullPath(Path.Combine(contentRootPath, rootPath));
            if (!legacyRootPath.Equals(contentRootPath, OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal) &&
                IsPathWithin(legacyRootPath, contentRootPath))
            {
                MigrateLegacyStorage(legacyRootPath, fullRootPath);
            }
        }

        _configPath = Path.Combine(fullRootPath, "Config");
        _tournamentsPath = Path.Combine(fullRootPath, "Tournaments");
        _logger?.LogInformation("FaceOff storage root resolved to {StorageRoot}.", fullRootPath);
    }

    public Task<List<Topic>> GetTopicsAsync(CancellationToken cancellationToken = default) =>
        ReadCollectionAsync<TopicsFile, Topic>("Topics.json", file => file.Topics, cancellationToken);

    public Task<List<Judge>> GetJudgesAsync(CancellationToken cancellationToken = default) =>
        ReadCollectionAsync<JudgesFile, Judge>("Judges.json", file => file.Judges, cancellationToken);

    public Task<List<Player>> GetPlayersAsync(CancellationToken cancellationToken = default) =>
        ReadCollectionAsync<PlayersFile, Player>("Players.json", file => file.Players, cancellationToken);

    public async Task<bool> CreateJudgeAsync(Judge judge, CancellationToken cancellationToken = default)
    {
        await _profileLock.WaitAsync(cancellationToken);
        try
        {
            if (await IsProfileNameTakenAsync(judge.Name, cancellationToken))
            {
                return false;
            }

            var path = GetPath("Judges.json");
            var fileLock = GetLock(path);
            await fileLock.WaitAsync(cancellationToken);
            try
            {
                var file = await ReadFileCoreAsync<JudgesFile>(path, cancellationToken);
                file.Judges.Add(judge);
                await WriteFileAtomicallyCoreAsync(path, file, cancellationToken);
                return true;
            }
            finally
            {
                fileLock.Release();
            }
        }
        finally
        {
            _profileLock.Release();
        }
    }

    public async Task<TournamentSetupSnapshot> CreateTournamentDraftAsync(
        TournamentSetupSnapshot setup,
        CancellationToken cancellationToken = default)
    {
        await _createTournamentLock.WaitAsync(cancellationToken);
        string? tournamentPath = null;
        try
        {
            Directory.CreateDirectory(_tournamentsPath);
            var date = setup.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var prefix = $"{date}_{Slug(setup.Topic)}_";
            var nextNumber = Directory.GetDirectories(_tournamentsPath, $"{prefix}*")
                .Select(Path.GetFileName)
                .Where(name => name is not null)
                .Select(name => int.TryParse(name![prefix.Length..], out var number) ? number : 0)
                .DefaultIfEmpty(0)
                .Max() + 1;

            do
            {
                setup.Id = $"{prefix}{nextNumber:D3}";
                tournamentPath = GetTournamentPath(setup.Id);
                nextNumber++;
            }
            while (Directory.Exists(tournamentPath));

            Directory.CreateDirectory(tournamentPath);
            var playersPath = GetPath("Players.json");
            var playersFile = await ReadFileAsync<PlayersFile>(playersPath, cancellationToken);
            await WriteFileAtomicallyAsync(Path.Combine(tournamentPath, "Players.working.json"), playersFile, cancellationToken);

            await WriteFileAtomicallyAsync(Path.Combine(tournamentPath, "Setup.json"), setup, cancellationToken);
            return setup;
        }
        catch
        {
            if (tournamentPath is not null && Directory.Exists(tournamentPath))
            {
                Directory.Delete(tournamentPath, recursive: true);
            }

            throw;
        }
        finally
        {
            _createTournamentLock.Release();
        }
    }

    public async Task<List<TournamentHistoryItem>> GetTournamentHistoryAsync(CancellationToken cancellationToken = default)
    {
        lock (_historyCacheGate)
        {
            if (_historyCache is not null && _historyCacheExpiresAt > DateTimeOffset.UtcNow)
            {
                return [.. _historyCache];
            }
        }

        var tournaments = new List<TournamentHistoryItem>();
        string[] tournamentPaths;
        try
        {
            tournamentPaths = Directory.GetDirectories(_tournamentsPath);
        }
        catch (DirectoryNotFoundException)
        {
            return tournaments;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(exception, "Tournament history could not enumerate {TournamentPath}.", _tournamentsPath);
            return tournaments;
        }

        var historyVersion = Interlocked.Read(ref _historyCacheVersion);
        foreach (var tournamentPath in tournamentPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tournamentId = Path.GetFileName(tournamentPath);
            try
            {
                var setupRead = await TryReadOptionalFileAsync<TournamentSetupSnapshot>(
                    Path.Combine(tournamentPath, "Setup.json"), cancellationToken);
                if (!setupRead.Available)
                {
                    continue;
                }

                var chartRead = await TryReadTextAsync(
                    Path.Combine(tournamentPath, "TourneyCharts.json"), cancellationToken);
                if (!chartRead.Available)
                {
                    continue;
                }

                var setup = setupRead.Value;
                var chartJson = chartRead.Value;
                if (setup is null || chartJson is null)
                {
                    _logger?.LogWarning("Skipping tournament folder {TournamentId}: a history file is missing.", tournamentId);
                    continue;
                }

                using var chartDocument = JsonDocument.Parse(chartJson);
                var chartRoot = chartDocument.RootElement;
                if (chartRoot.ValueKind != JsonValueKind.Object ||
                    !chartRoot.TryGetProperty("structure", out _) ||
                    !chartRoot.TryGetProperty("status", out _))
                {
                    _logger?.LogWarning("Skipping tournament folder {TournamentId}: TourneyCharts.json is missing required fields.", tournamentId);
                    continue;
                }

                var chart = JsonSerializer.Deserialize<TournamentChart>(chartJson, JsonOptions);
                if (setup is null || chart is null || string.IsNullOrWhiteSpace(setup.Id) ||
                    string.IsNullOrWhiteSpace(setup.Topic) || setup.CreatedAt == default)
                {
                    _logger?.LogWarning("Skipping tournament folder {TournamentId}: Setup.json or TourneyCharts.json is missing or invalid.", tournamentId);
                    continue;
                }

                tournaments.Add(new TournamentHistoryItem(
                    tournamentId,
                    setup.Topic,
                    chart.Status,
                    setup.CreatedAt,
                    chart.Status == TournamentStatus.Completed ? chart.Champion : null,
                    chart.Structure,
                    setup.Players?.Count ?? 0,
                    setup.Judges?.Count ?? 0));
            }
            catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
            {
                _logger?.LogWarning(exception, "Skipping tournament folder {TournamentId} because its history files could not be read.", tournamentId);
            }
        }

        var result = tournaments
            .OrderByDescending(tournament => tournament.CreatedAt)
            .ThenByDescending(tournament => tournament.Id, StringComparer.Ordinal)
            .ToList();
        lock (_historyCacheGate)
        {
            if (historyVersion == Interlocked.Read(ref _historyCacheVersion))
            {
                _historyCache = result;
                _historyCacheExpiresAt = DateTimeOffset.UtcNow.AddSeconds(3);
            }
        }

        return [.. result];
    }

    public async Task<TournamentState?> GetTournamentStateAsync(string tournamentId, CancellationToken cancellationToken = default)
    {
        var tournamentPath = GetTournamentPath(tournamentId);
        var setup = await ReadOptionalFileAsync<TournamentSetupSnapshot>(Path.Combine(tournamentPath, "Setup.json"), cancellationToken);
        if (setup is null)
        {
            return null;
        }

        var chart = await ReadOptionalFileAsync<TournamentChart>(Path.Combine(tournamentPath, "TourneyCharts.json"), cancellationToken);
        return new TournamentState
        {
            Id = tournamentId,
            Setup = setup,
            Chart = chart,
            Status = chart?.Status ?? TournamentStatus.Drafting
        };
    }

    public async Task<string?> GetMatchNarrationAsync(
        string tournamentId,
        int round,
        string matchId,
        CancellationToken cancellationToken = default)
    {
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            var path = Path.Combine(GetMatchDirectory(tournamentId, round, matchId), "Narration.txt");
            return await ReadTextOptionalAsync(path, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task WriteTournamentAsync(
        TournamentSetupSnapshot setup,
        TournamentChart chart,
        CancellationToken cancellationToken = default)
    {
        var tournamentPath = GetTournamentPath(setup.Id);
        var fileLock = GetTournamentLock(setup.Id);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            if (!Directory.Exists(tournamentPath))
            {
                throw new DirectoryNotFoundException($"Tournament '{setup.Id}' was not found.");
            }

            await WriteFileAtomicallyAsync(Path.Combine(tournamentPath, "Setup.json"), setup, cancellationToken);
            await WriteFileAtomicallyAsync(Path.Combine(tournamentPath, "TourneyCharts.json"), chart, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task WriteTournamentChartAsync(
        string tournamentId,
        TournamentChart chart,
        CancellationToken cancellationToken = default)
    {
        var tournamentPath = GetTournamentPath(tournamentId);
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            if (!Directory.Exists(tournamentPath))
            {
                throw new DirectoryNotFoundException($"Tournament '{tournamentId}' was not found.");
            }

            await WriteFileAtomicallyAsync(Path.Combine(tournamentPath, "TourneyCharts.json"), chart, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task AppendTournamentLogAsync(
        string tournamentId,
        string jsonLine,
        CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(GetTournamentPath(tournamentId), "Log.jsonl");
        var fileLock = GetLock(path);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var stream = new FileStream(path, FileMode.Append, FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
            var bytes = Encoding.UTF8.GetBytes(jsonLine);
            await stream.WriteAsync(bytes, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task<PlayersFile> GetWorkingPlayersAsync(string tournamentId, CancellationToken cancellationToken = default)
    {
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            var path = Path.Combine(GetTournamentPath(tournamentId), "Players.working.json");
            return await ReadOptionalFileAsync<PlayersFile>(path, cancellationToken) ?? new PlayersFile();
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task WriteWorkingPlayersAsync(
        string tournamentId,
        PlayersFile players,
        CancellationToken cancellationToken = default)
    {
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            await WriteFileAtomicallyAsync(
                Path.Combine(GetTournamentPath(tournamentId), "Players.working.json"),
                players,
                cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task<Dictionary<string, List<string>>> GetJudgeNotesAsync(
        string tournamentId,
        CancellationToken cancellationToken = default)
    {
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            var path = Path.Combine(GetTournamentPath(tournamentId), "JudgeNotes.json");
            return await ReadOptionalFileAsync<Dictionary<string, List<string>>>(path, cancellationToken)
                ?? new Dictionary<string, List<string>>(StringComparer.Ordinal);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task WriteJudgeNotesAsync(
        string tournamentId,
        Dictionary<string, List<string>> notes,
        CancellationToken cancellationToken = default)
    {
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            await WriteFileAtomicallyAsync(Path.Combine(GetTournamentPath(tournamentId), "JudgeNotes.json"), notes, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task<MatchScoresFile?> GetMatchScoresAsync(
        string tournamentId,
        int round,
        string matchId,
        CancellationToken cancellationToken = default)
    {
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            return await ReadOptionalFileAsync<MatchScoresFile>(
                Path.Combine(GetMatchDirectory(tournamentId, round, matchId), "Scores.json"),
                cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task WriteMatchScoresAsync(
        string tournamentId,
        int round,
        string matchId,
        MatchScoresFile scores,
        CancellationToken cancellationToken = default)
    {
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            await WriteFileAtomicallyAsync(
                Path.Combine(GetMatchDirectory(tournamentId, round, matchId), "Scores.json"),
                scores,
                cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task<string?> GetMatchEntryAsync(
        string tournamentId,
        int round,
        string matchId,
        string playerName,
        CancellationToken cancellationToken = default)
    {
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            var path = Path.Combine(GetMatchDirectory(tournamentId, round, matchId), $"entry_{Slug(playerName)}.txt");
            return await ReadTextOptionalAsync(path, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task WriteMatchEntryAsync(
        string tournamentId,
        int round,
        string matchId,
        string playerName,
        string entry,
        CancellationToken cancellationToken = default)
    {
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            var path = Path.Combine(GetMatchDirectory(tournamentId, round, matchId), $"entry_{Slug(playerName)}.txt");
            await WriteTextAtomicallyAsync(path, entry, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task WriteMatchNarrationSectionAsync(
        string tournamentId,
        int round,
        string matchId,
        string section,
        string text,
        CancellationToken cancellationToken = default)
    {
        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            var path = Path.Combine(GetMatchDirectory(tournamentId, round, matchId), "Narration.txt");
            var existing = await ReadTextOptionalAsync(path, cancellationToken) ?? string.Empty;
            const string introHeader = "[MATCH_INTRO]\n";
            const string resultHeader = "\n\n[RESULT_NARRATION]\n";
            var intro = existing.StartsWith(introHeader, StringComparison.Ordinal)
                ? existing[introHeader.Length..].Split(resultHeader, 2, StringSplitOptions.None)[0]
                : string.Empty;
            var resultIndex = existing.IndexOf(resultHeader, StringComparison.Ordinal);
            var result = resultIndex >= 0 ? existing[(resultIndex + resultHeader.Length)..] : string.Empty;

            if (section == "MATCH_INTRO")
            {
                intro = text;
            }
            else if (section == "RESULT_NARRATION")
            {
                result = text;
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(section));
            }

            var contents = introHeader + intro + (result.Length == 0 ? string.Empty : resultHeader + result);
            await WriteTextAtomicallyAsync(path, contents, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task WriteTournamentNarrationAsync(
        string tournamentId,
        string fileName,
        string text,
        CancellationToken cancellationToken = default)
    {
        if (fileName is not ("OpeningNarration.txt" or "ChampionNarration.txt"))
        {
            throw new ArgumentOutOfRangeException(nameof(fileName));
        }

        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            await WriteTextAtomicallyAsync(Path.Combine(GetTournamentPath(tournamentId), fileName), text, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task<string?> GetTournamentNarrationAsync(
        string tournamentId,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        if (fileName is not ("OpeningNarration.txt" or "ChampionNarration.txt"))
        {
            throw new ArgumentOutOfRangeException(nameof(fileName));
        }

        var fileLock = GetTournamentLock(tournamentId);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            var path = Path.Combine(GetTournamentPath(tournamentId), fileName);
            return await ReadTextOptionalAsync(path, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task MergePlayerDataAsync(
        string tournamentId,
        Func<PlayersFile, PlayersFile, PlayersFile> merge,
        CancellationToken cancellationToken = default)
    {
        var tournamentLock = GetTournamentLock(tournamentId);
        await tournamentLock.WaitAsync(cancellationToken);
        try
        {
            var workingPath = Path.Combine(GetTournamentPath(tournamentId), "Players.working.json");
            var working = await ReadOptionalFileAsync<PlayersFile>(workingPath, cancellationToken) ?? new PlayersFile();
            var playersPath = GetPath("Players.json");
            var fileLock = GetLock(playersPath);
            await fileLock.WaitAsync(cancellationToken);
            try
            {
                var current = await ReadFileCoreAsync<PlayersFile>(playersPath, cancellationToken);
                var merged = merge(current, working);
                await WriteFileAtomicallyAsync(GetPath("Players.backup.json"), current, cancellationToken);
                await WriteFileAtomicallyCoreAsync(playersPath, merged, cancellationToken);
            }
            finally
            {
                fileLock.Release();
            }
        }
        finally
        {
            tournamentLock.Release();
        }
    }

    public async Task<bool> CreatePlayerAsync(Player player, CancellationToken cancellationToken = default)
    {
        await _profileLock.WaitAsync(cancellationToken);
        try
        {
            if (await IsProfileNameTakenAsync(player.Name, cancellationToken))
            {
                return false;
            }

            var path = GetPath("Players.json");
            var fileLock = GetLock(path);
            await fileLock.WaitAsync(cancellationToken);
            try
            {
                var file = await ReadFileCoreAsync<PlayersFile>(path, cancellationToken);
                file.Players.Add(player);
                await WriteFileAtomicallyCoreAsync(path, file, cancellationToken);
                return true;
            }
            finally
            {
                fileLock.Release();
            }
        }
        finally
        {
            _profileLock.Release();
        }
    }

    private async Task<bool> IsProfileNameTakenAsync(string name, CancellationToken cancellationToken)
    {
        var judges = await GetJudgesAsync(cancellationToken);
        if (judges.Any(judge => string.Equals(judge.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var players = await GetPlayersAsync(cancellationToken);
        return players.Any(player => string.Equals(player.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<List<TItem>> ReadCollectionAsync<TFile, TItem>(
        string fileName,
        Func<TFile, List<TItem>> getItems,
        CancellationToken cancellationToken)
        where TFile : new()
    {
        var file = await ReadFileAsync<TFile>(GetPath(fileName), cancellationToken);
        return getItems(file);
    }

    private string GetPath(string fileName) => Path.Combine(_configPath, fileName);

    private string GetMatchDirectory(string tournamentId, int round, string matchId)
    {
        if (round < 1 || !matchId.StartsWith($"R{round}M", StringComparison.Ordinal) ||
            !int.TryParse(matchId[$"R{round}M".Length..], out var matchNumber) || matchNumber < 1)
        {
            throw new ArgumentException("Match id does not match the round.", nameof(matchId));
        }

        return Path.Combine(GetTournamentPath(tournamentId), "Rounds", $"Round{round:D2}", $"Match{matchNumber:D2}");
    }

    private async Task WriteTextAtomicallyAsync(string path, string contents, CancellationToken cancellationToken)
    {
        var fileLock = GetLock(path);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            await WriteContentsAtomicallyCoreAsync(path, contents, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    private SemaphoreSlim GetLock(string path) =>
        _fileLocks.GetOrAdd(Path.GetFullPath(path), static _ => new SemaphoreSlim(1, 1));

    private SemaphoreSlim GetTournamentLock(string tournamentId) =>
        _tournamentLocks.GetOrAdd(tournamentId, static _ => new SemaphoreSlim(1, 1));

    private string GetTournamentPath(string tournamentId)
    {
        if (string.IsNullOrWhiteSpace(tournamentId) ||
            tournamentId.Any(character => !char.IsLetterOrDigit(character) && character is not ('-' or '_')))
        {
            throw new ArgumentException("Tournament id contains invalid path characters.", nameof(tournamentId));
        }

        return Path.Combine(_tournamentsPath, tournamentId);
    }

    private async Task<TFile> ReadFileAsync<TFile>(string path, CancellationToken cancellationToken)
        where TFile : new()
    {
        var fileLock = GetLock(path);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            return await ReadFileCoreAsync<TFile>(path, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    private async Task<TFile> ReadFileCoreAsync<TFile>(string path, CancellationToken cancellationToken)
        where TFile : new()
    {
        Directory.CreateDirectory(_configPath);
        if (!File.Exists(path))
        {
            var emptyFile = new TFile();
            await WriteFileAtomicallyCoreAsync(path, emptyFile, cancellationToken);
            return emptyFile;
        }

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
        return await JsonSerializer.DeserializeAsync<TFile>(stream, JsonOptions, cancellationToken) ?? new TFile();
    }

    private async Task<TFile?> ReadOptionalFileAsync<TFile>(string path, CancellationToken cancellationToken)
    {
        var fileLock = GetLock(path);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            return await ReadOptionalFileCoreAsync<TFile>(path, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    private static async Task<TFile?> ReadOptionalFileCoreAsync<TFile>(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return default;
        }

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
        return await JsonSerializer.DeserializeAsync<TFile>(stream, JsonOptions, cancellationToken);
    }

    private async Task WriteFileAtomicallyAsync<TFile>(string path, TFile file, CancellationToken cancellationToken)
    {
        var fileLock = GetLock(path);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            await WriteFileAtomicallyCoreAsync(path, file, cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    private async Task WriteFileAtomicallyCoreAsync<TFile>(string path, TFile file, CancellationToken cancellationToken)
    {
        await WriteContentsAtomicallyCoreAsync(path, JsonSerializer.Serialize(file, JsonOptions), cancellationToken);
    }

    private async Task WriteContentsAtomicallyCoreAsync(string path, string contents, CancellationToken cancellationToken)
    {
        InvalidateHistoryCache(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var bytes = Encoding.UTF8.GetBytes(contents);
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 4096, useAsync: true))
            {
                await stream.WriteAsync(bytes, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        var attributes = File.GetAttributes(path);
                        if ((attributes & FileAttributes.ReadOnly) != 0)
                        {
                            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                        }

                        File.Replace(temporaryPath, path, destinationBackupFileName: null);
                    }
                    else
                    {
                        File.Move(temporaryPath, path);
                    }

                    break;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    if (attempt >= 8)
                    {
                        throw;
                    }

                    _logger?.LogWarning(exception,
                        "Atomic file replacement retry {Attempt}/8 for {FilePath}.", attempt, Path.GetFullPath(path));
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(25 * Math.Pow(2, attempt - 1), 1000)), cancellationToken);
                }
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    _logger?.LogWarning(exception, "Could not remove temporary file {TemporaryPath}.", temporaryPath);
                }
            }

            InvalidateHistoryCache(path);
        }
    }

    private async Task<(bool Available, TFile? Value)> TryReadOptionalFileAsync<TFile>(
        string path,
        CancellationToken cancellationToken)
    {
        var fileLock = GetLock(path);
        if (!await fileLock.WaitAsync(0, cancellationToken))
        {
            return (false, default);
        }

        try
        {
            return (true, await ReadOptionalFileCoreAsync<TFile>(path, cancellationToken));
        }
        finally
        {
            fileLock.Release();
        }
    }

    private async Task<string?> ReadTextOptionalAsync(string path, CancellationToken cancellationToken)
    {
        var fileLock = GetLock(path);
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            return File.Exists(path)
                ? await ReadTextCoreAsync(path, cancellationToken)
                : null;
        }
        finally
        {
            fileLock.Release();
        }
    }

    private async Task<(bool Available, string? Value)> TryReadTextAsync(string path, CancellationToken cancellationToken)
    {
        var fileLock = GetLock(path);
        if (!await fileLock.WaitAsync(0, cancellationToken))
        {
            return (false, null);
        }

        try
        {
            return (true, File.Exists(path) ? await ReadTextCoreAsync(path, cancellationToken) : null);
        }
        finally
        {
            fileLock.Release();
        }
    }

    private static async Task<string> ReadTextCoreAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    private void InvalidateHistoryCache(string path)
    {
        if (!IsPathWithin(Path.GetFullPath(path), _tournamentsPath))
        {
            return;
        }

        lock (_historyCacheGate)
        {
            _historyCache = null;
            Interlocked.Increment(ref _historyCacheVersion);
        }
    }

    private static bool IsPathWithin(string path, string directory)
    {
        var fullPath = Path.GetFullPath(path);
        var normalizedDirectory = Path.GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fullDirectory = normalizedDirectory + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return fullPath.Equals(normalizedDirectory, comparison) || fullPath.StartsWith(fullDirectory, comparison);
    }

    private void MigrateLegacyStorage(string legacyRootPath, string destinationRootPath)
    {
        var markerPath = Path.Combine(destinationRootPath, ".legacy-storage-migrated");
        if (!Directory.Exists(legacyRootPath) || File.Exists(markerPath))
        {
            return;
        }

        var succeeded = true;
        try
        {
            foreach (var sourcePath in Directory.GetFiles(legacyRootPath, "*", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(legacyRootPath, sourcePath);
                var destinationPath = Path.Combine(destinationRootPath, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

                var overwriteEmptyConfig = TryGetConfigCollectionName(relativePath, out var collectionName) &&
                                           File.Exists(destinationPath) &&
                                           IsEmptyCollectionFile(destinationPath, collectionName) &&
                                           !IsEmptyCollectionFile(sourcePath, collectionName);
                if (!File.Exists(destinationPath) || overwriteEmptyConfig)
                {
                    File.Copy(sourcePath, destinationPath, overwrite: overwriteEmptyConfig);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            succeeded = false;
            _logger?.LogWarning(exception, "Could not fully copy legacy storage from {LegacyRoot} to {StorageRoot}.",
                legacyRootPath, destinationRootPath);
        }

        if (succeeded)
        {
            Directory.CreateDirectory(destinationRootPath);
            File.WriteAllText(markerPath, string.Empty);
            _logger?.LogInformation("Copied existing FaceOff data from {LegacyRoot} to {StorageRoot}.",
                legacyRootPath, destinationRootPath);
        }
    }

    private static bool TryGetConfigCollectionName(string relativePath, out string collectionName)
    {
        collectionName = Path.GetFileName(relativePath) switch
        {
            "Topics.json" => "topics",
            "Judges.json" => "judges",
            "Players.json" or "Players.backup.json" => "players",
            _ => string.Empty
        };
        return Path.GetDirectoryName(relativePath)?.Equals("Config", StringComparison.OrdinalIgnoreCase) == true &&
               collectionName.Length > 0;
    }

    private static bool IsEmptyCollectionFile(string path, string collectionName)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.TryGetProperty(collectionName, out var collection) &&
                   collection.ValueKind == JsonValueKind.Array && collection.GetArrayLength() == 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private static string Slug(string value)
    {
        var slug = new System.Text.StringBuilder();
        var separatorPending = false;
        foreach (var character in value.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(character))
            {
                if (separatorPending && slug.Length > 0)
                {
                    slug.Append('-');
                }

                slug.Append(character);
                separatorPending = false;
            }
            else
            {
                separatorPending = true;
            }
        }

        return slug.Length == 0 ? "topic" : slug.ToString();
    }
}
