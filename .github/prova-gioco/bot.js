// Giocatore automatico: entra nel server, cammina e corre in direzioni diverse (genera mondo nuovo) per N minuti.
const mineflayer = require('mineflayer');
const minutes = parseFloat(process.env.MINUTI || '10');
const version = process.env.VERSIONE || false;
const end = Date.now() + minutes * 60000;
let bot = null, disconnects = 0, deaths = 0, joins = 0;
const t0 = Date.now();
function log(s) { console.log('[' + ((Date.now() - t0) / 1000).toFixed(0).padStart(4) + ' s] ' + s); }

function start() {
  bot = mineflayer.createBot({ host: '127.0.0.1', port: 25565, username: 'ProvaBot', version, auth: 'offline' });
  bot.once('spawn', () => {
    joins++;
    log('entrato nel mondo (ingresso n. ' + joins + ')');
    bot.setControlState('forward', true);
    bot.setControlState('sprint', true);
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

setInterval(() => {
  if (!bot || !bot.entity) return;
  bot.look(Math.random() * Math.PI * 2, 0, true).catch(() => {});
}, 15000);
setInterval(() => {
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
  log('posizione ' + p.x.toFixed(0) + ' ' + p.y.toFixed(0) + ' ' + p.z.toFixed(0) +
      '  vita ' + bot.health.toFixed(0) + '  fame ' + bot.food + '  ping ' + (bot.player ? bot.player.ping : '?') + ' ms' + (hop ? '  salti ' + hop : ''));
}, 30000);

setTimeout(() => {
  log('FINE: ' + minutes + ' minuti di gioco. Ingressi ' + joins + ', disconnessioni ' + disconnects + ', morti ' + deaths);
  try { bot.quit(); } catch (e) {}
  setTimeout(() => process.exit(disconnects > 0 || joins === 0 ? 1 : 0), 2000);
}, minutes * 60000);

start();
