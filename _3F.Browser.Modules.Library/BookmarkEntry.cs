using System;

namespace _3F.Browser.Modules.Library;

internal sealed record BookmarkEntry(string Title, string Url, DateTimeOffset AddedAt);
