import fs from 'node:fs';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';
import os from 'node:os';
import path from 'node:path';
import crypto from 'node:crypto';
import { Transform } from 'node:stream';
import { pipeline } from 'node:stream/promises';

const run = promisify(execFile);

async function probeAudio(file) {
  const { stdout } = await run('ffprobe', ['-v', 'error', '-select_streams', 'a:0',
    '-show_entries', 'stream=codec_name,bit_rate', '-of', 'json', file]);
  return JSON.parse(stdout).streams[0];
}

function requireMp3(audio) {
  if (audio?.codec_name !== 'mp3' || Number(audio.bit_rate) !== 320000)
    throw new Error(`Expected MP3 320, received ${audio?.codec_name || 'unknown'} (${audio?.bit_rate || '?'} bit/s)`);
}

async function tagReleaseTrack(file, tags, quality) {
  const ext = path.extname(file);
  let convert = false;
  let targetExt = ext;
  if (quality === 'lossless' || quality === 'high') {
    const audio = await probeAudio(file);
    if (quality === 'lossless' && (ext !== '.flac' || audio?.codec_name !== 'flac'))
      throw new Error(`Expected FLAC, received ${audio?.codec_name || 'unknown'} (${ext})`);
    if (quality === 'high') {
      convert = audio?.codec_name === 'flac';
      targetExt = convert ? '.mp3' : { aac: '.m4a', opus: '.opus', vorbis: '.ogg', mp3: '.mp3' }[audio?.codec_name];
      if (!targetExt) throw new Error(`Unsupported audio codec: ${audio?.codec_name || 'unknown'}`);
    }
  }
  if (!['.mp3', '.flac', '.m4a', '.opus', '.ogg'].includes(targetExt)) return file;
  const output = targetExt === ext ? file : file.slice(0, file.length - ext.length) + targetExt;
  const temp = path.join(path.dirname(file), `.tagged${path.extname(output)}`);
  const metadata = Object.entries(tags).filter(([, value]) => value)
    .flatMap(([key, value]) => ['-metadata', `${key}=${value}`]);
  const codec = convert
    ? ['-map', '0:a:0', '-map', '0:v?', '-c:v', 'copy', '-c:a', 'libmp3lame', '-b:a', '320k', '-ar', '44100', '-ac', '2']
    : ['-map', '0', '-c', 'copy'];
  await run('ffmpeg', ['-nostdin', '-v', 'error', '-xerror', '-i', file, ...codec, ...metadata, temp]);
  if (convert) requireMp3(await probeAudio(temp));
  await fs.promises.rename(temp, output);
  if (output !== file) await fs.promises.unlink(file);
  return output;
}

export const DEFAULT_API = 'https://conductor.monochrome.st';
export const DEFAULT_WEB = 'https://monochrome.st';
export const SITEKEY = '0x4AAAAAAGmew3RJQYpSCpQZ';
export const UA = 'Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/158.0.0.0 Safari/537.36';

export const str = (v) => (typeof v === 'string' && v.trim() ? v.trim() : null);
export const slimTrack = (t) => ({
  trackId: t.trackId || t.id || null,
  title: t.title ?? null,
  artists: (t.artists || []).map((a) => a.name || a.displayName).filter(Boolean).length
    ? (t.artists || []).map((a) => a.name || a.displayName).filter(Boolean)
    : (t.artistNames || []),
  isrc: t.isrc || null,
  durationMs: t.duration ?? null,
  albumTitle: t.albumTitle || t.releaseTitle || null,
  releaseId: t.releaseId || null,
  playable: t.playable !== false,
});
export const sanitize = (s) => String(s ?? '').replace(/[\\/:*?"<>|\u0000-\u001f]/g, '').replace(/\s+/g, ' ').trim().slice(0, 180);
export function expandHome(p) {
  if (!p) return p;
  return p.startsWith('~/') ? path.join(os.homedir(), p.slice(2)) : p;
}
export function systemChromePath() {
  const candidates = [
    process.env.CHROME_PATH,
    '/usr/bin/google-chrome',
    '/usr/bin/google-chrome-stable',
    '/usr/bin/chromium',
    '/usr/bin/chromium-browser',
  ].filter(Boolean);
  const found = candidates.find((c) => fs.existsSync(c));
  if (!found) throw new Error('No Chrome binary found. Set CHROME_PATH to a Chrome/Chromium executable.');
  return found;
}
const norm = (s) => String(s || '').toLowerCase().replace(/\s+/g, ' ').trim();

export function createCore(deps = {}) {
  const apiBase = (deps.apiBase || process.env.MONOCHROME_API_BASE || DEFAULT_API).replace(/\/+$/, '');
  const webBase = (deps.webBase || DEFAULT_WEB).replace(/\/+$/, '');
  const fetchImpl = deps.fetchImpl || ((...a) => fetch(...a));
  const sleep = deps.sleep || ((ms) => new Promise((r) => setTimeout(r, ms)));
  const log = deps.logger || ((...a) => console.error('[monochrome]', ...a));
  const chromePathFn = deps.chromePath || systemChromePath;
  const downloadDir = expandHome(deps.downloadDir || process.env.MONOCHROME_DOWNLOAD_DIR || path.join(os.homedir(), 'Music', 'Monochrome'));

  let sessionCache = null;
  let sessionPromise = null;

  async function fetchJson(url, opts = {}) {
    const res = await fetchImpl(url, { headers: { Accept: 'application/json', ...(opts.headers || {}) }, ...opts });
    const text = await res.text();
    let body = null;
    try { body = JSON.parse(text); } catch { /* keep null */ }
    return { res, body, text };
  }

  // ---------- catalog ----------
  async function catalogSearch(kind, query, limit = 25) {
    const lim = Math.max(1, Math.min(Number(limit) || 25, 50));
    const url = `${apiBase}/catalog/search/${kind}?q=${encodeURIComponent(query)}&limit=${lim}`;
    const { res, body } = await fetchJson(url);
    if (!res.ok) throw new Error(`Catalog search failed: HTTP ${res.status}`);
    return body;
  }

  async function searchTracks(query, limit = 25) {
    const body = await catalogSearch('tracks', query, limit);
    const seen = new Set();
    const out = [];
    for (const t of [...(body.tracks || []), ...(body.topResults || [])]) {
      const id = t.trackId || t.id;
      if (!id || seen.has(id)) continue;
      seen.add(id);
      out.push(slimTrack(t));
    }
    return out;
  }

  async function getTrackDetail(trackId) {
    const { res, body } = await fetchJson(`${apiBase}/catalog/tracks/${encodeURIComponent(trackId)}`);
    if (res.status === 404) throw new Error(`Track not found: ${trackId}`);
    if (!res.ok) throw new Error(`Track detail failed: HTTP ${res.status}`);
    return slimTrack(body);
  }

  async function getReleaseDetail(releaseId) {
    const { res, body } = await fetchJson(`${apiBase}/catalog/releases/${encodeURIComponent(releaseId)}`);
    if (res.status === 404) throw new Error(`Release not found: ${releaseId}`);
    if (!res.ok) throw new Error(`Release detail failed: HTTP ${res.status}`);
    return body;
  }

  async function resolveTrack(args) {
    const trackId = str(args.trackId);
    if (trackId) return getTrackDetail(trackId);
    const isrc = str(args.isrc)?.toUpperCase();
    const artist = str(args.artist);
    const title = str(args.title);
    if (!isrc && !title) throw new Error('Provide trackId, or isrc, or title (with artist).');
    const queries = [];
    if (artist && title) queries.push(`${artist} ${title}`);
    if (title) queries.push(title);
    if (isrc) queries.push(isrc);
    const seen = new Map();
    for (const q of [...new Set(queries)]) {
      for (const t of await searchTracks(q, 50)) if (!seen.has(t.trackId)) seen.set(t.trackId, t);
    }
    const all = [...seen.values()].filter((t) => t.playable);
    if (isrc) {
      const hit = all.find((t) => (t.isrc || '').toUpperCase() === isrc);
      if (hit) return hit;
      throw new Error(`No playable track with ISRC ${isrc} found in catalog.`);
    }
    let cands = title ? all.filter((t) => norm(t.title) === norm(title)) : all;
    if (artist) {
      const byArtist = cands.filter((t) => t.artists.some((a) => norm(a) === norm(artist)));
      if (byArtist.length) cands = byArtist;
    }
    if (cands.length === 1) return cands[0];
    if (!cands.length) throw new Error(`No playable track found for ${artist || ''} ${title || ''}`.trim());
    throw new Error('Ambiguous match, provide trackId or isrc. Candidates: ' + cands.map((t) => `${t.trackId} (${t.artists.join(', ')} - ${t.title})`).join('; '));
  }

  // ---------- browser session (Turnstile via local Chrome) ----------
  async function getSessionToken() {
    const puppeteer = deps.puppeteer || (await import('puppeteer-core')).default;
    const browser = await puppeteer.launch({
      executablePath: chromePathFn(),
      headless: true,
      ignoreDefaultArgs: ['--enable-automation'],
      args: ['--no-sandbox', '--disable-dev-shm-usage', '--disable-blink-features=AutomationControlled', '--window-size=1280,900', '--lang=en-US'],
    });
    try {
      const page = await browser.newPage();
      await page.setUserAgent(UA);
      return await acquireTurnstileToken(page);
    } finally {
      await browser.close();
    }
  }

  async function acquireTurnstileToken(page) {
    await page.goto(webBase + '/', { waitUntil: 'domcontentloaded', timeout: 60000 });
    await page.evaluate(async (sitekey) => {
      await new Promise((resolve, reject) => {
        const sc = document.createElement('script');
        sc.src = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit';
        sc.onload = () => resolve();
        sc.onerror = () => reject(new Error('Turnstile script failed to load'));
        document.head.appendChild(sc);
      });
      const old = document.getElementById('mc-mcp-widget');
      if (old) old.remove();
      const el = document.createElement('div');
      el.id = 'mc-mcp-widget';
      el.style.cssText = 'position:fixed;left:16px;bottom:16px;width:320px;height:80px;z-index:2147483647;background:#fff;border:1px solid #000';
      document.body.appendChild(el);
      window.__mcToken = null;
      window.__mcErr = null;
      window.turnstile.render(el, {
        sitekey,
        callback: (t) => { window.__mcToken = t; },
        'error-callback': (e) => { window.__mcErr = 'error:' + e; },
        'expired-callback': () => { window.__mcErr = 'expired'; },
      });
    }, SITEKEY);

    for (let i = 0; i < 28; i++) {
      await sleep(2500);
      const st = await page.evaluate(() => ({ token: window.__mcToken, err: window.__mcErr })).catch(() => ({}));
      if (st.token) return st.token;
      if (st.err) log('turnstile widget:', st.err);
      if (i % 2 === 1 && i <= 11) {
        const el = await page.$('#mc-mcp-widget');
        const box = el ? await el.boundingBox() : null;
        if (box) await page.mouse.click(box.x + 28, box.y + box.height / 2);
      }
    }
    const shot = path.join(os.tmpdir(), 'monochrome-turnstile-failed.png');
    await page.screenshot({ path: shot }).catch(() => {});
    throw new Error(`Turnstile did not issue a token within 70s (headless Chrome). Screenshot: ${shot}`);
  }

  async function createSession() {
    const token = await getSessionToken();
    const res = await fetchImpl(`${apiBase}/session`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ token }),
    });
    const body = await res.text();
    if (!res.ok) throw new Error(`Session creation failed: HTTP ${res.status} ${body.slice(0, 200)}`);
    const { session, expires } = JSON.parse(body);
    if (!session) throw new Error('Session response missing session token.');
    sessionCache = { session, expires: Number(expires) || 0 };
    log('session created, expires at', new Date(sessionCache.expires * 1000).toISOString());
    return sessionCache;
  }

  async function ensureSession(force = false) {
    const now = Math.floor(Date.now() / 1000);
    if (!force && sessionCache && sessionCache.expires - now > 300) return sessionCache.session;
    if (!sessionPromise) {
      sessionPromise = createSession().finally(() => { sessionPromise = null; });
    }
    const created = await sessionPromise;
    return created.session;
  }

  async function getSession(force = false) {
    if (deps.sessionProvider) return deps.sessionProvider.getSession(force);
    return ensureSession(force);
  }

  async function sessionStatus(create = false) {
    if (create === true) await getSession(true);
    const now = Math.floor(Date.now() / 1000);
    return {
      hasSession: !!sessionCache || !!deps.sessionProvider,
      expiresAt: sessionCache ? new Date(sessionCache.expires * 1000).toISOString() : null,
      validSecondsRemaining: sessionCache ? Math.max(0, sessionCache.expires - now) : 0,
      chrome: chromePathFn(),
    };
  }

  // ---------- play resolver + download ----------
  async function resolvePlayUrl(trackId, quality, session) {
    const url = `${apiBase}/v2/play/${encodeURIComponent(trackId)}?q=${encodeURIComponent(quality)}&s=${encodeURIComponent(session)}`;
    for (let attempt = 0; attempt <= 6; attempt++) {
      const res = await fetchImpl(url, { headers: { Accept: 'application/json' } });
      if (res.status === 429 && attempt < 6) {
        const wait = Math.min(Number(res.headers.get('retry-after')) || 5, 60) * 1000;
        log(`play resolver 429, waiting ${wait / 1000}s`);
        await sleep(wait);
        continue;
      }
      const text = await res.text();
      return { res, text };
    }
    throw new Error('Play resolver rate limited.');
  }

  async function downloadTrackToFile(track, quality, destDir, baseName, probeBeforePublish = false) {
    let session = await getSession(false);
    let { res, text } = await resolvePlayUrl(track.trackId, quality, session);
    if (res.status === 401) {
      log('play resolver 401, recreating session');
      sessionCache = null;
      session = await getSession(true);
      ({ res, text } = await resolvePlayUrl(track.trackId, quality, session));
    }
    if (!res.ok) throw new Error(`Play resolver failed: HTTP ${res.status} ${text.slice(0, 200)}`);
    const play = JSON.parse(text);
    if (!play.url) throw new Error('Play resolver response missing audio url.');
    const audioUrl = new URL(play.url);
    if (audioUrl.hostname === new URL(apiBase).hostname && !audioUrl.searchParams.has('s')) audioUrl.searchParams.set('s', session);

    const ext = /^[a-z0-9]{2,5}$/i.test(play.format || '') ? play.format.toLowerCase() : 'flac';
    const filePath = path.join(destDir, `${baseName}.${ext}`);

    let dl;
    for (let attempt = 0; ; attempt++) {
      dl = await fetchImpl(audioUrl, { headers: { Accept: '*/*' } });
      if (dl.ok) break;
      await dl.body?.cancel();
      if (dl.status !== 502 || attempt >= 2) throw new Error(`Audio download failed: HTTP ${dl.status}`);
      await sleep(1000 * (attempt + 1));
    }
    const hash = crypto.createHash('sha256');
    let bytes = 0;
    const tap = new Transform({
      transform(chunk, _enc, cb) { hash.update(chunk); bytes += chunk.length; cb(null, chunk); },
    });
    await pipeline(dl.body, tap, fs.createWriteStream(filePath));
    const head = Buffer.alloc(4);
    const fd = fs.openSync(filePath, 'r');
    fs.readSync(fd, head, 0, 4, 0);
    fs.closeSync(fd);
    const magic = head.toString('latin1');
    if (!probeBeforePublish && ext === 'flac' && magic !== 'fLaC') throw new Error(`Invalid FLAC magic in downloaded file: ${baseName}.${ext}`);
    return {
      path: filePath,
      sizeBytes: bytes,
      sha256: hash.digest('hex'),
      magic: ext === 'flac' ? magic : undefined,
      quality: play.quality || quality,
      format: play.format || ext,
      source: play.source || null,
      track,
    };
  }

  async function downloadTrack(args) {
    const track = await resolveTrack(args);
    const quality = ['lossless', 'high', 'low'].includes(args.quality) ? args.quality : 'high';
    const outputDir = expandHome(str(args.outputDir) || downloadDir);
    await fs.promises.mkdir(outputDir, { recursive: true });
    const artistPart = track.artists?.[0] || 'Unknown Artist';
    let base = `${sanitize(artistPart)} - ${sanitize(track.title || track.trackId)}`;
    let filePath = path.join(outputDir, `${base}.flac`);
    for (let n = 1; fs.existsSync(filePath); n++) filePath = path.join(outputDir, `${base} (${n}).flac`);
    // baseName without extension, collision-resolved against current extension guess
    const stem = filePath.slice(0, -'.flac'.length);
    const result = await downloadTrackToFile(track, quality, outputDir, path.basename(stem));
    return { ...result, path: result.path };
  }

  async function downloadRelease({ releaseId, quality = 'lossless', jobId = null, onProgress = null }) {
    const detail = await getReleaseDetail(releaseId);
    const rawTracks = detail.tracks || [];
    if (!rawTracks.length) throw new Error(`Release ${releaseId} has no tracks`);
    const artistName = detail.artists?.[0]?.name || detail.artistNames?.[0] || 'Unknown Artist';
    const albumTitle = detail.title || releaseId;
    const year = String(detail.releaseDate ?? detail.year ?? '').match(/^\d{4}(?=-|$)/)?.[0];
    const staging = path.join(downloadDir, '.incomplete', sanitize(jobId || releaseId) || 'job');
    await fs.promises.mkdir(staging, { recursive: true });
    const discOf = (raw, i) => Number(raw.discNumber ?? raw.disc ?? 1) || 1;
    const maxDisc = Math.max(...rawTracks.map((raw, i) => discOf(raw, i)));
    const files = [];
    let totalBytes = 0;
    try {
      for (let i = 0; i < rawTracks.length; i++) {
        const raw = rawTracks[i];
        const trackId = raw.trackId || raw.id;
        if (!trackId) throw new Error(`Release track ${i + 1} has no trackId`);
        const slim = slimTrack({ ...raw, trackId, releaseId });
        const num = Number(raw.trackNumber ?? raw.trackNo ?? i + 1) || i + 1;
        const prefix = maxDisc > 1
          ? `${discOf(raw, i)}-${String(num).padStart(2, '0')}`
          : String(num).padStart(2, '0');
        const base = `${prefix} - ${sanitize(slim.title || trackId)}`;
        const result = await downloadTrackToFile(slim, quality, staging, base, quality === 'high');
        const tagged = await tagReleaseTrack(result.path, {
          album: albumTitle, album_artist: artistName, artist: slim.artists.join('; ') || artistName,
          title: slim.title || trackId, date: year, track: num, disc: discOf(raw, i), isrc: slim.isrc,
        }, quality);
        files.push(tagged);
        totalBytes += (await fs.promises.stat(tagged)).size;
        onProgress?.(i + 1, rawTracks.length, totalBytes);
      }
    } catch (e) {
      await fs.promises.rm(staging, { recursive: true, force: true }).catch(() => {});
      throw e;
    }
    const artist = sanitize(artistName);
    const artistDir = path.join(downloadDir, !artist || ['.', '..', '.incomplete'].includes(artist) ? 'Unknown Artist' : artist);
    const album = sanitize(albumTitle).replace(/^\.+$/, '') || 'Unknown Album';
    const target = path.join(artistDir, year ? `${album} (${year})` : album);
    await fs.promises.mkdir(artistDir, { recursive: true });
    if ((await fs.promises.lstat(artistDir)).isSymbolicLink()) throw new Error('Unsafe artist directory');
    let finalDir = target;
    for (let n = 1; fs.existsSync(finalDir); n++) finalDir = `${target} (${n})`;
    await fs.promises.rename(staging, finalDir);
    return {
      outputPath: finalDir,
      files: files.map((f) => path.join(finalDir, path.basename(f))),
      totalBytes,
      releaseId,
      title: albumTitle,
      artist: artistName,
    };
  }

  return {
    downloadDir,
    apiBase,
    searchTracks,
    getTrackDetail,
    getReleaseDetail,
    resolveTrack,
    ensureSession,
    sessionStatus,
    resolvePlayUrl,
    downloadTrack,
    downloadRelease,
  };
}
