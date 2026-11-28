using System.Threading.Channels;

namespace FaceOff_Backend.Services.Orchestration;

public sealed class TournamentRunner(
    TournamentOrchestrator orchestrator,
    ILogger<TournamentRunner> logger) : BackgroundService
{
    private readonly Channel<string> _queue = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false
    });
    private readonly object _gate = new();
    private string? _activeTournamentId;

    public bool TryQueue(string tournamentId)
    {
        lock (_gate)
        {
            if (_activeTournamentId is not null)
            {
                return false;
            }

            _activeTournamentId = tournamentId;
            if (_queue.Writer.TryWrite(tournamentId))
            {
                return true;
            }

            _activeTournamentId = null;
            return false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var tournamentId in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await orchestrator.RunAsync(tournamentId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Tournament {TournamentId} stopped with an error.", tournamentId);
            }
            finally
            {
                lock (_gate)
                {
                    _activeTournamentId = null;
                }
            }
        }
    }
}
