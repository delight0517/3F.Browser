#!/usr/bin/env node
import { McpServer } from '@modelcontextprotocol/sdk/server/mcp.js';
import { StdioServerTransport } from '@modelcontextprotocol/sdk/server/stdio.js';
import { z } from 'zod';
import { request3F, resolveBridgeEndpoint } from './bridge.js';

const server = new McpServer({
  name: '3f-browser',
  version: '1.0.0'
});

function jsonResult(data) {
  return {
    content: [
      {
        type: 'text',
        text: typeof data === 'string' ? data : JSON.stringify(data, null, 2)
      }
    ]
  };
}

function errorResult(err) {
  return {
    isError: true,
    content: [
      {
        type: 'text',
        text: `3F.Browser error: ${err instanceof Error ? err.message : String(err)}`
      }
    ]
  };
}

async function runTool(fn) {
  try {
    return await fn();
  } catch (err) {
    return errorResult(err);
  }
}

server.tool(
  'threef_status',
  'Get 3F.Browser live status, FocusFense rule state, and all open tabs with their tabId, title, url, active, and agentOwned flags.',
  {},
  async () =>
    runTool(async () => {
      const data = await request3F('status');
      return jsonResult({ endpoint: resolveBridgeEndpoint().pipePath, ...data });
    })
);

server.tool(
  'threef_capabilities',
  'Check 3F.Browser bridge protocol version and supported operations (v2 supports CDP, screenshots, WebAuthn passkeys, and DPAPI credential vault).',
  {},
  async () => runTool(async () => jsonResult(await request3F('capabilities')))
);

server.tool(
  'threef_new_tab',
  'Open a new tab in 3F.Browser (defaults to an isolated AI-owned tab unless activate=true or agentOwned=false).',
  {
    url: z.string().url().optional().describe('Optional HTTP/HTTPS URL to load in the new tab'),
    activate: z.boolean().optional().default(false).describe('Focus this tab in the user UI'),
    agentOwned: z.boolean().optional().describe('Keep tab isolated from user tab strip (default: !activate)')
  },
  async ({ url, activate, agentOwned }) =>
    runTool(async () =>
      jsonResult(
        await request3F('new_tab', {
          url,
          params: { url, activate, agentOwned }
        })
      )
    )
);

server.tool(
  'threef_switch_tab',
  'Select/activate a tab by tabId for subsequent commands.',
  {
    tabId: z.string().min(1).describe('Target tabId from threef_status')
  },
  async ({ tabId }) => runTool(async () => jsonResult(await request3F('switch_tab', { tabId })))
);

server.tool(
  'threef_close_tab',
  'Close a tab in 3F.Browser by tabId (or the current AI control tab if omitted).',
  {
    tabId: z.string().optional().describe('Optional tabId to close')
  },
  async ({ tabId }) => runTool(async () => jsonResult(await request3F('close', { tabId })))
);

server.tool(
  'threef_navigate',
  'Navigate the AI control tab or a specified tabId to an absolute HTTP/HTTPS URL (subject to FocusFense policy).',
  {
    url: z.string().url().describe('Absolute HTTP or HTTPS URL'),
    tabId: z.string().optional().describe('Optional target tabId')
  },
  async ({ url, tabId }) =>
    runTool(async () => jsonResult(await request3F('navigate', { url, tabId })))
);

server.tool(
  'threef_back',
  'Navigate back in tab history.',
  { tabId: z.string().optional() },
  async ({ tabId }) => runTool(async () => jsonResult(await request3F('back', { tabId })))
);

server.tool(
  'threef_forward',
  'Navigate forward in tab history.',
  { tabId: z.string().optional() },
  async ({ tabId }) => runTool(async () => jsonResult(await request3F('forward', { tabId })))
);

server.tool(
  'threef_reload',
  'Reload the current or specified tab.',
  { tabId: z.string().optional() },
  async ({ tabId }) => runTool(async () => jsonResult(await request3F('reload', { tabId })))
);

server.tool(
  'threef_wait',
  'Wait until a CSS selector appears, visible text appears, URL matches a substring, or loading finishes.',
  {
    tabId: z.string().optional(),
    selector: z.string().optional().describe('CSS selector to wait for'),
    text: z.string().optional().describe('Substring expected in document.body.innerText'),
    urlContains: z.string().optional().describe('Substring expected in current URL'),
    timeoutMs: z.number().int().min(100).max(45000).optional().default(15000)
  },
  async ({ tabId, selector, text, urlContains, timeoutMs }) =>
    runTool(async () =>
      jsonResult(
        await request3F('wait', {
          tabId,
          params: { selector, text, urlContains, timeoutMs }
        })
      )
    )
);

server.tool(
  'threef_screenshot',
  'Capture a PNG or JPEG screenshot of the tab via Chrome DevTools Protocol and return it as a native MCP image.',
  {
    tabId: z.string().optional(),
    format: z.enum(['png', 'jpeg']).optional().default('png'),
    fullPage: z.boolean().optional().default(false).describe('Capture full scrollable page height'),
    quality: z.number().int().min(10).max(100).optional().default(85).describe('JPEG quality (10-100)')
  },
  async ({ tabId, format, fullPage, quality }) =>
    runTool(async () => {
      const data = await request3F('screenshot', {
        tabId,
        params: { format, fullPage, quality }
      });
      return {
        content: [
          {
            type: 'image',
            data: data.base64,
            mimeType: data.mimeType || (format === 'jpeg' ? 'image/jpeg' : 'image/png')
          },
          {
            type: 'text',
            text: JSON.stringify({ url: data.url, title: data.title, mimeType: data.mimeType }, null, 2)
          }
        ]
      };
    })
);

server.tool(
  'threef_aria',
  'Read a compact interactive ARIA/element tree with [3f-agent-N] handles plus page text (password values are redacted).',
  {
    tabId: z.string().optional()
  },
  async ({ tabId }) => runTool(async () => jsonResult(await request3F('aria', { tabId })))
);

server.tool(
  'threef_read',
  'Read visible document.body.innerText (up to 12,000 chars) from the target tab.',
  {
    tabId: z.string().optional()
  },
  async ({ tabId }) => runTool(async () => jsonResult(await request3F('read', { tabId })))
);

server.tool(
  'threef_act',
  'Execute an interactive action: click [3f-agent-N], click_cdp [3f-agent-N] (trusted CDP mouse click for WebAuthn/passkeys), click_xy X Y, hover [3f-agent-N], focus [3f-agent-N], clear [3f-agent-N], type [3f-agent-N] text, fill [3f-agent-N] text, select [3f-agent-N] value, upload [3f-agent-N] filePath, scroll down|up|top|bottom, press Enter|Tab|Escape|Backspace|Space|ArrowDown|ArrowUp.',
  {
    action: z.string().min(1).describe('Action command string using [3f-agent-N] handles from threef_aria'),
    tabId: z.string().optional()
  },
  async ({ action, tabId }) =>
    runTool(async () => jsonResult(await request3F('act', { action, tabId })))
);

server.tool(
  'threef_eval',
  'Evaluate JavaScript in the tab via CDP Runtime.evaluate (supports Promises via awaitPromise=true).',
  {
    expression: z.string().min(1).describe('JavaScript expression to evaluate'),
    tabId: z.string().optional(),
    awaitPromise: z.boolean().optional().default(true)
  },
  async ({ expression, tabId, awaitPromise }) =>
    runTool(async () =>
      jsonResult(
        await request3F('eval', {
          tabId,
          params: { expression, awaitPromise }
        })
      )
    )
);

server.tool(
  'threef_cookies',
  'Read, set, or clear browser cookies via CDP Network domain.',
  {
    mode: z.enum(['get', 'set', 'clear']),
    tabId: z.string().optional(),
    url: z.string().optional(),
    all: z.boolean().optional().describe('For get/clear: apply to all origins in the browser profile'),
    name: z.string().optional().describe('Cookie name (required for set, optional for clear)'),
    value: z.string().optional().describe('Cookie value (for set)'),
    domain: z.string().optional(),
    path: z.string().optional(),
    secure: z.boolean().optional(),
    httpOnly: z.boolean().optional(),
    sameSite: z.enum(['Strict', 'Lax', 'None']).optional(),
    expires: z.number().optional()
  },
  async ({ mode, tabId, ...rest }) =>
    runTool(async () =>
      jsonResult(
        await request3F(`cookies_${mode}`, {
          tabId,
          params: rest
        })
      )
    )
);

server.tool(
  'threef_cdp',
  'Send any raw Chrome DevTools Protocol (CDP) method and params directly to the target tab.',
  {
    method: z.string().min(1).describe('CDP method name, e.g. Page.printToPDF or DOM.getDocument'),
    params: z.record(z.any()).optional().describe('Optional CDP JSON parameter object'),
    tabId: z.string().optional()
  },
  async ({ method, params, tabId }) =>
    runTool(async () =>
      jsonResult(
        await request3F('cdp', {
          tabId,
          params: { method, params: params || {} }
        })
      )
    )
);

server.tool(
  'threef_inject_draft',
  'Inject a title, subtitle, and body draft into Brunch or Naver Blog editor inside 3F.Browser.',
  {
    platform: z.enum(['brunch', 'naver']).optional().default('brunch'),
    url: z.string().url().optional(),
    title: z.string().optional().default(''),
    subtitle: z.string().optional().default(''),
    body: z.string().optional().default('')
  },
  async ({ platform, url, title, subtitle, body }) =>
    runTool(async () =>
      jsonResult(
        await request3F('inject_draft', {
          platform,
          url,
          title,
          subtitle,
          body
        })
      )
    )
);

server.tool(
  'threef_passkey_enable',
  'Attach a built-in CTAP2/WebAuthn virtual authenticator (resident keys + user verification) to the tab and preload persisted DPAPI passkeys.',
  {
    tabId: z.string().optional(),
    rpId: z.string().optional().describe('Optional Relying Party ID filter, e.g. github.com or localhost')
  },
  async ({ tabId, rpId }) =>
    runTool(async () =>
      jsonResult(
        await request3F('passkey_enable', {
          tabId,
          params: { rpId }
        })
      )
    )
);

server.tool(
  'threef_passkey_sync',
  'Sync newly registered or updated WebAuthn passkeys from the tab authenticator into 3F.Browser DPAPI-encrypted storage.',
  {
    tabId: z.string().optional()
  },
  async ({ tabId }) => runTool(async () => jsonResult(await request3F('passkey_sync', { tabId })))
);

server.tool(
  'threef_passkey_list',
  'List passkey metadata stored in 3F.Browser DPAPI vault (private keys are never exposed).',
  {
    rpId: z.string().optional().describe('Optional RP ID filter')
  },
  async ({ rpId }) =>
    runTool(async () =>
      jsonResult(
        await request3F('passkey_list', {
          params: { rpId }
        })
      )
    )
);

server.tool(
  'threef_passkey_delete',
  'Delete a stored passkey from 3F.Browser DPAPI vault (and active tab authenticator if attached).',
  {
    credentialId: z.string().min(1).describe('Base64 credentialId from threef_passkey_list'),
    tabId: z.string().optional()
  },
  async ({ credentialId, tabId }) =>
    runTool(async () =>
      jsonResult(
        await request3F('passkey_delete', {
          tabId,
          params: { credentialId }
        })
      )
    )
);

server.tool(
  'threef_vault_list',
  'List saved login credential metadata in 3F.Browser DPAPI vault (passwords and TOTP secrets are never returned).',
  {
    origin: z.string().optional().describe('Optional origin or host filter, e.g. https://github.com')
  },
  async ({ origin }) =>
    runTool(async () =>
      jsonResult(
        await request3F('vault_list', {
          params: { origin }
        })
      )
    )
);

server.tool(
  'threef_vault_save',
  'Save or update a site login credential (username, password, optional Base32 TOTP secret) encrypted via Windows DPAPI inside 3F.Browser.',
  {
    origin: z.string().min(1).describe('Origin or URL, e.g. https://github.com'),
    username: z.string().optional().default(''),
    password: z.string().optional(),
    totpSecret: z.string().optional().describe('Optional Base32 RFC 6238 TOTP secret'),
    label: z.string().optional(),
    notes: z.string().optional(),
    id: z.string().optional().describe('Existing credential id when updating')
  },
  async (params) =>
    runTool(async () =>
      jsonResult(
        await request3F('vault_save', {
          params
        })
      )
    )
);

server.tool(
  'threef_vault_delete',
  'Delete a saved credential from 3F.Browser DPAPI vault by id or exact origin.',
  {
    id: z.string().optional(),
    origin: z.string().optional()
  },
  async ({ id, origin }) =>
    runTool(async () =>
      jsonResult(
        await request3F('vault_delete', {
          params: { id, origin }
        })
      )
    )
);

server.tool(
  'threef_vault_totp',
  'Compute the live 6-digit RFC 6238 TOTP code for a saved credential without exposing the underlying secret.',
  {
    id: z.string().optional(),
    label: z.string().optional(),
    origin: z.string().optional()
  },
  async ({ id, label, origin }) =>
    runTool(async () =>
      jsonResult(
        await request3F('vault_totp', {
          params: { id, label, origin }
        })
      )
    )
);

server.tool(
  'threef_auto_login',
  'Automatically attach passkey authenticator and fill saved DPAPI credentials (+ live TOTP if present) on the current login page without exposing secrets to the AI context. Stops and reports needsManualVerification if a CAPTCHA/anti-bot widget is present.',
  {
    tabId: z.string().optional(),
    id: z.string().optional().describe('Optional explicit credential id'),
    label: z.string().optional().describe('Optional explicit credential label'),
    submit: z.boolean().optional().default(true).describe('Submit form if no CAPTCHA is present'),
    enablePasskey: z.boolean().optional().default(true).describe('Attach built-in passkey authenticator for this site')
  },
  async ({ tabId, id, label, submit, enablePasskey }) =>
    runTool(async () =>
      jsonResult(
        await request3F('auto_login', {
          tabId,
          params: { id, label, submit, enablePasskey }
        })
      )
    )
);

async function main() {
  const transport = new StdioServerTransport();
  await server.connect(transport);
}

main().catch((err) => {
  console.error('[3f-browser-mcp] fatal:', err);
  process.exit(1);
});
