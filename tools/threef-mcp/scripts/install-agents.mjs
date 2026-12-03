#!/usr/bin/env node
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const serverScript = path.resolve(__dirname, '..', 'src', 'server.js');
const dryRun = process.argv.includes('--dry-run');

const home = os.homedir();
const appData = process.env.APPDATA || path.join(home, 'AppData', 'Roaming');
const stamp = new Date().toISOString().replace(/[:.]/g, '-').slice(0, 19);

const mcpEntry = {
  command: process.execPath,
  args: [serverScript]
};

function backupIfExists(filePath) {
  if (fs.existsSync(filePath)) {
    const bakPath = `${filePath}.bak-3fmcp-${stamp}`;
    fs.copyFileSync(filePath, bakPath);
    return bakPath;
  }
  return null;
}

function upsertJsonMcp(filePath, name) {
  let obj = {};
  if (fs.existsSync(filePath)) {
    const raw = fs.readFileSync(filePath, 'utf8').trim();
    if (raw) {
      obj = JSON.parse(raw);
    }
  }
  if (!obj || typeof obj !== 'object') obj = {};
  if (!obj.mcpServers || typeof obj.mcpServers !== 'object') {
    obj.mcpServers = {};
  }
  obj.mcpServers['3f-browser'] = mcpEntry;

  if (dryRun) {
    console.log(`[dry-run] Would update ${name}: ${filePath}`);
    return;
  }

  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  const bak = backupIfExists(filePath);
  const tmp = `${filePath}.${process.pid}.tmp`;
  fs.writeFileSync(tmp, JSON.stringify(obj, null, 2) + '\n', 'utf8');
  fs.renameSync(tmp, filePath);
  console.log(`Updated ${name}: ${filePath}${bak ? ` (backup: ${path.basename(bak)})` : ''}`);
}

function upsertCodexToml(filePath) {
  let raw = '';
  if (fs.existsSync(filePath)) {
    raw = fs.readFileSync(filePath, 'utf8');
  }
  const eol = raw.includes('\r\n') ? '\r\n' : '\n';
  const blockLines = [
    '[mcp_servers.threef_browser]',
    `command = ${JSON.stringify(process.execPath)}`,
    `args = [${JSON.stringify(serverScript)}]`,
    'startup_timeout_sec = 20.0',
    'tool_timeout_sec = 45.0'
  ];
  const block = blockLines.join(eol);

  const sectionRe = /^\[mcp_servers\.(?:threef_browser|"3f-browser"|3f-browser)\][\s\S]*?(?=^\[|\Z)/m;
  let next;
  if (sectionRe.test(raw)) {
    next = raw.replace(sectionRe, block + eol);
  } else {
    const trimmed = raw.replace(/\s+$/, '');
    next = (trimmed ? trimmed + eol + eol : '') + block + eol;
  }

  if (dryRun) {
    console.log(`[dry-run] Would update Codex: ${filePath}`);
    return;
  }

  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  const bak = backupIfExists(filePath);
  const tmp = `${filePath}.${process.pid}.tmp`;
  fs.writeFileSync(tmp, next, 'utf8');
  fs.renameSync(tmp, filePath);
  console.log(`Updated Codex: ${filePath}${bak ? ` (backup: ${path.basename(bak)})` : ''}`);
}

const jsonTargets = [
  { name: 'Antigravity', file: path.join(home, '.gemini', 'config', 'mcp_config.json') },
  { name: 'Claude Code', file: path.join(home, '.claude.json') },
  { name: 'Claude Desktop', file: path.join(appData, 'Claude', 'claude_desktop_config.json') },
  { name: 'Cursor', file: path.join(home, '.cursor', 'mcp.json') }
];

for (const target of jsonTargets) {
  upsertJsonMcp(target.file, target.name);
}

upsertCodexToml(path.join(home, '.codex', 'config.toml'));

console.log('\nUniversal MCP stdio config (for Windsurf, Cline, Roo Code, OnlyChat, OpenClaw, etc.):');
console.log(JSON.stringify({ mcpServers: { '3f-browser': mcpEntry } }, null, 2));
