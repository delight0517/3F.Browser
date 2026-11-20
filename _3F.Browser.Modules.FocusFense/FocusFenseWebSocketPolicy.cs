using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace _3F.Browser.Modules.FocusFense;

internal static class FocusFenseWebSocketPolicy
{
	internal const int ApiVersion = 1;

	internal const int MaximumDynamicRules = 30000;

	internal const int MaximumRegexRules = 1000;

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

	internal static FocusFenseDnrSnapshot BuildSnapshot(IEnumerable<string> blockedDomains, string revision, bool? protectionEnabled, bool snapshotFresh)
	{
		FocusFenseDnrRule[] rules;
		if (!snapshotFresh || !protectionEnabled.HasValue)
		{
			rules = new FocusFenseDnrRule[1] { BlockAllWebSockets() };
		}
		else if (protectionEnabled == false)
		{
			rules = Array.Empty<FocusFenseDnrRule>();
		}
		else
		{
			List<FocusFenseDnrRule> list = new List<FocusFenseDnrRule>();
			int num = 0;
			foreach (string blockedDomain in blockedDomains)
			{
				string text = FocusFenseRuleAdapter.NormalizeDomain(blockedDomain);
				if (text.Length == 0)
				{
					continue;
				}
				int id = list.Count + 1;
				if (text.Contains('*'))
				{
					num++;
					if (num > 1000)
					{
						rules = new FocusFenseDnrRule[1] { BlockAllWebSockets() };
						goto IL_015a;
					}
					list.Add(new FocusFenseDnrRule(id, new FocusFenseDnrAction("block"), new FocusFenseDnrCondition(new string[1] { "websocket" }, null, BuildWildcardUrlRegex(text))));
				}
				else
				{
					list.Add(new FocusFenseDnrRule(id, new FocusFenseDnrAction("block"), new FocusFenseDnrCondition(new string[1] { "websocket" }, new string[1] { text })));
				}
				if (list.Count <= 30000)
				{
					continue;
				}
				rules = new FocusFenseDnrRule[1] { BlockAllWebSockets() };
				goto IL_015a;
			}
			rules = list.ToArray();
		}
		goto IL_015a;
		IL_015a:
		string policyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(SerializeRules(rules))));
		return new FocusFenseDnrSnapshot(revision ?? "", snapshotFresh, protectionEnabled, rules, policyHash);
	}

	internal static string SerializeRules(IReadOnlyList<FocusFenseDnrRule> rules)
	{
		return JsonSerializer.Serialize(rules, JsonOptions);
	}

	internal static string SerializePolicy(FocusFenseDnrSnapshot snapshot)
	{
		return JsonSerializer.Serialize(new
		{
			rules = snapshot.Rules,
			revision = snapshot.Revision,
			policyHash = snapshot.PolicyHash
		}, JsonOptions);
	}

	private static FocusFenseDnrRule BlockAllWebSockets()
	{
		return new FocusFenseDnrRule(1, new FocusFenseDnrAction("block"), new FocusFenseDnrCondition(new string[1] { "websocket" }, null, "^wss?://"));
	}

	private static string BuildWildcardUrlRegex(string domain)
	{
		string[] array = domain.Split('.');
		int num = Array.FindIndex(array, (string label) => label.Contains('*'));
		if (num < 0 || array.Skip(num + 1).Any((string label) => label.Contains('*')))
		{
			return "^wss?://";
		}
		string text = string.Join("\\.", array.Select((string label) => Regex.Escape(label).Replace("\\*", "[a-z0-9-]*", StringComparison.OrdinalIgnoreCase)));
		return "^wss?://(?:[a-z0-9-]+\\.)*" + text + "(?::[0-9]+)?/";
	}
}
