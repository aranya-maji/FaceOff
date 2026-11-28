using Microsoft.AspNetCore.SignalR;

namespace FaceOff_Backend.Hubs;

public sealed class TournamentHub(ILogger<TournamentHub> logger) : Hub
{
    public override Task OnConnectedAsync()
    {
        logger.LogInformation("SignalR client {ConnectionId} connected.", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        logger.LogInformation(exception,
            "SignalR client {ConnectionId} disconnected.", Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public async Task JoinTournament(string id)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, id);
        logger.LogInformation("SignalR client {ConnectionId} joined tournament group {TournamentId}.",
            Context.ConnectionId, id);
    }

    public async Task LeaveTournament(string id)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, id);
        logger.LogInformation("SignalR client {ConnectionId} left tournament group {TournamentId}.",
            Context.ConnectionId, id);
    }
}
