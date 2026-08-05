using Termometro.Services;
using Microsoft.AspNetCore.SignalR;

namespace Termometro.Hubs;

public class GameHub : Hub
{
    private readonly GameService _game;
    public GameHub(GameService game) => _game = game;

    public Task<object> CreateRoom(string name, string token) =>
        _game.CreateRoomAsync(Context.ConnectionId, name, token);

    public Task<object> JoinRoom(string code, string name, string token) =>
        _game.JoinRoomAsync(Context.ConnectionId, code, name, token);

    public Task StartGame(string code) => _game.StartGameAsync(Context.ConnectionId, code);

    // quem dá a dica avisa que já falou a dica na vida real
    public Task ClueGiven(string code) => _game.ClueGivenAsync(Context.ConnectionId, code);

    // o adivinhador arrasta o medidor — repassa a posição ao vivo pra quem deu a dica
    public Task MoveGuess(string code, int value) =>
        _game.MoveGuessAsync(Context.ConnectionId, code, value);

    // o adivinhador envia o palpite final (0..100)
    public Task SubmitGuess(string code, int value) =>
        _game.SubmitGuessAsync(Context.ConnectionId, code, value);

    public Task NextRound(string code) => _game.NextRoundAsync(Context.ConnectionId, code);

    public Task BackToLobby(string code) => _game.BackToLobbyAsync(Context.ConnectionId, code);

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _ = _game.HandleDisconnectAsync(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
