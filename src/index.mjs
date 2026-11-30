import { spawn } from 'node:child_process';
import { readFile } from 'node:fs/promises';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { gunzipSync } from 'node:zlib';
import net from 'node:net';
import { createHash } from 'node:crypto';
import { homedir } from 'node:os';
import { parsePlayer, PlaybackTracker, buildActivity } from './player.mjs';
import { resolveTrack } from './metadata.mjs';
import { isQishuiMedia, resolveMediaTrack } from './media.mjs';
import { DiscordRpc } from './rpc.mjs';

if (process.platform !== 'win32') throw new Error('This player reader requires Windows.');
const root = fileURLToPath(new URL('../', import.meta.url));
const config = JSON.parse(await readFile(path.join(root, 'config.json'), 'utf8'));
if (!/^\d{17,22}$/.test(config.clientId)) throw new Error('Set clientId in config.json to your Discord Application ID.');
if (![0, 2].includes(config.activityType)) throw new Error('activityType must be 2 (Listening) or 0 (Playing).');
if (!Number.isFinite(config.pauseGraceSeconds) || config.pauseGraceSeconds < 3 || config.pauseGraceSeconds > 30) throw new Error('pauseGraceSeconds must be between 3 and 30.');
const pollIntervalMs = config.pollIntervalMs ?? 200;
if (!Number.isInteger(pollIntervalMs) || pollIntervalMs < 100 || pollIntervalMs > 2000) throw new Error('pollIntervalMs must be between 100 and 2000.');
const diagnose = process.argv.includes('--diagnose');
const once = process.argv.includes('--once');
const userKey = createHash('sha256').update(homedir()).digest('hex').slice(0, 16);
const instancePipe = `\\\\.\\pipe\\qishui-discord-${userKey}`;
if (process.argv.includes('--stop')) {
  await new Promise(resolve => {
    const socket = net.createConnection(instancePipe);
    socket.on('connect', () => socket.end('stop'));
    socket.on('error', () => { console.log('Qishui Discord activity is not running.'); resolve(); });
    socket.on('close', resolve);
  });
  process.exit(0);
}
let instance;
if (!diagnose) {
  instance = net.createServer(socket => {
    let command = '';
    socket.setTimeout(2000, () => socket.destroy());
    socket.on('error', () => {});
    socket.on('data', chunk => {
      command += chunk.toString();
      if (command.length > 16) socket.destroy();
    });
    socket.on('end', () => { if (command === 'stop') stop(); });
  });
  try {
    await new Promise((resolve, reject) => {
      instance.once('error', reject);
      instance.listen(instancePipe, resolve);
    });
  } catch (error) {
    if (error.code === 'EADDRINUSE') { console.log('Qishui Discord activity is already running.'); process.exit(0); }
    throw error;
  }
}
const rpc = new DiscordRpc();
const tracker = new PlaybackTracker(config.pauseGraceSeconds);
let stopping = false, connecting = false, nextConnect = 0, lastSent = '', sentAt = 0;
let lastMessage = '', lastSnapshotAt = Date.now();
let lastConfirmedActivity = '';

function log(message) {
  if (message !== lastMessage) { console.log(`[${new Date().toLocaleTimeString()}] ${message}`); lastMessage = message; }
}
rpc.on('rpcError', error => log(`Discord: ${error.message}`));
rpc.on('disconnected', () => { lastSent = ''; log('Discord disconnected; retrying.'); });

async function readTrack(liveTrack, audio, media) {
  try {
    const file = path.join(process.env.APPDATA, 'SodaMusic', 'LunaStorage', 'QueueCache');
    const raw = await readFile(file);
    if (raw.subarray(0, 4).toString() !== 'LUNA') return isQishuiMedia(media) ? resolveMediaTrack(media, {}) : liveTrack;
    const cache = JSON.parse(gunzipSync(raw.subarray(4), { maxOutputLength: 16 * 1024 * 1024 }));
    return isQishuiMedia(media) ? resolveMediaTrack(media, cache) : resolveTrack(liveTrack, cache, audio);
  } catch { /* Accessibility remains available if the queue file is being replaced. */ }
  return isQishuiMedia(media) ? resolveMediaTrack(media, {}) : liveTrack;
}

async function publish(track) {
  if (diagnose || stopping) return;
  if (!rpc.ready) {
    if (connecting || Date.now() < nextConnect) return;
    connecting = true;
    try { await rpc.connect(config.clientId); lastSent = ''; log('Discord connected.'); }
    catch (error) { log(error.message); nextConnect = Date.now() + 10000; return; }
    finally { connecting = false; }
  }
  const activity = buildActivity(track, config.activityType);
  // Ignore one-second timestamp rounding; send a seek or track change promptly.
  const key = JSON.stringify(activity ? { ...activity, timestamps: activity.timestamps ? { end: Math.round(activity.timestamps.end / 5) * 5 } : undefined } : null);
  if (key === lastSent && Date.now() - sentAt < 15000) return;
  try {
    const response = await rpc.setActivity(activity);
    const confirmed = response.data;
    const confirmationKey = JSON.stringify(confirmed ? { name: confirmed.name, title: confirmed.details, image: confirmed.assets?.large_image } : null);
    if (confirmationKey !== lastConfirmedActivity) {
      lastConfirmedActivity = confirmationKey;
      if (confirmed) log(`Discord confirmed: ${confirmed.name} / ${confirmed.details} / cover=${confirmed.assets?.large_image ? 'yes' : 'no'} / progress=${confirmed.timestamps?.start && confirmed.timestamps?.end ? 'yes' : 'no'}`);
      else log('Discord activity cleared.');
    }
    lastSent = key; sentAt = Date.now();
  } catch (error) { log(`Discord: ${error.message}`); rpc.close(); nextConnect = Date.now() + 10000; }
}

const reader = spawn('powershell.exe', ['-NoLogo', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', path.join(root, 'scripts/read-player.ps1'), '-PollIntervalMs', String(pollIntervalMs), ...(once ? ['-Once'] : [])], { windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
reader.stderr.on('data', data => process.stderr.write(data));
reader.on('error', error => { console.error(error.message); process.exitCode = 1; });
const lines = createInterface({ input: reader.stdout });
let queue = Promise.resolve();
lines.on('line', line => {
  lastSnapshotAt = Date.now();
  queue = queue.then(async () => {
    const snapshot = JSON.parse(line);
    if (snapshot.error) log(`Player reader: ${snapshot.error}`);
    const parsed = parsePlayer(snapshot);
    const track = tracker.update(await readTrack(parsed, snapshot.audio, snapshot.media), Date.now(), snapshot.audio, snapshot.media);
    if (diagnose) console.log(JSON.stringify({ track, media: snapshot.media, audio: snapshot.audio, accessibleNodes: snapshot.nodes?.length ?? 0 }));
    else if (!track) log('Waiting for Qishui playback. If no track appears, launch via start.cmd.');
    else log(`${track.playing ? 'Playing' : 'Paused / waiting'}: ${track.title} — ${track.artist}`);
    await publish(track);
  }).catch(error => log(`Player: ${error.message}`));
});
const watchdog = setInterval(() => {
  if (Date.now() - lastSnapshotAt > 10000) {
    queue = queue.then(() => publish(null));
    log('Player reader stopped responding; clearing activity.');
  }
}, 5000);

async function stop(code = 0) {
  if (stopping) return;
  stopping = true; clearInterval(watchdog); reader.kill();
  try { if (rpc.ready) await rpc.setActivity(null); } catch { /* Socket teardown clears presence too. */ }
  rpc.close(); instance?.close(); process.exitCode = code;
}
reader.on('exit', code => {
  queue.finally(() => { if (!stopping) stop(code || 0); });
});
process.on('SIGINT', () => stop());
process.on('SIGTERM', () => stop());
console.log(diagnose ? 'Read-only Qishui playback diagnostics.' : 'Qishui Music → Discord now playing. Ctrl+C to stop.');
