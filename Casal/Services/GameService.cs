using Casal.Data;
using Casal.Hubs;
using Casal.Models;
using Microsoft.AspNetCore.SignalR;
using System.Collections.Concurrent;

namespace Casal.Services;

public class GameService
{
    private readonly IHubContext<GameHub> _hub;
    private readonly ConcurrentDictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Random _rng = new();

    // placar cooperativo: +1 pro casal por pergunta acertada (sem ponto individual)
    private const int CouplePoint = 1;

    // roteiro da partida
    private const int QuestionsPerGame = 20; // total de perguntas na partida
    private const int MaxAnswerLength = 120;

    // limites de recurso
    private const int MaxRooms = 200;
    private static readonly TimeSpan EmptyRoomTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan IdleRoomTtl = TimeSpan.FromHours(3);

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
            if (!room.Players.Any(p => p.Id == connectionId)) return; // qualquer um do casal começa

            BuildPlaylist(room);
            room.CoupleScore = 0;
            room.CurrentIndex = -1;
            AdvanceToNextQuestion(room);
        }

        await BroadcastStateAsync(room);
    }

    // ----------------------------------------------------------------- responder
    public async Task SubmitAnswerAsync(string connectionId, string code, string answer)
    {
        if (!_rooms.TryGetValue(code, out var room)) return;
        bool changed = false;

        lock (room.Sync)
        {
            if (room.Phase != GamePhase.Answering) return;
            var p = room.Players.FirstOrDefault(x => x.Id == connectionId);
            if (p == null) return;

            answer = (answer ?? "").Trim();
            if (answer.Length == 0) return;
            if (answer.Length > MaxAnswerLength) answer = answer[..MaxAnswerLength];

            p.Answer = answer;
            changed = true;

            // os dois responderam? passa para a votação
            if (room.Players.Count == 2 && room.Players.All(x => !string.IsNullOrEmpty(x.Answer)))
                room.Phase = GamePhase.Voting;
        }

        if (changed) await BroadcastStateAsync(room);
    }

    // ----------------------------------------------------------------- votar
    // O jogador toca na resposta que considera "certa" (guarda o Id do dono da resposta).
    public async Task SubmitVoteAsync(string connectionId, string code, string forPlayerId)
    {
        if (!_rooms.TryGetValue(code, out var room)) return;
        bool changed = false;

        lock (room.Sync)
        {
            if (room.Phase != GamePhase.Voting) return;
            var rq = room.Current;
            if (rq == null) return;

            var voter = room.Players.FirstOrDefault(x => x.Id == connectionId);
            if (voter == null) return;
            if (!CanVote(rq, voter.Id)) return;                       // no Solo, só o alvo vota
            // o voto é o Id de um jogador (a resposta dele) ou "OS DOIS estão certos"
            if (forPlayerId != Room.VoteBoth && room.Players.All(x => x.Id != forPlayerId)) return;

            voter.VoteFor = forPlayerId;

            // todos os eleitores já votaram? resolve
            var voters = room.Players.Where(p => CanVote(rq, p.Id)).ToList();
            if (voters.All(v => !string.IsNullOrEmpty(v.VoteFor)))
            {
                ResolveQuestion(room, rq);
                changed = true;
            }
            else changed = true;
        }

        if (changed) await BroadcastStateAsync(room);
    }

    // ----------------------------------------------------------------- próxima pergunta / fim
    public async Task NextQuestionAsync(string connectionId, string code)
    {
        if (!_rooms.TryGetValue(code, out var room)) return;

        lock (room.Sync)
        {
            if (room.Phase != GamePhase.Reveal) return;
            if (!room.Players.Any(p => p.Id == connectionId)) return;
            AdvanceToNextQuestion(room);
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
            room.LastOutcome = null;
            room.CoupleScore = 0;
            foreach (var p in room.Players) { p.Answer = null; p.VoteFor = null; }
        }

        await BroadcastStateAsync(room);
    }

    // ================================================================= internos

    private static bool CanVote(RoundQuestion rq, string playerId) =>
        rq.Base.Mode == QuestionMode.Sync || rq.TargetId == playerId;

    private void BuildPlaylist(Room room)
    {
        room.Playlist.Clear();

        var sync = QuestionBank.Sync.OrderBy(_ => _rng.Next()).ToList();
        var solo = QuestionBank.Solo.OrderBy(_ => _rng.Next()).ToList();

        // metade sobre o casal, metade sobre cada um (alternando o alvo)
        int soloCount = QuestionsPerGame / 2;
        int syncCount = QuestionsPerGame - soloCount;

        var picks = new List<RoundQuestion>();
        foreach (var q in sync.Take(syncCount))
            picks.Add(new RoundQuestion { Base = q });

        int turn = 0;
        foreach (var q in solo.Take(soloCount))
        {
            // alterna a quem a pergunta se refere entre os dois jogadores
            var target = room.Players[turn % room.Players.Count];
            picks.Add(new RoundQuestion { Base = q, TargetId = target.Id });
            turn++;
        }

        // embaralha a ordem final para não agrupar os modos
        foreach (var rq in picks.OrderBy(_ => _rng.Next()))
            room.Playlist.Add(rq);
    }

    private void AdvanceToNextQuestion(Room room)
    {
        foreach (var p in room.Players) { p.Answer = null; p.VoteFor = null; }
        room.LastOutcome = null;
        room.CurrentIndex++;

        room.Phase = room.CurrentIndex >= room.Playlist.Count
            ? GamePhase.GameOver
            : GamePhase.Answering;
    }

    private void ResolveQuestion(Room room, RoundQuestion rq)
    {
        var a = room.Players.ElementAtOrDefault(0);
        var b = room.Players.ElementAtOrDefault(1);
        if (a == null || b == null) return;

        if (rq.Base.Mode == QuestionMode.Sync)
        {
            // os dois votaram igual (mesma resposta, ou os dois em "OS DOIS") => casal pontua
            if (!string.IsNullOrEmpty(a.VoteFor) && a.VoteFor == b.VoteFor)
            {
                room.CoupleScore += CouplePoint;
                room.LastOutcome = "sync-match";
            }
            else
            {
                room.LastOutcome = "sync-miss";
            }
        }
        else // Solo: o alvo confirma se o chute do parceiro está certo (ou "os dois")
        {
            var target = room.Players.FirstOrDefault(p => p.Id == rq.TargetId);
            var partner = room.Players.FirstOrDefault(p => p.Id != rq.TargetId);
            // acertou se o alvo apontou a resposta do parceiro OU marcou "OS DOIS estão certos"
            if (target != null && partner != null &&
                (target.VoteFor == partner.Id || target.VoteFor == Room.VoteBoth))
            {
                room.CoupleScore += CouplePoint;
                room.LastOutcome = "solo-hit";
            }
            else
            {
                room.LastOutcome = "solo-miss";
            }
        }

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
            var rq = room.Current;
            bool revealAnswers = room.Phase is GamePhase.Voting or GamePhase.Reveal;

            dto = new
            {
                code = room.Code,
                phase = room.Phase.ToString(),
                questionIndex = room.CurrentIndex,
                questionTotal = room.Playlist.Count,
                question = rq != null ? room.ResolveText(rq) : null,
                mode = rq?.Base.Mode.ToString(),
                category = rq?.Base.Category,
                targetId = rq?.TargetId,
                lastOutcome = room.LastOutcome,
                coupleScore = room.CoupleScore,
                players = room.Players.Select(p => new
                {
                    id = p.Id,
                    name = p.Name,
                    connected = p.Connected,
                    answered = !string.IsNullOrEmpty(p.Answer),
                    voted = !string.IsNullOrEmpty(p.VoteFor),
                    // só expõe o texto da resposta e o voto quando faz sentido revelar
                    answer = revealAnswers ? p.Answer : null,
                    voteFor = room.Phase == GamePhase.Reveal ? p.VoteFor : null,
                    canVote = rq != null && CanVote(rq, p.Id),
                }).ToList(),
            };
        }

        await _hub.Clients.Group(room.Code).SendAsync("state", dto);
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
        return name.Length > 20 ? name[..20] : name;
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
