using System.Collections.Generic;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed record BrowserControlStatus(string FocusFenseStatus, bool FocusFenseConnected, string RulesRevision, IReadOnlyList<BrowserControlSnapshot> Tabs);
