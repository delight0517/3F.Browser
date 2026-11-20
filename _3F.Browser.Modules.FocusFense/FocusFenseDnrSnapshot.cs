using System.Collections.Generic;

namespace _3F.Browser.Modules.FocusFense;

internal sealed record FocusFenseDnrSnapshot(string Revision, bool SnapshotFresh, bool? ProtectionEnabled, IReadOnlyList<FocusFenseDnrRule> Rules, string PolicyHash);
