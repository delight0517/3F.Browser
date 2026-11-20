namespace _3F.Browser.Modules.FocusFense;

internal sealed record FocusFenseDnrCondition(string[] ResourceTypes, string[]? RequestDomains = null, string? RegexFilter = null);
