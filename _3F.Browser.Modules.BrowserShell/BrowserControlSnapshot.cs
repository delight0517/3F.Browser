namespace _3F.Browser.Modules.BrowserShell;

internal sealed record BrowserControlSnapshot(int Index, string Title, string Url, bool Active, string TabId, bool AgentOwned);
