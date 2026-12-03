import fs from 'node:fs';
import net from 'node:net';
import path from 'node:path';

const DEFAULT_PIPE_NAME = '3F.Browser.OnlyChat.v1';
const RETRY_DELAYS_MS = [60, 150, 300, 600];
const TRANSIENT_CODES = new Set(['ENOENT', 'EBUSY', 'EPIPE', 'ECONNRESET', 'EAGAIN']);

let requestQueue = Promise.resolve();

function resolveDataRoot() {
  if (process.env.THREEF_DATA_ROOT && process.env.THREEF_DATA_ROOT.trim()) {
    return path.resolve(process.env.THREEF_DATA_ROOT.trim());
  }
  return path.join(process.env.LOCALAPPDATA || '', '3F');
}

export function resolveBridgeEndpoint() {
  const dataRoot = resolveDataRoot();
  const integrationsDir = path.join(dataRoot, 'Integrations');
  const tokenPath =
    process.env.THREEF_TOKEN_PATH ||
    process.env.ONLYCHAT_3F_TOKEN_PATH ||
    path.join(integrationsDir, 'OnlyChat.token');
  const endpointPath = path.join(integrationsDir, 'OnlyChat.endpoint.json');

  let pipePath = process.env.THREEF_PIPE_PATH || '';
  if (!pipePath) {
    let pipeName = DEFAULT_PIPE_NAME;
    try {
      const raw = fs.readFileSync(endpointPath, 'utf8');
      const parsed = JSON.parse(raw);
      if (parsed && typeof parsed.pipeName === 'string' && parsed.pipeName.trim()) {
        pipeName = parsed.pipeName.trim();
      }
    } catch {
      // Fallback to default production pipe name
    }
    pipePath = pipeName.startsWith('\\\\.\\pipe\\') ? pipeName : `\\\\.\\pipe\\${pipeName}`;
  }

  return { dataRoot, tokenPath, endpointPath, pipePath };
}

function sendSinglePipeRequest(operation, fields, timeoutMs) {
  return new Promise((resolve, reject) => {
    if (process.platform !== 'win32') {
      reject(new Error('3F.Browser named-pipe bridge requires Windows.'));
      return;
    }

    const { tokenPath, pipePath } = resolveBridgeEndpoint();
    let token = '';
    try {
      token = fs.readFileSync(tokenPath, 'utf8').trim();
    } catch {
      reject(
        new Error(
          `3F bridge token not found at ${tokenPath}. Launch 3F.Browser and enable the AI/OnlyChat bridge.`
        )
      );
      return;
    }
    if (!token) {
      reject(new Error(`3F bridge token at ${tokenPath} is empty.`));
      return;
    }

    const payload = JSON.stringify({ version: 1, token, operation, ...fields }) + '\n';
    const socket = net.createConnection(pipePath);
    let buffer = '';
    let settled = false;

    const timer = setTimeout(() => {
      if (!settled) {
        settled = true;
        socket.destroy(new Error(`3F bridge request '${operation}' timed out after ${timeoutMs}ms.`));
      }
    }, timeoutMs);

    socket.once('connect', () => {
      socket.write(payload);
    });

    socket.on('data', (chunk) => {
      buffer += chunk.toString('utf8');
      const nl = buffer.indexOf('\n');
      if (nl < 0) return;
      clearTimeout(timer);
      settled = true;
      socket.end();
      try {
        const res = JSON.parse(buffer.slice(0, nl));
        if (!res.ok) {
          const msg = res.error || '3F.Browser rejected the request.';
          if (msg === 'Unknown 3F browser operation.') {
            reject(
              new Error(
                `Operation '${operation}' requires 3F.Browser v2 control server. The currently running 3F.Browser instance only supports v1 operations (status, navigate, read, aria, act, close, inject_draft).`
              )
            );
            return;
          }
          reject(new Error(msg));
        } else {
          resolve(res.data);
        }
      } catch (err) {
        reject(err);
      }
    });

    socket.once('error', (err) => {
      clearTimeout(timer);
      if (!settled) {
        settled = true;
        reject(err);
      }
    });

    socket.once('close', () => {
      clearTimeout(timer);
      if (!settled) {
        settled = true;
        reject(new Error(`3F named pipe closed before responding to '${operation}'.`));
      }
    });
  });
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

export function request3F(operation, fields = {}, options = {}) {
  const timeoutMs = options.timeoutMs ?? 45000;
  const maxRetries = options.retries ?? RETRY_DELAYS_MS.length;

  const task = async () => {
    let lastError;
    for (let attempt = 0; attempt <= maxRetries; attempt++) {
      try {
        return await sendSinglePipeRequest(operation, fields, timeoutMs);
      } catch (err) {
        lastError = err;
        const code = err && typeof err === 'object' ? err.code : undefined;
        const isTransient = code && TRANSIENT_CODES.has(code);
        if (!isTransient || attempt >= maxRetries) {
          throw err;
        }
        const delay = RETRY_DELAYS_MS[Math.min(attempt, RETRY_DELAYS_MS.length - 1)];
        await sleep(delay);
      }
    }
    throw lastError;
  };

  const next = requestQueue.then(task, task);
  requestQueue = next.catch(() => {});
  return next;
}
