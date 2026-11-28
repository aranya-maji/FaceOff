using System.Text.Json;
using FaceOff_Backend.Services.Storage;

namespace FaceOff_Backend.Logging;

public sealed record CallLogEntry(
    string Role,
    string Actor,
    string StepId,
    int Attempt,
    string Model,
    string Prompt,
    string Response,
    long DurationMs,
    string ValidationResult,
    int? AcceptedItems = null,
    int? DroppedItems = null,
    int? StoredNoteCount = null);

public sealed class CallLogger
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly FileStore _fileStore;

    public CallLogger(FileStore fileStore) => _fileStore = fileStore;

    public async Task LogAsync(string tournamentId, CallLogEntry entry, CancellationToken cancellationToken = default)
    {
        var record = new PersistedCallLog(
            DateTimeOffset.UtcNow,
            entry.Role,
            entry.Actor,
            entry.StepId,
            entry.Attempt,
            entry.Model,
            entry.Prompt,
            entry.Response,
            entry.DurationMs,
            entry.ValidationResult,
            entry.AcceptedItems,
            entry.DroppedItems,
            entry.StoredNoteCount);
        await _fileStore.AppendTournamentLogAsync(
            tournamentId, JsonSerializer.Serialize(record, JsonOptions) + "\n", cancellationToken);
    }

    private sealed record PersistedCallLog(
        DateTimeOffset Timestamp,
        string Role,
        string Actor,
        string StepId,
        int Attempt,
        string Model,
        string Prompt,
        string Response,
        long DurationMs,
        string ValidationResult,
        int? AcceptedItems,
        int? DroppedItems,
        int? StoredNoteCount);
}
