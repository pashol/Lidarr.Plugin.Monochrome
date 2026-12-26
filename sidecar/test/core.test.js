import { test } from 'node:test';
import { execFileSync } from 'node:child_process';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createCore } from '../src/core.js';

test('session setup releases Chrome after failure and success, then reuses the session', async () => {
  let launches = 0, closes = 0;
  const core = createCore({
    chromePath: () => 'chrome', sleep: async () => {}, logger: () => {},
    puppeteer: { async launch() {
      launches++;
      return {
        async close() { closes++; },
        async newPage() {
          if (launches === 1) throw new Error('page failed');
          return { async setUserAgent() {}, async goto() {}, async evaluate() { return { token: 'test' }; } };
        },
      };
    } },
    fetchImpl: async () => jsonRes({ session: 'cached', expires: Date.now() / 1000 + 3600 }),
  });
  await assert.rejects(core.ensureSession(), /page failed/);
  assert.equal(closes, 1);
  assert.equal(await core.ensureSession(), 'cached');
  assert.equal(closes, 2);
  assert.equal(await core.ensureSession(), 'cached');
  assert.equal(launches, 2);
});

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

function releaseCore(t, { failSecondPlay = false, format = 'flac', errors = [], waits = [], bitrate = '320k' } = {}) {
  const audio = execFileSync('ffmpeg', ['-v', 'error', '-f', 'lavfi', '-i', 'anullsrc', '-t', '0.2', '-b:a', bitrate, '-f', format, 'pipe:1']);
  const downloadDir = fs.mkdtempSync(path.join(os.tmpdir(), 'monochrome-core-'));
  t.after(() => fs.rmSync(downloadDir, { recursive: true, force: true }));
  const releaseDetail = {
    id: 'r1', title: 'Misbehaviour', artists: [{ name: 'Fred V' }], releaseDate: '2025-02-22T00:00:00.000Z',
    tracks: [
      { trackId: 't1', title: 'One', discNumber: 1, trackNumber: 1 },
      { trackId: 't2', title: 'Two', discNumber: 1, trackNumber: 2 },
    ],
  };
  let playCalls = 0;
  const core = createCore({
    downloadDir,
    sleep: async ms => waits.push(ms),
    sessionProvider: { async getSession() { return 'sess123'; } },
    async fetchImpl(url) {
      const u = String(url);
      if (u.includes('/catalog/releases/r1')) return jsonRes(releaseDetail);
      if (u.includes('/v2/play/')) {
        playCalls++;
        if (failSecondPlay && playCalls === 2) return jsonRes('boom', { status: 500 });
        return jsonRes({ url: `https://audio.example/${u.includes('t1') ? 'one' : 'two'}.${format}`, format, quality: 'lossless' });
      }
      if (u.includes('audio.example')) {
        if (errors.length) return new Response(null, { status: errors.shift() });
        return {
          ok: true, status: 200,
          headers: { get: () => null },
          body: new ReadableStream({
            start(c) { c.enqueue(audio); c.close(); },
          }),
          text: async () => '',
        };
      }
      throw new Error(`unexpected url ${u}`);
    },
  });
  return { core, downloadDir };
}

for (const format of ['mp3', 'flac']) {
  test(`Lidarr can read embedded release tags in ${format}`, async (t) => {
    const { core } = releaseCore(t, { format });
    const { files, totalBytes } = await core.downloadRelease({ releaseId: 'r1', quality: format === 'mp3' ? 'high' : 'lossless' });
    const tags = JSON.parse(execFileSync('ffprobe', ['-v', 'error', '-show_entries', 'format_tags', '-of', 'json', files[1]])).format.tags;
    assert.equal(tags.album, 'Misbehaviour');
    assert.equal(tags.album_artist, 'Fred V');
    assert.equal(tags.artist, 'Fred V');
    assert.equal(tags.title, 'Two');
    assert.equal(tags.track, '2');
    assert.equal(tags.disc, '1');
    assert.equal(tags.date, '2025');
    assert.equal(totalBytes, files.reduce((sum, f) => sum + fs.statSync(f).size, 0));
  });
}

test('high converts FLAC and publishes only tagged MP3 320', async t => {
  const { core } = releaseCore(t);
  const { files, totalBytes, outputPath } = await core.downloadRelease({ releaseId: 'r1', quality: 'high' });
  assert.deepEqual(fs.readdirSync(outputPath).sort(), ['01 - One.mp3', '02 - Two.mp3']);
  assert.equal(totalBytes, files.reduce((sum, f) => sum + fs.statSync(f).size, 0));
  const info = JSON.parse(execFileSync('ffprobe', ['-v','error','-show_entries','stream=codec_name,bit_rate:format_tags=title','-of','json',files[0]]));
  assert.equal(info.streams[0].codec_name, 'mp3');
  assert.equal(info.streams[0].bit_rate, '320000');
  assert.equal(info.format.tags.title, 'One');
});

test('high preserves source MP3 bitrate', async t => {
  const { core } = releaseCore(t, { format: 'mp3', bitrate: '128k' });
  const { files } = await core.downloadRelease({ releaseId: 'r1', quality: 'high' });
  assert.equal(execFileSync('ffprobe', ['-v','error','-show_entries','stream=bit_rate','-of','csv=p=0',files[0]]).toString().trim(), '128000');
});

test('audio GET recovers after 502', async t => {
  const waits = [];
  const { core } = releaseCore(t, { errors: [502], waits });
  assert.equal((await core.downloadRelease({ releaseId: 'r1' })).files.length, 2);
  assert.deepEqual(waits, [1000]);
});

for (const [status, attempts] of [[502, 3], [404, 1]]) {
  test(`audio HTTP ${status} stops after ${attempts} attempts`, async t => {
    const errors = Array(4).fill(status), waits = [];
    const { core, downloadDir } = releaseCore(t, { errors, waits });
    await assert.rejects(core.downloadRelease({ releaseId: 'r1' }), new RegExp(`HTTP ${status}`));
    assert.equal(errors.length, 4 - attempts);
    assert.deepEqual(waits, status === 502 ? [1000, 2000] : []);
    assert.deepEqual(fs.readdirSync(downloadDir), ['.incomplete']);
  });
}

test('lossless release rejects MP3 fallback', async (t) => {
  const { core } = releaseCore(t, { format: 'mp3' });
  await assert.rejects(core.downloadRelease({ releaseId: 'r1', quality: 'lossless' }), /Expected FLAC/);
});

test('downloadRelease publishes only the complete validated album', async (t) => {
  const { core, downloadDir } = releaseCore(t);
  const seen = [];
  const result = await core.downloadRelease({
    releaseId: 'r1', quality: 'lossless', jobId: 'job1',
    onProgress: (done, total) => seen.push([done, total]),
  });
  assert.equal(result.outputPath, path.join(downloadDir, 'Fred V', 'Misbehaviour (2025)'));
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
  assert.equal(fs.existsSync(path.join(downloadDir, 'Fred V')), false);
});
