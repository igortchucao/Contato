using Casal.Services;
using Microsoft.AspNetCore.SignalR;

namespace Casal.Hubs;

public class GameHub : Hub
{
    private readonly GameService _game;
    public GameHub(GameService game) => _game = game;

    public Task<object> CreateRoom(string name, string token) =>
        _game.CreateRoomAsync(Context.ConnectionId, name, token);

    public Task<object> JoinRoom(string code, string name, string token) =>
        _game.JoinRoomAsync(Context.ConnectionId, code, name, token);

    public Task StartGame(string code) => _game.StartGameAsync(Context.ConnectionId, code);

    public Task SubmitAnswer(string code, string answer) =>
        _game.SubmitAnswerAsync(Context.ConnectionId, code, answer);

    public Task SubmitVote(string code, string forPlayerId) =>
        _game.SubmitVoteAsync(Context.ConnectionId, code, forPlayerId);

    public Task NextQuestion(string code) => _game.NextQuestionAsync(Context.ConnectionId, code);

    public Task BackToLobby(string code) => _game.BackToLobbyAsync(Context.ConnectionId, code);

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _ = _game.HandleDisconnectAsync(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
