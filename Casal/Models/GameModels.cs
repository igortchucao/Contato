namespace Casal.Models;

public enum GamePhase
{
    Lobby,      // esperando o casal (2 jogadores) e o começar
    Answering,  // pergunta na tela, os dois digitam a resposta
    Voting,     // as duas respostas aparecem; quem pode votar escolhe a "certa"
    Reveal,     // resultado da pergunta (quem pontuou)
    GameOver    // placar final
}

public enum QuestionMode
{
    Sync,   // sobre o casal: os DOIS votam. Votaram igual => em sintonia
    Solo    // sobre uma pessoa: só o alvo vota (confirma o chute do parceiro)
}

public class Question
{
    public string Text { get; set; } = "";     // pode conter {T} (alvo) e {O} (o outro)
    public QuestionMode Mode { get; set; }
    public string Category { get; set; } = "";

    public Question() { }
    public Question(QuestionMode mode, string category, string text)
    {
        Mode = mode; Category = category; Text = text;
    }
}

public class Player
{
    public string Id { get; set; } = "";       // connectionId do SignalR (MUDA a cada reconexão)
    public string Token { get; set; } = "";    // identidade estável do cliente (não muda ao reconectar)
    public string Name { get; set; } = "";
    public bool Connected { get; set; } = true;

    // --- pergunta atual ---
    public string? Answer { get; set; }        // resposta digitada nesta pergunta
    // Id do jogador cuja resposta este votou como "certa", OU Room.VoteBoth ("os dois estão certos")
    public string? VoteFor { get; set; }
}

/// <summary>Uma pergunta já preparada para a rodada: com alvo definido (solo) e texto resolvido.</summary>
public class RoundQuestion
{
    public Question Base { get; set; } = new();
    public string? TargetId { get; set; }      // no modo Solo, o jogador a quem a pergunta se refere
}

public class Room
{
    /// <summary>Voto especial: as duas respostas estão certas ("OS DOIS").</summary>
    public const string VoteBoth = "BOTH";

    public string Code { get; set; } = "";
    public List<Player> Players { get; } = new();   // no máximo 2 (o casal)
    public GamePhase Phase { get; set; } = GamePhase.Lobby;

    // placar do CASAL (cooperativo): +1 por pergunta acertada juntos, sem ponto individual
    public int CoupleScore { get; set; }

    // --- roteiro da partida ---
    public List<RoundQuestion> Playlist { get; } = new();
    public int CurrentIndex { get; set; } = -1;

    // --- resultado da última pergunta (para a tela de Reveal) ---
    public string? LastOutcome { get; set; }   // "sync-match" | "sync-miss" | "solo-hit" | "solo-miss"

    public object Sync { get; } = new();
    public DateTime LastActivityUtc { get; set; } = DateTime.UtcNow;

    public RoundQuestion? Current =>
        CurrentIndex >= 0 && CurrentIndex < Playlist.Count ? Playlist[CurrentIndex] : null;

    /// <summary>Resolve {T} (alvo) e {O} (o outro) no texto da pergunta atual.</summary>
    public string ResolveText(RoundQuestion rq)
    {
        var text = rq.Base.Text;
        if (rq.Base.Mode == QuestionMode.Solo && rq.TargetId != null)
        {
            var target = Players.FirstOrDefault(p => p.Id == rq.TargetId);
            var other = Players.FirstOrDefault(p => p.Id != rq.TargetId);
            text = text.Replace("{T}", target?.Name ?? "?").Replace("{O}", other?.Name ?? "?");
        }
        return text;
    }
}
