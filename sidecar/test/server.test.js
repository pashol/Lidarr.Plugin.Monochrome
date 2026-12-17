import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from '../src/server.js';

function fakeCore(overrides = {}) {
  return {
    downloadDir: '/downloads/monochrome',
    async downloadRelease({ onProgress }) {
      onProgress?.(1, 2, 50);
      onProgress?.(2, 2, 100);
      return { outputPath: '/downloads/monochrome/Fred V - Misbehaviour', totalBytes: 100, files: ['a.flac', 'b.flac'] };
    },
    ...overrides,
  };
}

async function start(t, core, token = 'testtoken') {
  const server = createServer({ core, token, dataDir: null });
  await new Promise((r) => server.listen(0, '127.0.0.1', r));
  t.after(() => server.close());
  return `http://127.0.0.1:${server.address().port}`;
}

const auth = { Authorization: 'Bearer testtoken', 'Content-Type': 'application/json' };

test('health is open', async (t) => {
  const base = await start(t, fakeCore());
  const res = await fetch(`${base}/health`);
  assert.equal(res.status, 200);
  assert.equal((await res.json()).status, 'ok');
});

test('missing token is rejected and creates no job', async (t) => {
  const base = await start(t, fakeCore());
  const res = await fetch(`${base}/api/jobs`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ releaseId: 'r1', quality: 'lossless' }),
  });
  assert.equal(res.status, 401);
  const list = await (await fetch(`${base}/api/jobs`, { headers: auth })).json();
  assert.equal(list.jobs.length, 0);
});

test('job lifecycle queued -> completed with outputPath', async (t) => {
  const base = await start(t, fakeCore());
  const created = await (await fetch(`${base}/api/jobs`, {
    method: 'POST', headers: auth, body: JSON.stringify({ releaseId: 'r1', quality: 'lossless' }),
  })).json();
  assert.ok(created.id);
  let job;
  for (let i = 0; i < 50; i++) {
    job = await (await fetch(`${base}/api/jobs/${created.id}`, { headers: auth })).json();
    if (job.status === 'completed' || job.status === 'failed') break;
    await new Promise((r) => setTimeout(r, 10));
  }
  assert.equal(job.status, 'completed');
  assert.equal(job.progress, 100);
  assert.equal(job.outputPath, '/downloads/monochrome/Fred V - Misbehaviour');
  assert.equal(job.totalSize, 100);
});

test('failed download never reports an outputPath', async (t) => {
  const core = fakeCore({
    async downloadRelease() { throw new Error('play resolver failed: HTTP 500 https://x.example/a?s=SECRET'); },
  });
  const base = await start(t, core);
  const created = await (await fetch(`${base}/api/jobs`, {
    method: 'POST', headers: auth, body: JSON.stringify({ releaseId: 'r2' }),
  })).json();
  let job;
  for (let i = 0; i < 50; i++) {
    job = await (await fetch(`${base}/api/jobs/${created.id}`, { headers: auth })).json();
    if (job.status === 'failed') break;
    await new Promise((r) => setTimeout(r, 10));
  }
  assert.equal(job.status, 'failed');
  assert.equal(job.outputPath, null);
  assert.doesNotMatch(job.error, /SECRET/);
});

test('settings endpoint exposes download location', async (t) => {
  const base = await start(t, fakeCore());
  const body = await (await fetch(`${base}/api/settings`, { headers: auth })).json();
  assert.equal(body.downloadLocation, '/downloads/monochrome');
});

test('duplicate active job for same release returns existing job', async (t) => {
  let release;
  const gate = new Promise((r) => { release = r; });
  const core = fakeCore({
    async downloadRelease() { await gate; return { outputPath: '/x', totalBytes: 1, files: [] }; },
  });
  const base = await start(t, core);
  const mk = () => fetch(`${base}/api/jobs`, {
    method: 'POST', headers: auth, body: JSON.stringify({ releaseId: 'r9' }),
  }).then((r) => r.json());
  const a = await mk();
  const b = await mk();
  assert.equal(a.id, b.id);
  release();
});
