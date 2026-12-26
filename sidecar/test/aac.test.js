import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createCore } from '../src/core.js';

for (const [codec, ext, encoder] of [
  ['aac', 'm4a', 'aac'], ['opus', 'opus', 'libopus'],
  ['vorbis', 'ogg', 'libvorbis'], ['mp3', 'mp3', 'libmp3lame'],
])
test(`high preserves ${codec} packets and tags even when advertised as FLAC`, async t => {
  const downloadDir = fs.mkdtempSync(path.join(os.tmpdir(), 'aac-'));
  t.after(() => fs.rmSync(downloadDir, { recursive: true, force: true }));
  const source = path.join(downloadDir, `source.${ext}`);
  execFileSync('ffmpeg', ['-v', 'error', '-f', 'lavfi', '-i', 'sine=d=0.4', '-c:a', encoder, source]);
  const core = createCore({
    downloadDir,
    sessionProvider: { async getSession() { return 'test'; } },
    async fetchImpl(url) {
      if (String(url).includes('/catalog/releases/')) return Response.json({
        id: 'r1', title: 'Album', artists: [{ name: 'Artist' }],
        tracks: [{ trackId: 't1', title: 'One', trackNumber: 1 }],
      });
      if (String(url).includes('/v2/play/')) return Response.json({ format: 'flac', url: 'https://audio.example/a' });
      return new Response(fs.readFileSync(source));
    },
  });
  await assert.rejects(core.downloadRelease({ releaseId: 'r1', quality: 'lossless' }), /FLAC/);
  const { files } = await core.downloadRelease({ releaseId: 'r1', quality: 'high' });
  assert.deepEqual(files.map(f => path.basename(f)), [`01 - One.${ext}`]);
  const packets = file => execFileSync('ffmpeg', ['-v', 'error', '-i', file, '-map', '0:a:0', '-c', 'copy', '-f', 'data', '-']);
  assert.deepEqual(packets(files[0]), packets(source));
  const info = JSON.parse(execFileSync('ffprobe', ['-v', 'error', '-show_entries', 'format_tags=title:stream=codec_name:stream_tags=title', '-of', 'json', files[0]]));
  assert.equal(info.streams[0].codec_name, codec);
  assert.equal(info.format.tags?.title ?? info.streams[0].tags?.title, 'One');
});
