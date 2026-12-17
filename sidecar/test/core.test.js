import { test } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createCore } from '../src/core.js';

const jsonRes = (body, { status = 200, headers = {} } = {}) => ({
  ok: status >= 200 && status < 300,
  status,
  headers: { get: (k) => headers[k.toLowerCase()] ?? null },
  text: async () => (typeof body === 'string' ? body : JSON.stringify(body)),
});

test('searchTracks dedupes and slims hits', async () => {
  const core = createCore({
    async fetchImpl() {
      return jsonRes({
        tracks: [
          { trackId: 't1', title: 'Misbehaviour', artists: [{ name: 'Fred V' }], isrc: 'GBCJY2601082', duration: 209000, releaseId: 'r1', playable: true },
        ],
        topResults: [{ id: 't1', title: 'dup' }, { id: 't2', title: 'Other', artistNames: ['X'] }],
      });
    },
  });
  const out = await core.searchTracks('fred', 25);
  assert.deepEqual(out.map((x) => x.trackId), ['t1', 't2']);
  assert.equal(out[0].isrc, 'GBCJY2601082');
});

test('resolvePlayUrl retries on 429 respecting Retry-After', async () => {
  let calls = 0;
  const waits = [];
  const core = createCore({
    sleep: async (ms) => { waits.push(ms); },
    async fetchImpl() {
      calls++;
      return calls === 1
        ? jsonRes('rate limited', { status: 429, headers: { 'retry-after': '2' } })
        : jsonRes({ url: 'https://audio.example/a.flac', format: 'flac' });
    },
  });
  const { res, text } = await core.resolvePlayUrl('t1', 'lossless', 'sess');
  assert.equal(res.status, 200);
  assert.match(text, /audio\.example/);
  assert.deepEqual(waits, [2000]);
});

function releaseCore(t, { failSecondPlay = false } = {}) {
  const downloadDir = fs.mkdtempSync(path.join(os.tmpdir(), 'monochrome-core-'));
  t.after(() => fs.rmSync(downloadDir, { recursive: true, force: true }));
  const releaseDetail = {
    id: 'r1', title: 'Misbehaviour', artists: [{ name: 'Fred V' }],
    tracks: [
      { trackId: 't1', title: 'One', discNumber: 1, trackNumber: 1 },
      { trackId: 't2', title: 'Two', discNumber: 1, trackNumber: 2 },
    ],
  };
  let playCalls = 0;
  const core = createCore({
    downloadDir,
    sessionProvider: { async getSession() { return 'sess123'; } },
    async fetchImpl(url) {
      const u = String(url);
      if (u.includes('/catalog/releases/r1')) return jsonRes(releaseDetail);
      if (u.includes('/v2/play/')) {
        playCalls++;
        if (failSecondPlay && playCalls === 2) return jsonRes('boom', { status: 500 });
        return jsonRes({ url: `https://audio.example/${u.includes('t1') ? 'one' : 'two'}.flac`, format: 'flac', quality: 'lossless' });
      }
      if (u.includes('audio.example')) {
        return {
          ok: true, status: 200,
          headers: { get: () => null },
          body: new ReadableStream({
            start(c) { c.enqueue(new TextEncoder().encode('fLaC-fake-audio')); c.close(); },
          }),
          text: async () => '',
        };
      }
      throw new Error(`unexpected url ${u}`);
    },
  });
  return { core, downloadDir };
}

test('downloadRelease publishes only the complete validated album', async (t) => {
  const { core, downloadDir } = releaseCore(t);
  const seen = [];
  const result = await core.downloadRelease({
    releaseId: 'r1', quality: 'lossless', jobId: 'job1',
    onProgress: (done, total) => seen.push([done, total]),
  });
  assert.equal(result.outputPath, path.join(downloadDir, 'Fred V - Misbehaviour'));
  assert.equal(fs.readdirSync(result.outputPath).length, 2);
  assert.deepEqual(seen.at(-1), [2, 2]);
  assert.equal(fs.existsSync(path.join(downloadDir, '.incomplete')), true); // staging moved away, parent may remain empty
});

test('downloadRelease fails as a whole when one track fails (no partial album published)', async (t) => {
  const { core, downloadDir } = releaseCore(t, { failSecondPlay: true });
  await assert.rejects(
    core.downloadRelease({ releaseId: 'r1', quality: 'lossless', jobId: 'job2' }),
    /Play resolver failed/,
  );
  assert.equal(fs.existsSync(path.join(downloadDir, 'Fred V - Misbehaviour')), false);
});
