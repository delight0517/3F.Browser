# 3F.Browser

**3F.Browser** is an open-source Windows Chromium browser (`.NET 8` + `CefSharp`) built with native **FocusFense** distraction/safety enforcement, an **authenticated local AI control server**, a **built-in WebAuthn/CTAP2 Passkey authenticator**, a **Windows DPAPI-encrypted Login + TOTP 2FA Vault**, and a universal **Model Context Protocol (MCP)** server (`tools/threef-mcp`) so any AI agent can safely drive the browser.

---

## Key Features

- **Universal AI Agent Control via MCP (`tools/threef-mcp`)**:
  - Works out of the box with **Antigravity**, **Claude Code**, **Claude Desktop**, **OpenAI Codex**, **Cursor**, **OnlyChat**, **Secom**, and any stdio MCP client.
  - Exposes 27 MCP tools for tab management, navigation, screenshots (`Page.captureScreenshot`), compact ARIA trees (`[3f-agent-N]` handles), trusted CDP mouse/keyboard actions (`click_cdp`, `click_xy`, `press`), JS evaluation, cookies, and raw CDP commands.
- **Built-in Passkeys (WebAuthn / CTAP2) & DPAPI Encrypted Login Vault (`ThreeFAuthVault`)**:
  - Encrypts Passkey private keys, passwords, and RFC 6238 Base32 TOTP secrets locally using Windows DPAPI (`CryptProtectData` / `CryptUnprotectData`, CurrentUser scope).
  - Secrets never leave `3F.Browser` or leak into LLM context (`threef_passkey_list` and `threef_vault_list` return metadata only).
  - `threef_auto_login` attaches the virtual CTAP2 authenticator, fills credentials + live 6-digit TOTP, and stops with `needsManualVerification: true` if a CAPTCHA widget is present.
- **FocusFense Integration**:
  - Integrates with [FocusFense](https://github.com/delight0517/FocusFense-Source) rule enforcement (domain filtering, SafeSearch, YouTube/Webtoon budgets, Chrome DNR rules) even during AI-driven navigation.

---

## Quick Start

### 1. Build 3F.Browser (Windows, .NET 8 SDK)

> Note: `3F.Browser.csproj` references `CefSharp` assemblies (`CefSharp.dll`, `CefSharp.WinForms.dll`, `CefSharp.Core.dll`, `CefSharp.Core.Runtime.dll`). Point the `<HintPath>` entries in `3F.Browser.csproj` to your local CefSharp 154+ binaries or NuGet package restore directory before building.

```powershell
dotnet build 3F.Browser.csproj -c Release
```

### 2. Run the Universal MCP Server

```powershell
cd tools/threef-mcp
npm install
npm run install-agents
```

See [tools/threef-mcp/README.md](tools/threef-mcp/README.md) for generic MCP client JSON config and environment overrides.

---

## 한국어 안내

**3F.Browser**는 `.NET 8` 및 `CefSharp` 기반의 오픈소스 Windows 크로미움 브라우저로, **FocusFense** 차단/집중 보호 연동, **모든 AI 에이전트용 범용 MCP 서버(`tools/threef-mcp`)**, **내장 WebAuthn 패스키 인증기**, **Windows DPAPI 암호화 로그인/TOTP 금고**를 통합 제공합니다.

- MCP 서버 설치: `cd tools/threef-mcp && npm install && npm run install-agents`
- 지원 클라이언트: Antigravity, Claude Code, Claude Desktop, Codex, Cursor, OnlyChat, Secom 등 모든 표준 MCP 에이전트
- 라이선스: MIT License ([LICENSE](LICENSE))
