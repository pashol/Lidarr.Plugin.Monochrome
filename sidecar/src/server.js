import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { pathToFileURL } from 'node:url';
import { createCore } from './core.js';

const QUALITIES = ['lossless', 'high', 'low'];

export function sanitizeError(e) {
  return String(e?.message || e)
    .replace(/https?:\/\/[^\s"']*\?[^\s"']*/g, (u) => u.split('?')[0])
    .replace(/([?&]s=)[^&\s"']+/gi, '$1…')
    .slice(0, 500);
}

function parseReleaseId(body) {
  if (body.releaseId) return String(body.releaseId);
  if (body.ReleaseId) return String(body.ReleaseId);
  if (body.id) return String(body.id);
  if (body.url) {
    try {
      const u = new URL(body.url);
      const parts = u.pathname.split('/').filter(Boolean);
      const idx = parts.lastIndexOf('releases');
      if (idx >= 0 && parts[idx + 1]) return decodeURIComponent(parts[idx + 1]);
      return null;
    } catch { return null; }
  }
  return null;
}

export function createServer({ core, token = process.env.SIDECAR_TOKEN || null, dataDir = process.env.SIDECAR_DATA_DIR || null } = {}) {
  const jobs = new Map();
  const jobsFile = dataDir ? path.join(dataDir, 'jobs.json') : null;

  if (jobsFile && fs.existsSync(jobsFile)) {
    try {
      for (const job of JSON.parse(fs.readFileSync(jobsFile, 'utf8'))) {
        if (job.status === 'queued' || job.status === 'downloading') {
          job.status = 'failed';
          job.error = 'Sidecar restarted during download';
          job.outputPath = null;
        }
        jobs.set(job.id, job);
      }
    } catch { /* corrupt store: start fresh */ }
  }

  function persist() {
    if (!jobsFile) return;
    try {
      fs.mkdirSync(dataDir, { recursive: true });
      const tmp = `${jobsFile}.tmp`;
      fs.writeFileSync(tmp, JSON.stringify([...jobs.values()], null, 2));
      fs.renameSync(tmp, jobsFile);
    } catch { /* persistence is best-effort */ }
  }

  let running = false;
  async function pump() {
    if (running) return;
    running = true;
    try {
      for (;;) {
        const job = [...jobs.values()].find((j) => j.status === 'queued');
        if (!job) break;
        job.status = 'downloading';
        job.updatedAt = new Date().toISOString();
        persist();
        try {
          const result = await core.downloadRelease({
            releaseId: job.releaseId,
            quality: job.quality,
            jobId: job.id,
            onProgress: (done, total, bytes) => {
              job.progress = total > 0 ? Math.round((done / total) * 100) : 0;
              if (bytes) job.totalSize = bytes;
              job.updatedAt = new Date().toISOString();
            },
          });
          job.status = 'completed';
          job.progress = 100;
          job.outputPath = result.outputPath;
          job.totalSize = result.totalBytes ?? job.totalSize;
          if (result.title) job.title = result.title;
          if (result.artist) job.artist = result.artist;
        } catch (e) {
          job.status = 'failed';
          job.outputPath = null;
          job.error = sanitizeError(e);
        }
        job.updatedAt = new Date().toISOString();
        persist();
      }
    } finally {
      running = false;
    }
  }

  function send(res, status, body) {
    const payload = JSON.stringify(body);
    res.writeHead(status, { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(payload) });
    res.end(payload);
  }

  function readBody(req) {
    return new Promise((resolve, reject) => {
      const chunks = [];
      let size = 0;
      req.on('data', (c) => {
        size += c.length;
        if (size > 1_000_000) { reject(new Error('body too large')); req.destroy(); return; }
        chunks.push(c);
      });
      req.on('end', () => {
        try { resolve(chunks.length ? JSON.parse(Buffer.concat(chunks).toString()) : {}); }
        catch { reject(new Error('invalid JSON')); }
      });
      req.on('error', reject);
    });
  }

  const server = http.createServer(async (req, res) => {
    try {
      const url = new URL(req.url, 'http://localhost');
      const pathname = url.pathname;
      if (req.method === 'GET' && pathname === '/health') return send(res, 200, { status: 'ok' });

      if (pathname.startsWith('/api/') && token && req.headers.authorization !== `Bearer ${token}`) {
        return send(res, 401, { error: 'unauthorized' });
      }

      if (req.method === 'GET' && pathname === '/api/settings') {
        return send(res, 200, { downloadLocation: core.downloadDir });
      }

      if (req.method === 'POST' && pathname === '/api/jobs') {
        const body = await readBody(req).catch(() => null);
        if (!body) return send(res, 400, { error: 'invalid JSON body' });
        const releaseId = parseReleaseId(body);
        if (!releaseId) return send(res, 400, { error: 'releaseId (or url) required' });
        const quality = QUALITIES.includes(body.quality || body.Quality) ? (body.quality || body.Quality) : 'lossless';
        const existing = [...jobs.values()].find((j) =>
          j.releaseId === releaseId && j.quality === quality && (j.status === 'queued' || j.status === 'downloading'));
        if (existing) return send(res, 200, existing);
        const now = new Date().toISOString();
        const job = {
          id: crypto.randomUUID(),
          releaseId,
          quality,
          title: releaseId,
          artist: null,
          status: 'queued',
          progress: 0,
          totalSize: 0,
          remainingSize: 0,
          outputPath: null,
          error: null,
          createdAt: now,
          updatedAt: now,
        };
        jobs.set(job.id, job);
        persist();
        setImmediate(pump);
        return send(res, 201, job);
      }

      if (req.method === 'GET' && pathname === '/api/jobs') {
        const list = [...jobs.values()].sort((a, b) => a.createdAt.localeCompare(b.createdAt));
        return send(res, 200, { jobs: list });
      }

      const jobMatch = pathname.match(/^\/api\/jobs\/([^/]+)$/);
      if (jobMatch) {
        const id = decodeURIComponent(jobMatch[1]);
        const job = jobs.get(id);
        if (!job) return send(res, 404, { error: 'job not found' });
        if (req.method === 'GET') return send(res, 200, job);
        if (req.method === 'DELETE') {
          if (job.status === 'downloading') return send(res, 409, { error: 'job is downloading' });
          jobs.delete(id);
          persist();
          return send(res, 200, { removed: id });
        }
      }

      return send(res, 404, { error: 'not found' });
    } catch (e) {
      return send(res, 500, { error: sanitizeError(e) });
    }
  });

  return server;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const port = Number(process.env.PORT || 7331);
  const core = createCore();
  const server = createServer({ core });
  server.listen(port, '0.0.0.0', () => console.error(`[monochrome-sidecar] listening on ${port}`));
}
