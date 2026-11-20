using System;

namespace _3F.Browser.Modules.Permissions;

internal sealed record SitePermissionEntry(string Origin, string Permission, SitePermissionChoice Choice, DateTimeOffset UpdatedAt);
