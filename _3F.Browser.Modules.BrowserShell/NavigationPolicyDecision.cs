using System;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed record NavigationPolicyDecision(NavigationPolicyAction Action, string? Message = null, Uri? Replacement = null);
