// Giocatore automatico: entra nel server, cammina e corre in direzioni diverse (genera mondo nuovo) per N minuti.
const mineflayer = require('mineflayer');
const minutes = parseFloat(process.env.MINUTI || '10');
const version = process.env.VERSIONE || false;
const end = Date.now() + minutes * 60000;
let bot = null, disconnects = 0, deaths = 0, joins = 0;
const t0 = Date.now();
function inNetherNow() { return bot && bot.game && String(bot.game.dimension).includes('nether'); }
function log(s) { console.log('[' + ((Date.now() - t0) / 1000).toFixed(0).padStart(4) + ' s] ' + s); }

function start() {
  bot = mineflayer.createBot({ host: '127.0.0.1', port: 25565, username: 'ProvaBot', version, auth: 'offline' });
  bot.once('spawn', () => {
    joins++;
    log('entrato nel mondo (ingresso n. ' + joins + ')');
    if (process.env.NETHER !== '1') { bot.setControlState('forward', true); bot.setControlState('sprint', true); }
    if (process.env.PESANTE === '1') bot.chat('/gamemode creative');
  });
  bot.on('death', () => { deaths++; log('morto, rinasce'); });
  bot.on('kicked', r => log('buttato fuori: ' + JSON.stringify(r)));
  bot.on('error', e => log('errore: ' + e.message));
  bot.on('end', r => {
    if (Date.now() >= end) return;
    disconnects++;
    log('disconnesso (' + r + '), rientro tra 5 s');
    setTimeout(start, 5000);
  });
}

if (process.env.NETHER !== '1') setInterval(() => {
  if (!bot || !bot.entity) return;
  bot.look(Math.random() * Math.PI * 2, 0, true).catch(() => {});
}, 15000);
if (process.env.NETHER !== '1') setInterval(() => {
  if (!bot || !bot.entity) return;
  bot.setControlState('jump', true);
  setTimeout(() => bot && bot.setControlState('jump', false), 400);
}, 1500);
// prova pesante: ogni 20 s si sposta di 300 blocchi su terreno mai visto (il server deve generare mondo nuovo)
let hop = 0;
if (process.env.PESANTE === '1') setInterval(() => {
  if (!bot || !bot.entity) return;
  hop++;
  const x = hop * 300, z = (hop % 2) * 300;
  bot.chat('/spreadplayers ' + x + ' ' + z + ' 0 20 false @s');
}, 20000);

setInterval(() => {
  if (!bot || !bot.entity) { log('non connesso'); return; }
  const p = bot.entity.position;
  log((inNetherNow() ? '[Nether] ' : '') + 'posizione ' + p.x.toFixed(0) + ' ' + p.y.toFixed(0) + ' ' + p.z.toFixed(0) +
      '  vita ' + bot.health.toFixed(0) + '  fame ' + bot.food + '  ping ' + (bot.player ? bot.player.ping : '?') + ' ms' + (hop ? '  salti ' + hop : ''));
}, 30000);

setTimeout(() => {
  log('FINE: ' + minutes + ' minuti di gioco. Ingressi ' + joins + ', disconnessioni ' + disconnects + ', morti ' + deaths);
  if (process.env.NETHER === '1') log('Nether: giri ' + giro + ', viaggi col portale ' + viaPortal + ', con /execute ' + viaTp + ', chest aperte ' + chests + ', chest non riuscite ' + chestFail);
  try { bot.quit(); } catch (e) {}
  setTimeout(() => process.exit(disconnects > 0 || joins === 0 ? 1 : 0), 2000);
}, minutes * 60000);

// ---------------------------------------------------------------- prova Nether
// Ogni giro: zona nuova nell'Overworld, chest aperta, portale vero costruito davanti, si entra nel Nether,
// chest aperta anche lì, si esce dal portale e si rientra nell'Overworld. Se il portale non porta (fisica del bot),
// si cambia dimensione con /execute in ... (conta a parte).
const sleep = ms => new Promise(r => setTimeout(r, ms));
let viaPortal = 0, viaTp = 0, chests = 0, chestFail = 0, giro = 0;
const inNether = () => bot && bot.game && String(bot.game.dimension).includes('nether');
async function waitDim(nether, ms) {
  const t = Date.now();
  while (Date.now() - t < ms) { if (bot && bot.entity && inNether() === nether) return true; await sleep(250); }
  return false;
}
async function openChestHere(dx) {
  bot.chat('/setblock ~' + dx + ' ~ ~ minecraft:chest');
  await sleep(700);
  const p = bot.entity.position.floored().offset(dx, 0, 0);
  bot.chat('/item replace block ' + p.x + ' ' + p.y + ' ' + p.z + ' container.0 with minecraft:diamond 7');
  await sleep(500);
  const b = bot.findBlock({ matching: bot.registry.blocksByName.chest.id, maxDistance: 6 });
  if (!b) { chestFail++; log('chest non trovata'); return; }
  try {
    const c = await bot.openContainer(b);
    const n = c.containerItems().reduce((a, i) => a + i.count, 0);
    chests++;
    log('chest aperta in ' + (inNether() ? 'Nether' : 'Overworld') + ' (' + n + ' oggetti)');
    await sleep(800);
    c.close();
  } catch (e) { chestFail++; log('chest non aperta: ' + e.message); }
}
function buildPortal() {
  bot.chat('/fill ~1 ~ ~-2 ~3 ~4 ~3 minecraft:air');
  bot.chat('/fill ~2 ~-1 ~-1 ~2 ~3 ~2 minecraft:obsidian');
  bot.chat('/fill ~2 ~ ~ ~2 ~2 ~1 minecraft:nether_portal[axis=z]');
}
async function walk(dir, ms) {
  bot.setControlState(dir, true); await sleep(ms); bot.setControlState(dir, false);
}
async function netherLoop() {
  await sleep(3000);
  bot.chat('/gamemode creative');
  await sleep(1000);
  while (Date.now() < end) {
    if (!bot || !bot.entity) { await sleep(1000); continue; }
    giro++;
    try {
      // 1. Overworld, zona nuova (ogni giro 400 blocchi più in là = 50 nel Nether)
      if (inNether()) { bot.chat('/execute in minecraft:overworld run spreadplayers 0 0 0 10 false @s'); await waitDim(false, 15000); }
      bot.chat('/spreadplayers ' + (giro * 400) + ' ' + ((giro % 3) * 200) + ' 0 5 false @s');
      await sleep(4000);
      await openChestHere(-2);
      // 2. portale vero verso il Nether
      buildPortal();
      await sleep(1200);
      await bot.look(-Math.PI / 2, 0, true);   // verso +x
      const t0 = Date.now();
      walk('forward', 1500);
      if (await waitDim(true, 20000)) { viaPortal++; log('ENTRATO nel Nether dal portale (' + ((Date.now() - t0) / 1000).toFixed(1) + ' s)'); }
      else {
        viaTp++; log('il portale non ha portato: vado nel Nether con /execute');
        bot.chat('/execute in minecraft:the_nether run spreadplayers ' + (giro * 50) + ' 0 0 10 under 120 false @s');
        await waitDim(true, 20000);
      }
      await sleep(4000);
      // 3. chest nel Nether
      await openChestHere(-2);
      // 4. ritorno: esco dal portale e ci rientro
      const t1 = Date.now();
      await walk('back', 900);
      await sleep(400);
      walk('forward', 1500);
      if (await waitDim(false, 20000)) { viaPortal++; log('USCITO nell\'Overworld dal portale (' + ((Date.now() - t1) / 1000).toFixed(1) + ' s)'); }
      else {
        viaTp++; log('ritorno dal portale non riuscito: torno con /execute');
        bot.chat('/execute in minecraft:overworld run spreadplayers ' + (giro * 400) + ' 0 0 10 false @s');
        await waitDim(false, 20000);
      }
      await sleep(3000);
    } catch (e) { log('errore nel giro ' + giro + ': ' + e.message); await sleep(2000); }
  }
}

start();
if (process.env.NETHER === '1') bot.once('spawn', () => netherLoop());
