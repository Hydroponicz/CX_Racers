// Stores each streamer's bot link (their Kick user tokens), encrypted at rest.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';

export class LinkStore {
  /**
   * @param {object} opts
   * @param {string} opts.secret     encryption secret (the Kick client secret, so no extra config)
   * @param {string} [opts.dataDir]  where to keep the file; without one, links live in memory only
   */
  constructor({ secret, dataDir, log = console.log }) {
    this.key = crypto.hkdfSync('sha256', secret, 'cx-racers-kick-relay', 'bot-link-store', 32);
    this.file = dataDir ? path.join(dataDir, 'bot-links.enc') : null;
    this.log = log;
    /** @type {Map<number, {name:string, keyHash:string, accessToken:string, refreshToken:string, expiresAt:number}>} */
    this.links = new Map();
    this.load();
  }

  load() {
    if (!this.file) {
      this.log('DATA_DIR not set: bot links are kept in memory and lost on restart.');
      return;
    }
    try {
      const blob = fs.readFileSync(this.file);
      const iv = blob.subarray(0, 12), tag = blob.subarray(12, 28), data = blob.subarray(28);
      const decipher = crypto.createDecipheriv('aes-256-gcm', Buffer.from(this.key), iv);
      decipher.setAuthTag(tag);
      const json = JSON.parse(Buffer.concat([decipher.update(data), decipher.final()]).toString('utf8'));
      for (const [id, link] of json) this.links.set(Number(id), link);
      this.log(`Loaded ${this.links.size} bot link(s)`);
    } catch (e) {
      if (e.code !== 'ENOENT') this.log(`Could not read bot links (${e.message}); streamers will need to reconnect the bot.`);
    }
  }

  save() {
    if (!this.file) return;
    const iv = crypto.randomBytes(12);
    const cipher = crypto.createCipheriv('aes-256-gcm', Buffer.from(this.key), iv);
    const data = Buffer.concat([cipher.update(JSON.stringify([...this.links]), 'utf8'), cipher.final()]);
    const tmp = this.file + '.tmp';
    fs.mkdirSync(path.dirname(this.file), { recursive: true });
    fs.writeFileSync(tmp, Buffer.concat([iv, cipher.getAuthTag(), data]), { mode: 0o600 });
    fs.renameSync(tmp, this.file);
  }

  get(broadcasterId) { return this.links.get(broadcasterId) ?? null; }

  set(broadcasterId, link) { this.links.set(broadcasterId, link); this.save(); }

  delete(broadcasterId) {
    const had = this.links.delete(broadcasterId);
    if (had) this.save();
    return had;
  }
}

export const hashKey = (key) => crypto.createHash('sha256').update(String(key)).digest('hex');

export function keyMatches(key, keyHash) {
  if (typeof key !== 'string' || key.length < 32 || key.length > 128 || !keyHash) return false;
  const a = Buffer.from(hashKey(key), 'hex'), b = Buffer.from(keyHash, 'hex');
  return a.length === b.length && crypto.timingSafeEqual(a, b);
}
