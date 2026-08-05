namespace Termometro.Models;

public enum GamePhase
{
    Lobby,     // esperando os 2 jogadores e o começar
    Clue,      // quem dá a dica vê o alvo na barra e fala a dica na vida real
    Guessing,  // o outro move o medidor pra chegar perto do alvo
    Reveal,    // mostra alvo x palpite e os pontos da rodada
    GameOver   // placar final
}

public class Player
{
    public string Id { get; set; } = "";      // connectionId do SignalR (MUDA a cada reconexão)
    public string Token { get; set; } = "";   // identidade estável do cliente (não muda ao reconectar)
    public string Name { get; set; } = "";
    public bool Connected { get; set; } = true;
}

public class Room
{
    public string Code { get; set; } = "";
    public List<Player> Players { get; } = new();   // no máximo 2
    public GamePhase Phase { get; set; } = GamePhase.Lobby;

    // placar da dupla = SOMA das diferenças de cada rodada (quanto MENOR, mais entrosados)
    public int Score { get; set; }

    // --- roteiro da partida (temas embaralhados) ---
    public List<string> Playlist { get; } = new();
    public int CurrentIndex { get; set; } = -1;

    // --- rodada atual ---
    public string? GiverId { get; set; }   // quem dá a dica nesta rodada
    public int Target { get; set; }        // posição secreta 0..100 (100 = topo da barra)
    public bool ClueGiven { get; set; }    // o dono da dica já falou ("Dei a dica")
    public int? Guess { get; set; }        // palpite do adivinhador 0..100
    public int LastDistance { get; set; }  // |Target - Guess| da última rodada

    public object Sync { get; } = new();
    public DateTime LastActivityUtc { get; set; } = DateTime.UtcNow;

    public string? Theme =>
        CurrentIndex >= 0 && CurrentIndex < Playlist.Count ? Playlist[CurrentIndex] : null;
}
