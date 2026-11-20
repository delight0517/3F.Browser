using System.Text.Json;

namespace _3F.Browser.Modules.FocusFense;

internal static class YoutubeBudgetPageContract
{
	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

	internal static string Serialize(YoutubeBudgetSyncClient.BudgetSnapshot snapshot)
	{
		return JsonSerializer.Serialize(snapshot, JsonOptions);
	}
}
