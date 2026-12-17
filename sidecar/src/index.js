#!/usr/bin/env node
import { Server } from '@modelcontextprotocol/sdk/server/index.js';
import { StdioServerTransport } from '@modelcontextprotocol/sdk/server/stdio.js';
import { CallToolRequestSchema, ListToolsRequestSchema } from '@modelcontextprotocol/sdk/types.js';
import { createCore, str } from './core.js';

const log = (...a) => console.error('[monochrome-mcp]', ...a);
const core = createCore({ logger: log });

const TOOLS = [
  {
    name: 'search_tracks',
    description: 'Search the Monochrome catalog for tracks. Returns trackId, title, artists, ISRC, duration and releaseId per hit.',
    inputSchema: { type: 'object', properties: { query: { type: 'string' }, limit: { type: 'integer', minimum: 1, maximum: 50, default: 25 } }, required: ['query'] },
  },
  {
    name: 'get_track',
    description: 'Fetch catalog detail for one track by its trackId.',
    inputSchema: { type: 'object', properties: { trackId: { type: 'string' } }, required: ['trackId'] },
  },
  {
    name: 'download_track',
    description: 'Download one track as audio file (high quality by default; set quality="lossless" for FLAC) using the local Chrome to create the required session. Identify the track by trackId, or by isrc, or by artist+title. Saves into outputDir (env MONOCHROME_DOWNLOAD_DIR or ~/Music/Monochrome).',
    inputSchema: {
      type: 'object',
      properties: {
        trackId: { type: 'string' },
        isrc: { type: 'string' },
        artist: { type: 'string' },
        title: { type: 'string' },
        quality: { type: 'string', enum: ['lossless', 'high', 'low'], default: 'high' },
        outputDir: { type: 'string' },
      },
    },
  },
  {
    name: 'session_status',
    description: 'Report the cached playback session state. Set create=true to create (or renew) the session via local Chrome now.',
    inputSchema: { type: 'object', properties: { create: { type: 'boolean', default: false } } },
  },
];

const ok = (data) => ({ content: [{ type: 'text', text: JSON.stringify(data, null, 2) }] });
const fail = (e) => ({ isError: true, content: [{ type: 'text', text: JSON.stringify({ error: String(e?.message || e) }, null, 2) }] });

async function handleTool(name, args = {}) {
  switch (name) {
    case 'search_tracks': {
      const q = str(args.query);
      if (!q) throw new Error('query is required');
      return ok({ query: q, results: await core.searchTracks(q, args.limit ?? 25) });
    }
    case 'get_track': {
      const id = str(args.trackId);
      if (!id) throw new Error('trackId is required');
      return ok(await core.getTrackDetail(id));
    }
    case 'download_track':
      return ok(await core.downloadTrack(args));
    case 'session_status':
      return ok(await core.sessionStatus(args.create === true));
    default:
      throw new Error(`Unknown tool: ${name}`);
  }
}

const server = new Server(
  { name: 'monochrome-mcp', version: '0.1.0' },
  { capabilities: { tools: {} } },
);
server.setRequestHandler(ListToolsRequestSchema, async () => ({ tools: TOOLS }));
server.setRequestHandler(CallToolRequestSchema, async (req) => {
  try {
    return await handleTool(req.params.name, req.params.arguments || {});
  } catch (e) {
    log('tool error:', e?.message || e);
    return fail(e);
  }
});

const shutdown = async () => process.exit(0);
process.on('SIGINT', shutdown);
process.on('SIGTERM', shutdown);

await server.connect(new StdioServerTransport());
log('ready (stdio)');
