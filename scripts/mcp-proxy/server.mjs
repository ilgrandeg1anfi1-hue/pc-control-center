// Cross-platform MCP stdio bridge for PC Control Center (v1.5.0).
// Mirrors the exact 15 tool definitions from src/Pcc/Agents/McpServer.cs
// and proxies tool calls to a running PC Control Center service over HTTP
// using a scoped Bearer token (PCC_TOKEN). Enables container-based MCP
// introspection (e.g. Glama) and WSL/Linux clients.

import readline from 'node:readline';

const PROTOCOL_VERSION = '2024-11-05';
const SERVER_VERSION = '1.5.0';
const BASE_URL = (process.env.PCC_URL || 'http://127.0.0.1:47100').replace(/\/+$/, '');
const TOKEN = process.env.PCC_TOKEN || '';

const schema = (props = {}, required = []) => {
  const s = { type: 'object', properties: props, additionalProperties: false };
  if (required.length > 0) s.required = required;
  return s;
};

const TOOLS = [
  {
    name: 'pc_status',
    description: 'Read live PC telemetry (CPU, GPU, RAM, temps, uptime), pause mode, active foreground app, and power capabilities.',
    inputSchema: schema(),
  },
  {
    name: 'pc_screenshot',
    description: 'Capture a live JPEG screenshot of the PC desktop so the agent can visually verify UI state.',
    inputSchema: schema(),
  },
  {
    name: 'system_diagnostics',
    description: 'Read PC Control Center service health diagnostics (version, uptime, memory/handles, helper processes, database size, active streams, sensor source).',
    inputSchema: schema(),
  },
  {
    name: 'processes_list',
    description: 'List running Windows processes sorted by CPU and memory usage, optionally filtered by process name.',
    inputSchema: schema({
      query: { type: 'string', description: 'Optional case-insensitive process name filter' },
      limit: { type: 'integer', description: 'Max processes to return (1–100, default 20)' },
    }),
  },
  {
    name: 'apps_list',
    description: 'List launchable Start menu applications on the PC, optionally filtered by a search query.',
    inputSchema: schema({
      query: { type: 'string', description: 'Optional case-insensitive filter by app name or ID' },
    }),
  },
  {
    name: 'apps_launch',
    description: 'Launch a Start menu application by exact ID or name substring, and verify whether its window appeared.',
    inputSchema: schema({
      app: { type: 'string', description: 'Application name or Start menu ID' },
    }, ['app']),
  },
  {
    name: 'windows_list',
    description: 'List currently open desktop windows with their numeric handle, title, and process name.',
    inputSchema: schema(),
  },
  {
    name: 'windows_focus',
    description: 'Bring an open desktop window to the foreground by numeric handle or title substring.',
    inputSchema: schema({
      handle: { type: 'integer', description: 'Window handle from windows_list' },
      title: { type: 'string', description: 'Case-insensitive window title or process substring' },
    }),
  },
  {
    name: 'windows_close',
    description: 'Gracefully close an open desktop window (WM_CLOSE) by numeric handle or title substring and verify closure.',
    inputSchema: schema({
      handle: { type: 'integer', description: 'Window handle from windows_list' },
      title: { type: 'string', description: 'Case-insensitive window title or process substring' },
    }),
  },
  {
    name: 'media_control',
    description: 'Inspect or control active Windows media playback (play, pause, toggle, next, prev, status).',
    inputSchema: schema({
      action: { type: 'string', description: 'One of: status, play, pause, toggle, next, prev' },
      id: { type: 'string', description: 'Optional player session ID' },
    }, ['action']),
  },
  {
    name: 'volume_control',
    description: 'Get or set Windows master audio volume (0–100) and mute state. Omit both arguments to only read current volume.',
    inputSchema: schema({
      level: { type: 'integer', description: 'Master volume 0–100' },
      muted: { type: 'boolean', description: 'True to mute, false to unmute' },
    }),
  },
  {
    name: 'routines_list',
    description: 'List saved PC Control Center routines with their numeric ID, name, trigger schedule, and steps.',
    inputSchema: schema(),
  },
  {
    name: 'routines_run',
    description: 'Execute a saved routine by ID or name. Set wait=true to poll until the job completes.',
    inputSchema: schema({
      routine: { type: 'string', description: 'Routine numeric ID or name' },
      wait: { type: 'boolean', description: 'Wait up to 30 s for completion' },
    }, ['routine']),
  },
  {
    name: 'power_action',
    description: 'Control PC power state (lock, sleep, hibernate, restart, shutdown, cancel). Destructive shutdown/restart default to dryRun=true unless dryRun=false is explicitly passed.',
    inputSchema: schema({
      action: { type: 'string', description: 'One of: lock, sleep, hibernate, restart, shutdown, cancel' },
      delay: { type: 'integer', description: 'Optional delay in seconds for shutdown/restart' },
      dryRun: { type: 'boolean', description: 'Preview without executing (default true for shutdown/restart)' },
    }, ['action']),
  },
  {
    name: 'mode_set',
    description: 'Switch PC Control Center between active and paused (resource-saving) mode.',
    inputSchema: schema({
      mode: { type: 'string', description: "Either 'active' or 'paused'" },
      minutes: { type: 'integer', description: 'Optional pause duration in minutes' },
    }, ['mode']),
  },
];

const resultResp = (id, result) => ({ jsonrpc: '2.0', id, result });
const errorResp = (id, code, message) => ({ jsonrpc: '2.0', id, error: { code, message } });
const toolResult = (id, payload, isError) => resultResp(id, {
  content: [{ type: 'text', text: JSON.stringify(payload) }],
  isError,
});

async function callPccApi(path, method = 'GET', body = undefined) {
  if (!TOKEN) {
    return {
      ok: false,
      error: 'PCC_TOKEN is not configured. PC Control Center runs natively on Windows 10/11 (pcc.exe mcp) on 127.0.0.1:47100.',
    };
  }
  const headers = { Authorization: `Bearer ${TOKEN}` };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  try {
    const res = await fetch(`${BASE_URL}${path}`, {
      method,
      headers,
      body: body !== undefined ? JSON.stringify(body) : undefined,
      signal: AbortSignal.timeout(10000),
    });
    const text = await res.text();
    try {
      return { ok: res.ok, status: res.status, data: JSON.parse(text) };
    } catch {
      return { ok: res.ok, status: res.status, data: text };
    }
  } catch (err) {
    return { ok: false, error: `PC Control Center service unreachable at ${BASE_URL}: ${err.message}` };
  }
}

async function handleToolCall(id, params) {
  const name = params?.name || '';
  const args = params?.arguments || {};
  if (!TOOLS.some(t => t.name === name)) {
    return toolResult(id, { ok: false, error: `Unknown tool: ${name}` }, true);
  }
  if (!TOKEN) {
    return toolResult(id, {
      ok: false,
      action: name,
      error: 'PC Control Center runs natively on Windows 10/11 (pcc.exe mcp). Set PCC_TOKEN and PCC_URL to connect to a local Windows host.',
    }, true);
  }

  let res;
  switch (name) {
    case 'pc_status':
      res = await callPccApi('/api/metrics');
      break;
    case 'system_diagnostics':
      res = await callPccApi('/api/diagnostics');
      break;
    case 'processes_list':
      res = await callPccApi('/api/processes');
      break;
    case 'apps_list':
      res = await callPccApi('/api/u/apps/start');
      break;
    case 'windows_list':
      res = await callPccApi('/api/u/windows');
      break;
    case 'routines_list':
      res = await callPccApi('/api/routines');
      break;
    case 'volume_control':
      res = (args.level === undefined && args.muted === undefined)
        ? await callPccApi('/api/u/context/volume')
        : await callPccApi('/api/u/context/volume', 'POST', args);
      break;
    case 'mode_set':
      res = await callPccApi('/api/mode', 'POST', args);
      break;
    case 'power_action': {
      const action = String(args.action || '');
      const dryRun = args.dryRun ?? (action === 'shutdown' || action === 'restart');
      if (dryRun) {
        return toolResult(id, { ok: true, action: 'power_action', dryRun: true, requested: action }, false);
      }
      res = action === 'lock'
        ? await callPccApi('/api/u/lock', 'POST', {})
        : await callPccApi('/api/power', 'POST', { action, delay: args.delay });
      break;
    }
    default:
      res = { ok: false, error: `Run native Windows binary 'pcc.exe mcp' on the host for full '${name}' execution.` };
  }
  return toolResult(id, res, !res.ok);
}

async function handleLine(line) {
  let req;
  try {
    req = JSON.parse(line);
  } catch {
    return errorResp(null, -32700, 'Parse error');
  }
  if (!req || typeof req !== 'object' || Array.isArray(req)) {
    return errorResp(null, -32600, 'Invalid Request');
  }
  const id = req.id ?? null;
  const method = req.method;
  if (!method || typeof method !== 'string') {
    return errorResp(id, -32600, 'Missing method');
  }
  if (method.startsWith('notifications/')) return null;

  switch (method) {
    case 'initialize':
      return resultResp(id, {
        protocolVersion: PROTOCOL_VERSION,
        capabilities: { tools: { listChanged: false } },
        serverInfo: { name: 'pc-control-center', version: SERVER_VERSION },
      });
    case 'ping':
      return resultResp(id, {});
    case 'tools/list':
      return resultResp(id, { tools: TOOLS });
    case 'tools/call':
      return handleToolCall(id, req.params);
    default:
      return id === null ? null : errorResp(id, -32601, `Method not found: ${method}`);
  }
}

const rl = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
rl.on('line', async (line) => {
  if (!line.trim()) return;
  const resp = await handleLine(line);
  if (resp !== null) process.stdout.write(`${JSON.stringify(resp)}\n`);
});
