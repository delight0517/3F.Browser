using System.Collections.Generic;

namespace _3F.Browser.Modules.Extensions;

internal sealed record ExtensionCandidate(string Name, string Version, int ManifestVersion, string SourceHash, IReadOnlyList<string> Permissions, IReadOnlyList<string> HostPermissions);
