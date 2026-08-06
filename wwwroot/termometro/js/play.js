// ===== Termômetro — celular do jogador =====
const $ = (id) => document.getElementById(id);

let connection;
let myId = null;
let myName = null;
let roomCode = null;
let joined = false;
let lastState = null;
let secretTarget = null;   // nota secreta que só quem dá a dica recebe
let guessValue = 50;       // palpite atual do adivinhador (0..100)
let liveGuessVal = 50;     // última posição ao vivo do outro (lado de quem deu a dica)
let canGuess = false;      // o adivinhador só pode arrastar quando a dica já foi dada

// identidade estável: o connectionId muda ao reconectar, o token não
const myToken = (() => {
  const KEY = "termometro.playerToken";
  let t = null;
  try { t = sessionStorage.getItem(KEY); } catch { /* modo privado */ }
  if (!t) {
    t = (crypto.randomUUID ? crypto.randomUUID() : String(Math.random()).slice(2) + Date.now());
    try { sessionStorage.setItem(KEY, t); } catch { /* ignora */ }
  }
  return t;
})();

const views = ["joinView", "lobbyView", "clueView", "guessView", "revealView", "overView"];
function show(view) { views.forEach(v => $(v).hidden = (v !== view)); }
function showErr(msg) { const e = $("joinError"); e.textContent = msg; e.hidden = false; }
function esc(s) { const d = document.createElement("div"); d.textContent = s || ""; return d.innerHTML; }

// ------------------------------------------------------------------ conexão
async function start() {
  connection = new signalR.HubConnectionBuilder()
    .withUrl("/hubs/termometro")
    .withAutomaticReconnect()
    .build();

  connection.on("state", renderState);
  connection.on("secretTarget", (t) => { secretTarget = t; if (lastState) renderState(lastState); });
  // quem deu a dica recebe a posição ao vivo do 👉 do outro
  connection.on("guessMoved", (v) => {
    liveGuessVal = v;
    const el = $("clueLiveGuess");
    if (el && !el.hidden) setMarker(el, v);
  });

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
  joined = true; myName = name;
  const res = await connection.invoke("CreateRoom", name, myToken);
  if (!res.ok) { joined = false; showErr(res.error); return; }
  afterJoin(res, name);
}

async function joinRoom() {
  const name = $("nameInput").value.trim();
  const code = $("codeInput").value.trim().toUpperCase();
  $("joinError").hidden = true;
  if (!name) { showErr("Digite seu nome."); return; }
  if (!code) { showErr("Digite o código da sala."); return; }
  joined = true; myName = name; roomCode = code;
  const res = await connection.invoke("JoinRoom", code, name, myToken);
  if (!res.ok) { joined = false; showErr(res.error); return; }
  afterJoin(res, name);
}

function afterJoin(res, name) {
  myId = res.playerId;
  myName = name;
  roomCode = res.code;
  joined = true;
  $("roomCode").textContent = roomCode;
  if (lastState) renderState(lastState);
}

// ------------------------------------------------------------------ render
function renderState(s) {
  if (!joined) return;
  lastState = s;
  roomCode = s.code;
  const iGive = s.giverId === myId;

  switch (s.phase) {
    case "Lobby":    return renderLobby(s);
    case "Clue":     return iGive ? renderClue(s) : renderGuessWaiting(s);
    case "Guessing": return iGive ? renderClueDone(s) : renderGuess(s);
    case "Reveal":   return renderReveal(s);
    case "GameOver": return renderOver(s);
  }
}

function otherName(s) {
  const o = s.players.find(p => p.id !== myId);
  return o ? o.name : "seu par";
}

function renderLobby(s) {
  show("lobbyView");
  $("roomCode").textContent = s.code;
  const box = $("lobbyPlayers");
  box.innerHTML = "";
  s.players.forEach(p => {
    const el = document.createElement("div");
    el.className = "pcard";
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
    ? "Tudo pronto! Quem apertar Começar dá a 1ª dica."
    : `Compartilhe o código ${s.code} com seu par.`;
}

// --- quem dá a dica, ainda escolhendo (fase Clue) ---
function renderClue(s) {
  show("clueView");
  $("clueProgress").textContent = `${s.roundIndex + 1} / ${s.roundTotal}`;
  $("clueTheme").textContent = s.theme;
  $("partnerName").textContent = otherName(s);
  const t = secretTarget;
  if (t != null) {
    setMarker($("clueMarker"), t);
    $("clueFill").style.height = t + "%";
    $("clueValue").textContent = t;
  }
  $("clueLiveGuess").hidden = true;   // ainda não tem palpite pra acompanhar
  // reabilita o botão (senão trava quando o mesmo jogador dá a dica de novo)
  const b = $("clueBtn");
  b.disabled = false;
  b.textContent = "Já dei a dica →";
}

// quem deu a dica já apertou e espera o palpite (fase Guessing, sou o giver)
function renderClueDone(s) {
  show("clueView");
  $("clueProgress").textContent = `${s.roundIndex + 1} / ${s.roundTotal}`;
  $("clueTheme").textContent = s.theme;
  $("partnerName").textContent = otherName(s);
  const t = secretTarget;
  if (t != null) { setMarker($("clueMarker"), t); $("clueFill").style.height = t + "%"; $("clueValue").textContent = t; }
  // acompanha o 👉 do outro ao vivo
  const live = $("clueLiveGuess");
  live.hidden = false;
  setMarker(live, liveGuessVal);
  const b = $("clueBtn");
  b.disabled = true;
  b.textContent = `👀 Acompanhe ${otherName(s)} chutando…`;
}

// adivinhador esperando a dica (fase Clue, não sou o giver)
function renderGuessWaiting(s) {
  show("guessView");
  $("guessProgress").textContent = `${s.roundIndex + 1} / ${s.roundTotal}`;
  $("guessTheme").textContent = s.theme;
  $("waitGiverName").textContent = otherName(s);
  $("guessWaitClue").hidden = false;
  $("guessBtn").hidden = true;
  canGuess = false;
  $("guessMeter").classList.add("waiting");   // medidor cinza: ainda não pode mexer
  $("guessFill").style.height = "0%";
  setMarker($("guessMarker"), 0);
  $("guessValue").textContent = "??";         // sem palpite ainda
}

// adivinhador movendo o medidor (fase Guessing, não sou o giver)
function renderGuess(s) {
  show("guessView");
  $("guessProgress").textContent = `${s.roundIndex + 1} / ${s.roundTotal}`;
  $("guessTheme").textContent = s.theme;
  $("guessWaitClue").hidden = true;
  $("guessMeter").classList.remove("waiting");   // agora fica colorido e arrastável
  canGuess = true;
  const b = $("guessBtn");
  b.hidden = false; b.disabled = false; b.textContent = "Confirmar palpite ✓";
  guessValue = 0;
  applyGuess(0);   // sempre começa no zero (00), sem herdar o palpite anterior
  sendMove();      // mostra a posição inicial pro outro já acompanhar
}

function renderReveal(s) {
  show("revealView");
  $("revealTheme").textContent = s.theme;
  const t = s.target, g = s.guess ?? 0, d = s.lastDistance;

  setMarker($("revealTarget"), t);
  setMarker($("revealGuess"), g);
  $("revealTargetNum").textContent = t;
  $("revealGuessNum").textContent = g;
  $("revealDist").textContent = d + (d === 1 ? " ponto" : " pontos") + " de distância";

  // quanto MENOR a diferença, melhor
  const banner = $("revealBanner");
  let cls, txt;
  if (d <= 7)       { cls = "great"; txt = `🔥 Na mosca! só ${d} de diferença`; }
  else if (d <= 20) { cls = "ok";    txt = `👍 Perto! ${d} de diferença`; }
  else              { cls = "miss";  txt = `😬 Longe… ${d} de diferença`; }
  banner.className = "banner " + cls;
  banner.textContent = txt;

  coupleScore($("revealScore"), s);
  $("nextBtn").textContent = (s.roundIndex + 1 >= s.roundTotal) ? "Ver resultado final →" : "Próxima rodada →";
}

function renderOver(s) {
  show("overView");
  coupleScore($("finalScore"), s, true);
  // diferença MÉDIA por rodada define o entrosamento (menor = melhor)
  const avg = s.score / (s.roundTotal || 1);
  let title, msg;
  if (avg <= 10)      { title = "🔥 Entrosamento incrível!"; msg = "Vocês têm um entrosamento incrível!"; }
  else if (avg <= 20) { title = "🙂 Nada mal";               msg = "Ah, até que dá pro gasto."; }
  else                { title = "😵 Fracasso total";         msg = "Vixe… fracasso total."; }
  $("overTitle").textContent = title;
  $("overMsg").textContent = msg;
}

function coupleScore(box, s, big) {
  box.className = "couplescore" + (big ? " big" : "");
  box.innerHTML = `<span class="label">Diferença total (quanto menor, melhor)</span>
                   <span class="val">${s.score}</span>`;
}

// ------------------------------------------------------------------ marcador / medidor
// value 0..100 -> posição a partir de baixo. bottom = value%
function setMarker(el, value) { el.style.bottom = value + "%"; }

function applyGuess(v) {
  guessValue = Math.max(0, Math.min(100, Math.round(v)));
  $("guessFill").style.height = guessValue + "%";
  setMarker($("guessMarker"), guessValue);
  $("guessValue").textContent = String(guessValue).padStart(2, "0"); // ex.: 00, 05, 55
}

// arrastar/tocar no medidor do adivinhador
function meterValueFromEvent(e) {
  const meter = $("guessMeter");
  const rect = meter.getBoundingClientRect();
  const clientY = (e.touches && e.touches[0]) ? e.touches[0].clientY : e.clientY;
  const frac = 1 - (clientY - rect.top) / rect.height; // topo = 1
  return frac * 100;
}
// envia a posição ao vivo pro outro acompanhar, no máximo a cada 60ms
let lastMoveSent = 0;
function sendMove(force) {
  if (!connection || !roomCode || !canGuess) return;
  const now = Date.now();
  if (!force && now - lastMoveSent < 60) return;
  lastMoveSent = now;
  connection.invoke("MoveGuess", roomCode, guessValue).catch(() => {});
}

let dragging = false;
function bindMeter() {
  const meter = $("guessMeter");
  const down = (e) => { if (!canGuess) return; dragging = true; applyGuess(meterValueFromEvent(e)); sendMove(); e.preventDefault(); };
  const move = (e) => { if (dragging && canGuess) { applyGuess(meterValueFromEvent(e)); sendMove(); e.preventDefault(); } };
  const up = () => { if (dragging) sendMove(true); dragging = false; };
  meter.addEventListener("mousedown", down);
  meter.addEventListener("touchstart", down, { passive: false });
  window.addEventListener("mousemove", move);
  window.addEventListener("touchmove", move, { passive: false });
  window.addEventListener("mouseup", up);
  window.addEventListener("touchend", up);
}

// ------------------------------------------------------------------ ações
async function startGame() { await connection.invoke("StartGame", roomCode); }
async function clueGiven() { $("clueBtn").disabled = true; await connection.invoke("ClueGiven", roomCode); }
async function sendGuess() {
  $("guessBtn").disabled = true;
  try { await connection.invoke("SubmitGuess", roomCode, guessValue); }
  catch (e) { $("guessBtn").disabled = false; }
}
async function next() { await connection.invoke("NextRound", roomCode); }
async function again() { await connection.invoke("BackToLobby", roomCode); }

// ------------------------------------------------------------------ liga os botões
$("createBtn").onclick = createRoom;
$("joinBtn").onclick = joinRoom;
$("startBtn").onclick = startGame;
$("clueBtn").onclick = clueGiven;
$("guessBtn").onclick = sendGuess;
$("nextBtn").onclick = next;
$("againBtn").onclick = again;
$("codeInput").addEventListener("input", e => { e.target.value = e.target.value.toUpperCase(); });

bindMeter();
start().catch(e => { console.error(e); showErr("Não consegui conectar. Recarregue a página."); });
