# 3F.Browser Universal MCP Server (`threef-browser-mcp`)

Open-source **Model Context Protocol (MCP)** server enabling any AI agent (Antigravity, Claude Code, Claude Desktop, OpenAI Codex, Cursor, Windsurf, Cline, OnlyChat, OpenClaw, etc.) to control the user's **3F.Browser** over its authenticated local Windows Named Pipe (`\\.\pipe\3F.Browser.OnlyChat.v1`), including **built-in WebAuthn Passkeys** and a **Windows DPAPI-encrypted login vault**.

## Features

- **Full Browser & Tab Automation**: `threef_status`, `threef_new_tab`, `threef_switch_tab`, `threef_close_tab`, `threef_navigate`, `threef_back`, `threef_forward`, `threef_reload`, `threef_wait`
- **Visual & DOM Inspection**: `threef_screenshot` (native MCP PNG/JPEG images, including full-page capture), `threef_aria` (compact `[3f-agent-N]` action handles), `threef_read`, `threef_eval`, `threef_cdp` (raw Chrome DevTools Protocol), `threef_cookies`
- **Trusted Input Actions**: `threef_act` (`click`, `click_cdp`, `click_xy`, `hover`, `focus`, `clear`, `type`, `fill`, `select`, `upload`, `scroll`, `press`)
- **Built-in Passkey (WebAuthn / CTAP2) Authenticator**:
  - `threef_passkey_enable` attaches a virtual CTAP2 internal authenticator (`hasResidentKey: true`, `hasUserVerification: true`, `isUserVerified: true`) and preloads saved passkeys.
  - `threef_passkey_sync` persists newly registered or updated passkeys (private keys encrypted with Windows DPAPI in `%LOCALAPPDATA%\3F\Vault\passkeys.dpapi`).
  - `threef_passkey_list` / `threef_passkey_delete` manage stored passkeys without ever exposing private keys to AI contexts.
- **Built-in Encrypted Login Vault + TOTP 2FA**:
  - `threef_vault_save`, `threef_vault_list`, `threef_vault_delete`, `threef_vault_totp`
  - `threef_auto_login` automatically attaches passkey support, fills username/password/live RFC 6238 TOTP inside 3F.Browser without leaking secrets to the LLM, and stops with `needsManualVerification: true` if a CAPTCHA widget is detected.

## Setup

```powershell
cd "C:\Users\delig\Desktop\app dev\3F.Browser\tools\threef-mcp"
npm install
npm run install-agents
```

## Generic MCP Client Configuration

```json
{
  "mcpServers": {
    "3f-browser": {
      "command": "node",
      "args": [
        "C:\\Users\\delig\\Desktop\\app dev\\3F.Browser\\tools\\threef-mcp\\src\\server.js"
      ]
    }
  }
}
```

## Environment Overrides

- `THREEF_DATA_ROOT`: Override 3F data directory (default `%LOCALAPPDATA%\3F`)
- `THREEF_PIPE_PATH`: Override named pipe path (default read from `Integrations\OnlyChat.endpoint.json`)
- `THREEF_TOKEN_PATH`: Override bridge token path (default `Integrations\OnlyChat.token`)
