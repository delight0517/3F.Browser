using System;

namespace _3F.Browser.Modules.Library;

internal sealed record HistoryEntry(string Title, string Url, DateTimeOffset VisitedAt);
