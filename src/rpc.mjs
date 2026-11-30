import net from 'node:net';
import { EventEmitter } from 'node:events';
import { randomUUID } from 'node:crypto';

export function encodeFrame(opcode, data) {
  const body = Buffer.from(JSON.stringify(data));
  const header = Buffer.alloc(8);
  header.writeUInt32LE(opcode, 0);
  header.writeUInt32LE(body.length, 4);
  return Buffer.concat([header, body]);
}

export class FrameDecoder {
  buffer = Buffer.alloc(0);
  push(chunk) {
    this.buffer = Buffer.concat([this.buffer, chunk]);
    const messages = [];
    while (this.buffer.length >= 8) {
      const length = this.buffer.readUInt32LE(4);
      if (length > 1024 * 1024) throw new Error('Discord IPC frame too large');
      if (this.buffer.length < length + 8) break;
      messages.push({ opcode: this.buffer.readUInt32LE(0), data: JSON.parse(this.buffer.subarray(8, length + 8).toString('utf8')) });
      this.buffer = this.buffer.subarray(length + 8);
    }
    return messages;
  }
}

export class DiscordRpc extends EventEmitter {
  pending = new Map();
  ready = false;

  async connect(clientId) {
    this.close();
    for (let index = 0; index < 10; index++) {
      let socket;
      try {
        socket = await new Promise((resolve, reject) => {
          const candidate = net.createConnection(`\\\\?\\pipe\\discord-ipc-${index}`);
          const timer = setTimeout(() => { candidate.destroy(); reject(new Error('Discord pipe timeout')); }, 700);
          candidate.once('connect', () => { clearTimeout(timer); resolve(candidate); });
          candidate.once('error', error => { clearTimeout(timer); reject(error); });
        });
      } catch { continue; }
      this.socket = socket;
      const decoder = new FrameDecoder();
      socket.on('data', chunk => {
        try {
          for (const { opcode, data } of decoder.push(chunk)) {
            if (opcode === 3) { socket.write(encodeFrame(4, data)); continue; }
            if (opcode === 2) { this.emit('rpcError', new Error(data.message || 'Discord closed IPC')); socket.destroy(); continue; }
            if (data.evt === 'READY') { this.ready = true; this.emit('ready'); }
            const pending = this.pending.get(data.nonce);
            if (pending) {
              this.pending.delete(data.nonce);
              clearTimeout(pending.timer);
              if (data.evt === 'ERROR') pending.reject(new Error(data.data?.message || 'Discord rejected activity'));
              else pending.resolve(data);
            }
          }
        } catch (error) { this.emit('rpcError', error); socket.destroy(); }
      });
      socket.on('error', error => this.emit('rpcError', error));
      socket.on('close', () => {
        if (this.socket !== socket) return;
        this.ready = false;
        for (const { reject, timer } of this.pending.values()) { clearTimeout(timer); reject(new Error('Discord disconnected')); }
        this.pending.clear();
        this.emit('disconnected');
      });
      try {
        await new Promise((resolve, reject) => {
          const cleanup = () => { clearTimeout(timer); this.off('ready', onReady); this.off('rpcError', onError); this.off('disconnected', onClose); };
          const onReady = () => { cleanup(); resolve(); };
          const onError = error => { cleanup(); reject(error); };
          const onClose = () => onError(new Error('Discord disconnected during handshake'));
          const timer = setTimeout(() => onError(new Error('Discord handshake timeout')), 5000);
          this.once('ready', onReady); this.once('rpcError', onError); this.once('disconnected', onClose);
          socket.write(encodeFrame(0, { v: 1, client_id: clientId }));
        });
        return;
      } catch (error) { this.close(); throw error; }
    }
    throw new Error('Discord desktop is not running');
  }

  setActivity(activity) {
    if (!this.ready) return Promise.reject(new Error('Discord is disconnected'));
    const nonce = randomUUID();
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => { this.pending.delete(nonce); reject(new Error('Discord activity response timeout')); }, 5000);
      this.pending.set(nonce, { resolve, reject, timer });
      this.socket.write(encodeFrame(1, { cmd: 'SET_ACTIVITY', args: { pid: process.pid, activity }, nonce }));
    });
  }

  close() {
    this.ready = false;
    for (const { reject, timer } of this.pending.values()) { clearTimeout(timer); reject(new Error('Discord IPC closed')); }
    this.pending.clear();
    this.socket?.destroy();
    this.socket = null;
  }
}
