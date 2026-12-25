// Télécommande StreamDak : affiche la page montrée par le deck et envoie des appuis. Aucun secret n'est stocké ici : la clé du téléphone est dans un cookie
// que ce script ne peut pas lire. Tout texte reçu passe par textContent, jamais par du HTML.
'use strict';

const LOST = '[[Connexion au PC perdue, nouvel essai…]]';   // le PC remplace chaque texte entre doubles crochets par sa traduction
const $ = id => document.getElementById(id);
const tiles = new Map();     // clé de case -> { element, json }
let view = null, stream = null, retry = 0, silence = 0, starting = 0, messageTimer = 0, lastStatus = '';

function say(text, isError = false, delay = 4000) {
  clearTimeout(messageTimer);
  const box = $('message');
  box.textContent = text;
  box.classList.toggle('erreur', isError);
  if (delay) messageTimer = setTimeout(() => { box.textContent = ''; }, delay);
}

function post(path, body) {
  return fetch(path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body), signal: AbortSignal.timeout?.(8000) });
}

async function send(command) {
  try {
    const reply = await post('/api/commande', command);
    if (reply.status === 401) return showPairing('[[Ce téléphone n’est plus associé.]]');
    if (reply.status === 409) say(view?.blocked ?? '[[Le deck vient de changer : réessaie.]]', true);
  } catch { say('[[Le PC ne répond pas.]]', true); }
}

// La touche réagit au doigt sans attendre le PC ; sa réponse remplace ce signe
const RebondMs = 150, taps = new Map();   // bouton -> instant du dernier appui
async function press(e, id, at) {
  if (at - (taps.get(id) ?? -Infinity) < RebondMs) return;   // rebond du doigt : mesuré ici, car le réseau peut regrouper deux vrais appuis
  taps.set(id, at);
  navigator.vibrate?.(12);
  e.classList.add('envoi');
  await send({ do: 'press', n: id });
  e.classList.remove('envoi');
}

// ---------- affichage ----------

function make(tag, className, text) {
  const e = document.createElement(tag);
  if (className) e.className = className;
  if (text != null) e.textContent = text;
  return e;
}

function picture(name, className) {
  const img = make('img', className);
  img.alt = '';
  img.src = '/image/' + encodeURIComponent(name);
  return img;
}

function build(tile) {
  const isButton = !!tile.id;
  const e = make(isButton ? 'button' : 'div', 'touche');
  e.style.background = tile.fill;
  e.style.color = tile.text ?? '';
  if (isButton) {
    e.type = 'button';
    e.setAttribute('aria-label', tile.name);
    e.addEventListener('click', event => press(e, tile.id, event.timeStamp));
  } else e.classList.add('widget');
  if (tile.dimmed) e.classList.add('terne');
  if (tile.titleMode === 'top') e.classList.add('haut');
  if (tile.titleMode === 'bottom' || (tile.cover && tile.titleMode === 'stack')) e.classList.add('bas');

  if (tile.image && tile.cover) { e.classList.add('sur-image'); e.append(picture(tile.image, 'fond')); }
  else if (tile.image || tile.glyph || tile.emoji) {
    const icon = make('span', tile.glyph && !tile.image ? 'icone police' : 'icone', tile.image ? null : tile.glyph ?? tile.emoji);
    icon.setAttribute('aria-hidden', 'true');
    if (tile.image) icon.append(picture(tile.image));
    else { icon.style.background = tile.plate ?? ''; icon.style.color = tile.ink ?? ''; }
    e.append(icon);
  }
  if (tile.value) e.append(make('span', 'valeur', tile.value));
  if (tile.label) e.append(make('span', 'titre', tile.label));
  if (tile.detail) e.append(make('span', 'detail', tile.detail));
  if (tile.state) e.append(make('span', 'voyant ' + tile.state));
  if (tile.badge) e.append(make('span', 'badge', tile.badge));
  if (tile.progress != null) { const bar = make('span', 'avance'); bar.style.inlineSize = Math.round(tile.progress * 100) + '%'; e.append(bar); }
  if (tile.run) e.append(make('span', 'etat ' + tile.run));
  return e;
}

// La grille du deck est reprise telle quelle si les touches restent assez grandes ; sinon (téléphone en portrait) elles sont remises à la suite, dans le même ordre
function layout() {
  if (!view) return;
  const grid = $('grille'), columns = view.columns || 1, rows = view.rows || 1;
  const exact = grid.clientWidth / columns >= 76 && window.innerHeight * 0.72 / rows >= 54;
  const fit = exact ? columns : Math.max(3, Math.floor(grid.clientWidth / 104));
  grid.classList.toggle('exacte', exact);
  grid.style.gridTemplateColumns = `repeat(${fit}, minmax(0, 1fr))`;
  grid.style.gridTemplateRows = exact ? `repeat(${rows}, minmax(0, 1fr))` : '';
  for (const tile of view.tiles ?? []) {
    const e = tiles.get(keyOf(tile))?.element;
    if (!e) continue;
    const cell = tile.cell ?? 0, width = tile.width ?? 1, height = tile.height ?? 1;
    e.style.gridColumn = exact ? `${cell % columns + 1} / span ${Math.min(width, columns)}` : `span ${Math.min(width, fit)}`;
    e.style.gridRow = exact ? `${Math.floor(cell / columns) + 1} / span ${Math.min(height, rows)}` : `span ${Math.min(height, 2)}`;
  }
}

const keyOf = tile => tile.id ? 'b' + tile.id : 'w' + (tile.cell ?? 0);

function renderTiles() {
  const grid = $('grille'), wanted = new Set();
  let before = null;
  for (const tile of view.tiles ?? []) {
    const key = keyOf(tile), json = JSON.stringify(tile), old = tiles.get(key);
    wanted.add(key);
    let element = old?.element;
    if (old?.json !== json) {
      element = build(tile);
      const focused = old && document.activeElement === old.element;
      if (old) old.element.replaceWith(element);
      tiles.set(key, { element, json });
      if (focused) element.focus();
    }
    const place = before ? before.nextSibling : grid.firstChild;
    if (place !== element) grid.insertBefore(element, place);
    before = element;
  }
  for (const [key, { element }] of tiles) if (!wanted.has(key)) { element.remove(); tiles.delete(key); }
}

let tabsJson = '', profilesJson = '';

function render(next) {
  view = next;
  $('appairage').hidden = true;
  $('deck').hidden = false;
  for (const [name, color] of Object.entries(view.theme ?? {})) document.documentElement.style.setProperty('--' + name, color);
  document.documentElement.style.colorScheme = view.dark ? 'dark' : 'light';
  document.querySelector('meta[name=theme-color]').content = view.theme?.window ?? '#121316';

  $('retour').hidden = !view.inFolder;
  $('chemin').textContent = view.path ?? '';
  $('blocage').hidden = !view.blocked;
  $('blocage').textContent = view.blocked ?? '';

  const profiles = JSON.stringify([view.profiles, view.profile]);
  if (profiles !== profilesJson) {
    profilesJson = profiles;
    $('choix-profil').hidden = (view.profiles ?? []).length < 2;
    $('profil').replaceChildren(...(view.profiles ?? []).map(name => new Option(name, name, false, name === view.profile)));
  }

  const tabs = JSON.stringify(view.tabs);
  if (tabs !== tabsJson) {
    tabsJson = tabs;
    $('pages').hidden = (view.tabs ?? []).length < 2;
    $('pages').replaceChildren(...(view.tabs ?? []).map(tab => {
      const b = make('button', '', tab.text);
      b.type = 'button';
      if (tab.active) b.setAttribute('aria-current', 'page');
      if (tab.badge) b.append(make('span', 'badge', tab.badge));
      b.addEventListener('click', () => send({ do: 'page', n: tab.index ?? 0 }));
      return b;
    }));
    $('pages').querySelector('[aria-current]')?.scrollIntoView({ inline: 'center', block: 'nearest' });
  }

  const sub = view.sub ?? 0, subs = view.subs ?? 1;
  $('sous').hidden = subs < 2;
  if (subs > 1) {
    const step = (text, label, to) => {
      const b = make('button', '', text);
      b.type = 'button';
      b.setAttribute('aria-label', label);
      b.addEventListener('click', () => send({ do: 'sub', n: (to + subs) % subs }));
      return b;
    };
    $('sous').replaceChildren(step('‹', '[[Sous-page précédente]]', sub - 1), make('span', '', `${sub + 1} / ${subs}`), step('›', '[[Sous-page suivante]]', sub + 1));
  }

  renderTiles();
  layout();
  const status = view.status ?? '';
  if (status !== lastStatus && status) say(status, view.statusIsError);
  lastStatus = status;
}

// ---------- appairage ----------

function showPairing(error = '') {
  close();
  view = null;
  $('deck').hidden = true;
  $('appairage').hidden = false;
  $('erreur').textContent = error;
}

async function pair(code) {
  try {
    const reply = await post('/api/appairer', { code });
    if (reply.ok) return start();
    showPairing('[[Code refusé ou expiré. Affiche un nouveau code sur le PC.]]');
  } catch { showPairing('[[Le PC ne répond pas.]]'); }
}

// ---------- connexion ----------

function close() {
  clearTimeout(retry);
  retry = 0;
  clearTimeout(silence);
  stream?.close();
  stream = null;
}

// Le PC donne signe de vie toutes les 15 s. Un Wi-Fi ou un filtre réseau peut perdre la connexion sans le dire : sans cette veille, la vue resterait figée
function alive() {
  clearTimeout(silence);
  silence = setTimeout(start, 35000);
}

async function start() {
  close();
  starting++;
  try {
    const reply = await fetch('/api/etat', { cache: 'no-store', signal: AbortSignal.timeout?.(8000) });
    if (reply.status === 401) return showPairing();
    if (!reply.ok) throw new Error(String(reply.status));
    render(await reply.json());
  } catch {
    say(LOST, true, 0);
    clearTimeout(retry);
    retry = setTimeout(start, 2500);
    return;
  } finally { starting--; }
  if (document.hidden) return;
  close();
  const mine = stream = new EventSource('/api/flux');
  alive();
  mine.addEventListener('vie', () => { if (stream === mine) alive(); });
  mine.onopen = () => { if ($('message').textContent === LOST) say('', false, 0); };
  mine.onmessage = e => { if (stream === mine) { alive(); render(JSON.parse(e.data)); } };
  mine.onerror = () => { if (stream === mine) { close(); retry = setTimeout(start, 1000); } };   // révoqué ou coupé : start() fait la différence
}

// Filet : une page visible sans flux, ni essai en cours, ni essai prévu resterait figée sans rien dire
setInterval(() => { if (!document.hidden && !$('deck').hidden && !stream && !retry && !starting) start(); }, 3000);
window.addEventListener('online', () => { if (!document.hidden && !$('deck').hidden && !starting) start(); });

// Conseil montré jusqu'à ce qu'il soit masqué ; ce choix est la seule chose gardée par la page
const tip = 'conseil-certificat';
try { $('conseil').hidden = localStorage.getItem(tip) === 'non'; } catch { /* stockage refusé : le conseil reste */ }
$('masquer').addEventListener('click', () => { $('conseil').hidden = true; try { localStorage.setItem(tip, 'non'); } catch { /* il reviendra */ } });

$('retour').addEventListener('click', () => send({ do: 'back' }));
$('profil').addEventListener('change', e => send({ do: 'profile', name: e.target.value }));
$('formulaire').addEventListener('submit', e => { e.preventDefault(); pair($('code').value); });
window.addEventListener('resize', layout);
// Écran éteint ou autre application : le flux est fermé, le PC peut se mettre au repos ; au retour, la vue est relue
document.addEventListener('visibilitychange', () => { if (document.hidden) close(); else if (!$('deck').hidden) start(); });

const code = location.hash.slice(1);
if (code) { history.replaceState(null, '', '/'); pair(code); } else start();
