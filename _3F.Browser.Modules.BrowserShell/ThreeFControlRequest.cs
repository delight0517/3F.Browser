namespace _3F.Browser.Modules.BrowserShell;

internal sealed record ThreeFControlRequest(int Version, string Token, string Operation, string? Url = null, string? Action = null, string? TabId = null);
