using Termometro.Hubs;
using Termometro.Models;
using Microsoft.AspNetCore.SignalR;
using System.Collections.Concurrent;

namespace Termometro.Services;

public class GameService
{
    private readonly IHubContext<GameHub> _hub;
    private readonly ConcurrentDictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Random _rng = new();

    private const int RoundsPerGame = 6;   // total de rodadas (3 dicas pra cada)
    private const int MaxNameLength = 20;

    // o alvo nunca cola nas pontas, pra sempre dar margem de erro dos dois lados
    private const int MinTarget = 4;
    private const int MaxTarget = 96;

    // limites de recurso (iguais aos outros jogos)
    private const int MaxRooms = 200;
    private static readonly TimeSpan EmptyRoomTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan IdleRoomTtl = TimeSpan.FromHours(3);

    // banco de temas: qualquer coisa que dê pra ranquear de 0 a 100 (topo = melhor/maior)
    private static readonly string[] Themes =
    {
        "Carros", "Filmes", "Séries", "Comidas", "Sobremesas", "Músicas", "Bandas",
        "Celebridades", "Jogadores de futebol", "Times de futebol", "Jogos de videogame",
        "Aplicativos de celular", "Animais de estimação", "Profissões", "Praias",
        "Cidades pra morar", "Países pra visitar", "Esportes", "Bebidas", "Restaurantes",
        "Super-heróis", "Vilões de cinema", "Desenhos animados", "Redes sociais",
        "Marcas de tênis", "Marcas de roupa", "Sabores de sorvete", "Pizzas",
        "Presentes de aniversário", "Lugares pra primeiro encontro", "Feriados",
        "Estações do ano", "Dias da semana", "Matérias da escola", "Instrumentos musicais",
        "Frutas", "Legumes", "Cafés", "Doces de festa junina", "Personagens de novela",

        // temas mais específicos / engraçados
        "Parte do corpo pra perder", "Acompanhamentos pra comer com arroz",
        "Pessoas que você sairia na mão", "Desculpas pra faltar no trabalho",
        "Coisas pra levar pra uma ilha deserta", "Nomes pra dar pra um cachorro",
        "Comidas que dão gases", "Motivos pra terminar um namoro",
        "Coisas pra roubar de um hotel", "Superpoderes inúteis",
        "Presentes de amigo secreto ruins", "Apelidos constrangedores",
        "Coisas pra esconder da sogra", "Vizinhos irritantes",
        "Lugares pra fazer xixi de emergência", "Jeitos de acordar de manhã",
        "Coisas pra fazer escondido no trabalho", "Aplicativos pra deletar do celular",
        "Sabores de refrigerante", "Marcas de cerveja", "Tipos de chinelo",
        "Coisas pra falar num elevador", "Fantasias de Carnaval",
        "Cheiros pra sentir de manhã", "Coisas pra fazer na fila do banco"
    };

    public GameService(IHubContext<GameHub> hub) => _hub = hub;

    // ----------------------------------------------------------------- criar sala
    public async Task<object> CreateRoomAsync(string connectionId, string name, string token)
    {
        token = SanitizeToken(token);
        name = CleanName(name);
        if (name.Length == 0) return new { ok = false, error = "Digite seu nome." };

        PurgeStaleRooms();
        if (_rooms.Count >= MaxRooms)
            return new { ok = false, error = "Servidor cheio. Tente de novo em alguns minutos." };

        string code;
        do { code = GenerateCode(); } while (_rooms.ContainsKey(code));

        var room = new Room { Code = code };
        room.Players.Add(new Player { Id = connectionId, Token = token, Name = name });
        _rooms[code] = room;

        await _hub.Groups.AddToGroupAsync(connectionId, code);
        await BroadcastStateAsync(room);
        return new { ok = true, playerId = connectionId, code };
    }

    // ----------------------------------------------------------------- entrar
    // A identidade do jogador é o TOKEN (estável no cliente), nunca o nome nem o connectionId.
    public async Task<object> JoinRoomAsync(string connectionId, string code, string name, string token)
    {
        code = (code ?? "").Trim().ToUpperInvariant();
        if (!_rooms.TryGetValue(code, out var room))
            return new { ok = false, error = "Sala não encontrada." };

        name = CleanName(name);
        if (name.Length == 0) return new { ok = false, error = "Digite seu nome." };
        token = SanitizeToken(token);

        lock (room.Sync)
        {
            // 1) já conheço este token? é reconexão/re-entrada: reamarra ao novo connectionId
            var mine = token.Length > 0
                ? room.Players.FirstOrDefault(p => p.Token == token)
                : null;
            if (mine != null)
            {
                mine.Id = connectionId;
                mine.Connected = true;
            }
            else
            {
                if (room.Players.Any(p => p.Id == connectionId))
                    return new { ok = false, error = "Esta conexão já está na sala." };

                // slot livre por desconexão com o mesmo nome? deixa reassumir
                var sameName = room.Players.FirstOrDefault(p =>
                    string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                if (sameName != null && !sameName.Connected)
                {
                    sameName.Id = connectionId;
                    sameName.Token = token;
                    sameName.Connected = true;
                }
                else if (sameName != null)
                {
                    return new { ok = false, error = "Já tem alguém com esse nome na sala." };
                }
                else
                {
                    if (room.Players.Count >= 2)
                        return new { ok = false, error = "A sala já está cheia (é um jogo para dois)." };
                    if (room.Phase != GamePhase.Lobby)
                        return new { ok = false, error = "A partida já começou." };
                    room.Players.Add(new Player { Id = connectionId, Token = token, Name = name });
                }
            }
        }

        await _hub.Groups.AddToGroupAsync(connectionId, code);
        await BroadcastStateAsync(room);
        return new { ok = true, playerId = connectionId, code };
    }

    // ----------------------------------------------------------------- começar partida
    public async Task StartGameAsync(string connectionId, string code)
    {
        if (!_rooms.TryGetValue(code, out var room)) return;

        lock (room.Sync)
        {
            if (room.Phase != GamePhase.Lobby && room.Phase != GamePhase.GameOver) return;
            if (room.Players.Count < 2) return;
            if (!room.Players.All(p => p.Connected)) return;
            if (!room.Players.Any(p => p.Id == connectionId)) return; // qualquer um começa

            BuildPlaylist(room);
            room.Score = 0;
            room.CurrentIndex = -1;
            // quem começa dando a dica: o jogador que apertou "Começar"
            room.GiverId = connectionId;
            AdvanceToNextRound(room);
        }

        await BroadcastStateAsync(room);
    }

    // ----------------------------------------------------------------- "já dei a dica"
    public async Task ClueGivenAsync(string connectionId, string code)
    {
        if (!_rooms.TryGetValue(code, out var room)) return;
        bool changed = false;

        lock (room.Sync)
        {
            if (room.Phase != GamePhase.Clue) return;
            if (connectionId != room.GiverId) return;   // só quem dá a dica avança
            room.ClueGiven = true;
            room.Phase = GamePhase.Guessing;
            changed = true;
        }

        if (changed) await BroadcastStateAsync(room);
    }

    // ----------------------------------------------------------------- palpite ao vivo
    // repassa a posição atual do medidor só pra quem deu a dica acompanhar (não grava estado)
    public async Task MoveGuessAsync(string connectionId, string code, int value)
    {
        if (!_rooms.TryGetValue(code, out var room)) return;

        string? giver;
        int v;
        lock (room.Sync)
        {
            if (room.Phase != GamePhase.Guessing) return;
            var guesser = room.Players.FirstOrDefault(p => p.Id != room.GiverId);
            if (guesser == null || guesser.Id != connectionId) return; // só o adivinhador
            giver = room.GiverId;
            v = Math.Clamp(value, 0, 100);
        }

        if (giver != null)
            await _hub.Clients.Client(giver).SendAsync("guessMoved", v);
    }

    // ----------------------------------------------------------------- palpite
    public async Task SubmitGuessAsync(string connectionId, string code, int value)
    {
        if (!_rooms.TryGetValue(code, out var room)) return;
        bool changed = false;

        lock (room.Sync)
        {
            if (room.Phase != GamePhase.Guessing) return;
            var guesser = room.Players.FirstOrDefault(p => p.Id != room.GiverId);
            if (guesser == null || guesser.Id != connectionId) return; // só o adivinhador chuta

            room.Guess = Math.Clamp(value, 0, 100);
            ResolveRound(room);
            changed = true;
        }

        if (changed) await BroadcastStateAsync(room);
    }

    // ----------------------------------------------------------------- próxima rodada / fim
    public async Task NextRoundAsync(string connectionId, string code)
    {
        if (!_rooms.TryGetValue(code, out var room)) return;

        lock (room.Sync)
        {
            if (room.Phase != GamePhase.Reveal) return;
            if (!room.Players.Any(p => p.Id == connectionId)) return;
            AdvanceToNextRound(room);
        }

        await BroadcastStateAsync(room);
    }

    // ----------------------------------------------------------------- voltar ao lobby
    public async Task BackToLobbyAsync(string connectionId, string code)
    {
        if (!_rooms.TryGetValue(code, out var room)) return;

        lock (room.Sync)
        {
            if (!room.Players.Any(p => p.Id == connectionId)) return;
            room.Phase = GamePhase.Lobby;
            room.Playlist.Clear();
            room.CurrentIndex = -1;
            room.Score = 0;
            room.GiverId = null;
            room.Guess = null;
            room.ClueGiven = false;
        }

        await BroadcastStateAsync(room);
    }

    // ================================================================= internos

    private void BuildPlaylist(Room room)
    {
        room.Playlist.Clear();
        foreach (var t in Themes.OrderBy(_ => _rng.Next()).Take(RoundsPerGame))
            room.Playlist.Add(t);
    }

    private void AdvanceToNextRound(Room room)
    {
        // alterna quem dá a dica (na 1ª rodada o GiverId já foi definido no StartGame)
        if (room.CurrentIndex >= 0)
        {
            var next = room.Players.FirstOrDefault(p => p.Id != room.GiverId);
            if (next != null) room.GiverId = next.Id;
        }

        room.CurrentIndex++;
        room.Guess = null;
        room.ClueGiven = false;
        room.LastDistance = 0;

        if (room.CurrentIndex >= room.Playlist.Count)
        {
            room.Phase = GamePhase.GameOver;
        }
        else
        {
            room.Target = _rng.Next(MinTarget, MaxTarget + 1);
            room.Phase = GamePhase.Clue;
        }
    }

    private void ResolveRound(Room room)
    {
        int guess = room.Guess ?? 0;
        int dist = Math.Abs(room.Target - guess);
        room.LastDistance = dist;
        room.Score += dist;   // soma a diferença: quanto menor o total, mais entrosados
        room.Phase = GamePhase.Reveal;
    }

    // ----------------------------------------------------------------- desconexão
    public async Task HandleDisconnectAsync(string connectionId)
    {
        foreach (var room in _rooms.Values)
        {
            bool touched = false;
            lock (room.Sync)
            {
                var p = room.Players.FirstOrDefault(x => x.Id == connectionId);
                if (p != null) { p.Connected = false; touched = true; }
            }
            if (touched) await BroadcastStateAsync(room);
        }
    }

    // ----------------------------------------------------------------- broadcast do estado
    private async Task BroadcastStateAsync(Room room)
    {
        object dto;
        lock (room.Sync)
        {
            room.LastActivityUtc = DateTime.UtcNow;

            // o alvo só pode aparecer pra quem dá a dica (Clue/Guessing) ou pros dois no Reveal
            bool revealTarget = room.Phase == GamePhase.Reveal;

            dto = new
            {
                code = room.Code,
                phase = room.Phase.ToString(),
                roundIndex = room.CurrentIndex,
                roundTotal = room.Playlist.Count,
                theme = room.Theme,
                giverId = room.GiverId,
                score = room.Score,
                // alvo: exposto só no Reveal aqui; a fase Clue manda o alvo direcionado (abaixo)
                target = revealTarget ? room.Target : (int?)null,
                guess = room.Phase is GamePhase.Reveal ? room.Guess : null,
                lastDistance = room.LastDistance,
                clueGiven = room.ClueGiven,
                players = room.Players.Select(p => new
                {
                    id = p.Id,
                    name = p.Name,
                    connected = p.Connected,
                }).ToList(),
            };
        }

        await _hub.Clients.Group(room.Code).SendAsync("state", dto);

        // durante a Clue, só o dono da dica pode ver o alvo secreto na barra
        if (room.Phase == GamePhase.Clue && room.GiverId != null)
            await _hub.Clients.Client(room.GiverId).SendAsync("secretTarget", room.Target);
    }

    // ----------------------------------------------------------------- utilidades
    private void PurgeStaleRooms()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _rooms)
        {
            var room = kv.Value;
            bool stale;
            lock (room.Sync)
            {
                var idle = now - room.LastActivityUtc;
                var ninguem = !room.Players.Any(p => p.Connected);
                stale = (ninguem && idle > EmptyRoomTtl) || idle > IdleRoomTtl;
            }
            if (stale) _rooms.TryRemove(kv.Key, out _);
        }
    }

    private static string CleanName(string? name)
    {
        name = (name ?? "").Trim();
        return name.Length > MaxNameLength ? name[..MaxNameLength] : name;
    }

    private static string SanitizeToken(string? t)
    {
        t = (t ?? "").Trim();
        return t.Length > 64 ? t[..64] : t;
    }

    private static string GenerateCode()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // sem I,O,0,1
        return new string(Enumerable.Range(0, 4).Select(_ => chars[_rng.Next(chars.Length)]).ToArray());
    }
}
