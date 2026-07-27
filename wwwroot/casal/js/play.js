// ===== Quiz do Casal — celular do jogador =====
const $ = (id) => document.getElementById(id);

let connection;
let myId = null;
let myName = null;
let roomCode = null;
let joined = false;
let lastState = null;

// identidade estável: o connectionId muda ao reconectar, o token não
const myToken = (() => {
  const KEY = "casal.playerToken";
  let t = null;
  try { t = sessionStorage.getItem(KEY); } catch { /* modo privado */ }
  if (!t) {
    t = (crypto.randomUUID ? crypto.randomUUID() : String(Math.random()).slice(2) + Date.now());
    try { sessionStorage.setItem(KEY, t); } catch { /* ignora */ }
  }
  return t;
})();

const views = ["joinView", "lobbyView", "answerView", "voteView", "revealView", "overView"];
function show(view) { views.forEach(v => $(v).hidden = (v !== view)); }
function showErr(msg) { const e = $("joinError"); e.textContent = msg; e.hidden = false; }
function esc(s) { const d = document.createElement("div"); d.textContent = s || ""; return d.innerHTML; }

// ------------------------------------------------------------------ conexão
async function start() {
  connection = new signalR.HubConnectionBuilder()
    .withUrl("/hubs/casal")
    .withAutomaticReconnect()
    .build();

  connection.on("state", renderState);

  // ao reconectar vem um connectionId novo e a conexão sai do grupo: re-entra
  connection.onreconnected(async () => {
    if (!joined || !roomCode || !myName) return;
    try {
      const res = await connection.invoke("JoinRoom", roomCode, myName, myToken);
      if (res && res.ok) myId = res.playerId;
    } catch (e) { console.error(e); }
  });

  await connection.start();
  myId = connection.connectionId;

  const code = new URLSearchParams(location.search).get("code");
  if (code) $("codeInput").value = code.toUpperCase();
}

// ------------------------------------------------------------------ entrada
async function createRoom() {
  const name = $("nameInput").value.trim();
  $("joinError").hidden = true;
  if (!name) { showErr("Digite seu nome."); return; }
  const res = await connection.invoke("CreateRoom", name, myToken);
  if (!res.ok) { showErr(res.error); return; }
  afterJoin(res, name);
}

async function joinRoom() {
  const name = $("nameInput").value.trim();
  const code = $("codeInput").value.trim().toUpperCase();
  $("joinError").hidden = true;
  if (!name) { showErr("Digite seu nome."); return; }
  if (!code) { showErr("Digite o código da sala."); return; }
  const res = await connection.invoke("JoinRoom", code, name, myToken);
  if (!res.ok) { showErr(res.error); return; }
  afterJoin(res, name);
}

function afterJoin(res, name) {
  myId = res.playerId;
  myName = name;
  roomCode = res.code;
  joined = true;
  $("roomCode").textContent = roomCode;
}

// ------------------------------------------------------------------ render
function renderState(s) {
  if (!joined) return;
  lastState = s;
  roomCode = s.code;
  const me = s.players.find(p => p.id === myId);

  switch (s.phase) {
    case "Lobby":     return renderLobby(s);
    case "Answering": return renderAnswer(s, me);
    case "Voting":    return renderVote(s, me);
    case "Reveal":    return renderReveal(s);
    case "GameOver":  return renderOver(s);
  }
}

function badgeFor(mode) { return mode === "Solo" ? "🎯 Solo" : "💞 Sintonia"; }

function renderLobby(s) {
  show("lobbyView");
  $("roomCode").textContent = s.code;
  const box = $("lobbyPlayers");
  box.innerHTML = "";
  s.players.forEach(p => {
    const el = document.createElement("div");
    el.className = "pcard on";
    el.innerHTML = `<span class="dot"></span> ${esc(p.name)}${p.id === myId ? " (você)" : ""}`;
    box.appendChild(el);
  });
  if (s.players.length < 2) {
    const el = document.createElement("div");
    el.className = "pcard empty";
    el.innerHTML = `<span class="dot"></span> esperando o par…`;
    box.appendChild(el);
  }
  const ready = s.players.length === 2 && s.players.every(p => p.connected);
  $("startBtn").disabled = !ready;
  $("waitPartner").hidden = ready;
  $("lobbyHint").textContent = ready
    ? "Tudo pronto! Qualquer um pode começar."
    : `Compartilhe o código ${s.code} com seu par.`;
}

function renderAnswer(s, me) {
  show("answerView");
  $("qProgress").textContent = `${s.questionIndex + 1} / ${s.questionTotal}`;
  $("qBadge").textContent = badgeFor(s.mode);
  $("qText").textContent = s.question;

  const solo = s.mode === "Solo";
  const iAmTarget = solo && s.targetId === myId;
  $("soloNote").hidden = !solo;
  if (solo) {
    $("soloNote").textContent = iAmTarget
      ? "Essa é sobre VOCÊ — responda com sinceridade. Só você vai votar."
      : "Chute a resposta certa sobre seu par!";
  }

  const already = me && me.answered;
  $("answerInput").disabled = already;
  $("answerBtn").hidden = already;
  $("answerWait").hidden = !already;
  if (already) {
    const other = s.players.find(p => p.id !== myId);
    $("waitName").textContent = other ? other.name : "seu par";
  }
}

function renderVote(s, me) {
  show("voteView");
  $("qProgress2").textContent = `${s.questionIndex + 1} / ${s.questionTotal}`;
  $("qBadge2").textContent = badgeFor(s.mode);
  $("qText2").textContent = s.question;

  const canVote = me && me.canVote;
  const iVoted = me && me.voted;

  if (s.mode === "Solo") {
    $("voteInstruction").textContent = canVote
      ? "Qual resposta está certa sobre você?"
      : "Seu par está julgando…";
  } else {
    $("voteInstruction").textContent = "Toque na resposta que você acha a correta.";
  }

  const box = $("voteCards");
  box.innerHTML = "";
  s.players.forEach(p => {
    const card = document.createElement("div");
    const mine = p.id === myId;
    card.className = "ans" + (canVote && !iVoted ? " selectable" : " static");
    card.innerHTML = `<div class="who">${mine ? "Sua resposta" : "Resposta de " + esc(p.name)}</div>
                      <div class="txt">${esc(p.answer)}</div>`;
    if (canVote && !iVoted) card.onclick = () => vote(p.id);
    box.appendChild(card);
  });

  const waiting = !canVote || iVoted;
  $("voteWait").hidden = !waiting;
  if (waiting) {
    $("voteWaitMsg").textContent = !canVote
      ? "Só quem a pergunta se refere vota. Aguarde…"
      : "Voto registrado! Esperando terminar…";
  }
}

function renderReveal(s) {
  show("revealView");
  $("qText3").textContent = s.question;

  const banner = $("outcomeBanner");
  const msgs = {
    "sync-match": ["match", "💞 Em sintonia! +2 para cada um"],
    "sync-miss":  ["miss",  "🤔 Vocês discordaram dessa vez!"],
    "solo-hit":   ["match", "🎯 Acertou em cheio! +3 pra quem chutou"],
    "solo-miss":  ["miss",  "❌ Dessa vez não rolou o acerto"],
  };
  const [cls, text] = msgs[s.lastOutcome] || ["miss", ""];
  banner.className = "banner " + cls;
  banner.textContent = text;

  // qual resposta foi votada como certa (voto do alvo no Solo, ou voto convergente no Sync)
  const correctId = correctAnswerId(s);
  const box = $("revealCards");
  box.innerHTML = "";
  s.players.forEach(p => {
    const card = document.createElement("div");
    const isCorrect = p.id === correctId;
    card.className = "ans static" + (isCorrect ? " correct" : "");
    let pins = "";
    s.players.forEach(v => { if (v.voteFor === p.id) pins += `<span class="votepin">✓ ${esc(v.name)} votou aqui</span> `; });
    card.innerHTML = `<div class="who">${esc(p.name)}</div>
                      <div class="txt">${esc(p.answer)}</div>${pins ? "<div>" + pins + "</div>" : ""}`;
    box.appendChild(card);
  });

  renderScores($("revealScores"), s.players);
  $("nextBtn").textContent = (s.questionIndex + 1 >= s.questionTotal) ? "Ver resultado final →" : "Próxima pergunta →";
}

// resposta considerada certa para destaque: no Solo é a votada pelo alvo;
// no Sync (concordaram) é a resposta em que os dois votaram
function correctAnswerId(s) {
  if (s.mode === "Solo") {
    const target = s.players.find(p => p.id === s.targetId);
    return target ? target.voteFor : null;
  }
  if (s.lastOutcome === "sync-match" && s.players[0]) return s.players[0].voteFor;
  return null;
}

function renderOver(s) {
  show("overView");
  const sorted = [...s.players].sort((a, b) => b.score - a.score);
  renderScores($("finalScores"), sorted, true);
  let msg;
  if (sorted.length === 2 && sorted[0].score === sorted[1].score) {
    msg = "Empate! Vocês estão realmente conectados 💞";
  } else if (sorted.length === 2) {
    const total = sorted[0].score + sorted[1].score;
    msg = total >= 20 ? "Uau, vocês se conhecem MUITO bem! 🥰"
        : total >= 10 ? "Nada mal! Dá pra melhorar juntos 😉"
        : "Hora de conversar mais e se conhecer melhor 😅";
  } else msg = "";
  $("overMsg").textContent = msg;
}

function renderScores(box, players, big) {
  box.innerHTML = "";
  const max = Math.max(...players.map(p => p.score), 0);
  players.forEach(p => {
    const row = document.createElement("div");
    row.className = "row" + (big && p.score === max && max > 0 ? " lead" : "");
    row.innerHTML = `<span>${esc(p.name)}</span><b>${p.score}</b>`;
    box.appendChild(row);
  });
}

// ------------------------------------------------------------------ ações
async function sendAnswer() {
  const val = $("answerInput").value.trim();
  if (!val) return;
  $("answerBtn").disabled = true;
  try { await connection.invoke("SubmitAnswer", roomCode, val); }
  finally { $("answerBtn").disabled = false; }
}
async function vote(id) { await connection.invoke("SubmitVote", roomCode, id); }
async function startGame() { await connection.invoke("StartGame", roomCode); }
async function next() { await connection.invoke("NextQuestion", roomCode); }
async function again() { await connection.invoke("BackToLobby", roomCode); }

// ------------------------------------------------------------------ liga os botões
$("createBtn").onclick = createRoom;
$("joinBtn").onclick = joinRoom;
$("startBtn").onclick = startGame;
$("answerBtn").onclick = sendAnswer;
$("nextBtn").onclick = next;
$("againBtn").onclick = again;
$("codeInput").addEventListener("input", e => { e.target.value = e.target.value.toUpperCase(); });

start().catch(e => { console.error(e); showErr("Não consegui conectar. Recarregue a página."); });
