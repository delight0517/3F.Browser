using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace _3F.Browser.Modules.FocusFense;

internal sealed class FocusFenseRuleAdapter : IFocusFensePolicy, IDisposable, IAsyncDisposable
{
	internal const string FocusFenseBrowserId = "3f";

	private readonly Timer _timer;

	private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();

	private readonly Task _initialRefreshTask;

	private readonly Func<CancellationToken, Task<string>>? _snapshotReader;

	private readonly Func<string, int, Task<bool>>? _acknowledgementSender;

	private readonly Func<string, string, int, Task<bool>>? _navigationDecisionSender;

	private readonly bool _acknowledgeReceipt;

	private readonly object _refreshGate = new object();

	private readonly object _gate = new object();

	private string[] _domains = Array.Empty<string>();

	private HashSet<string> _exactDomainRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private HashSet<IPAddress> _ipDomainRules = new HashSet<IPAddress>();

	private string[] _wildcardDomainRules = Array.Empty<string>();

	private string[] _keywords = Array.Empty<string>();

	private WildcardBlockRule[] _wildcardRules = Array.Empty<WildcardBlockRule>();

	private readonly List<(WildcardBlockRule Rule, DateTimeOffset AddedAtUtc)> _localOptimisticWildcardRules = new List<(WildcardBlockRule Rule, DateTimeOffset AddedAtUtc)>();

	private string[] _youtubeStatsExemptTitleKeywords = Array.Empty<string>();

	private HashSet<string> _blockedYoutubeVideos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private HashSet<string> _blockedYoutubeHandles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private HashSet<string> _blockedYoutubeChannels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private DateTimeOffset _updatedAt = DateTimeOffset.MinValue;

	private DateTimeOffset _snapshotReadAt = DateTimeOffset.MinValue;

	private bool? _protectionEnabled;

	private bool _forceSafeSearch;

	private bool _hideSerp;

	private bool _hideYoutubeResults;

	private bool _hideYoutubeHomeFeed;

	private string _revision = "unavailable";

	private int _port;

	private int _refreshing;

	private int _disposed;

	private int _navigationReportInFlight;

	private DateTimeOffset _lastNavigationReportAt = DateTimeOffset.MinValue;

	private bool _deliveryReceiptApplied;

	private Task _refreshTask = Task.CompletedTask;

	private Task _disposeTask = Task.CompletedTask;

	public bool HasSnapshot
	{
		get
		{
			lock (_gate)
			{
				return _updatedAt != DateTimeOffset.MinValue;
			}
		}
	}

	public string RulesRevision
	{
		get
		{
			lock (_gate)
			{
				return _revision;
			}
		}
	}

	internal int LocalApiPort
	{
		get
		{
			lock (_gate)
			{
				int port = _port;
				return (port >= 17361 && port <= 17372) ? _port : 0;
			}
		}
	}

	public string Status { get; private set; } = "FocusFense · reading rules";


	public bool ForceSafeSearch
	{
		get
		{
			lock (_gate)
			{
				return _forceSafeSearch;
			}
		}
	}

	public bool HideSerp
	{
		get
		{
			lock (_gate)
			{
				return _hideSerp;
			}
		}
	}

	public bool HideYoutubeResults
	{
		get
		{
			lock (_gate)
			{
				return _hideYoutubeResults;
			}
		}
	}

	public bool HideYoutubeHomeFeed
	{
		get
		{
			lock (_gate)
			{
				return _hideYoutubeHomeFeed;
			}
		}
	}

	public bool DeliveryReceiptApplied
	{
		get
		{
			lock (_gate)
			{
				return _deliveryReceiptApplied;
			}
		}
	}

	internal bool ProtectionEnabled
	{
		get
		{
			lock (_gate)
			{
				return _protectionEnabled.GetValueOrDefault() && _snapshotReadAt != DateTimeOffset.MinValue && DateTimeOffset.UtcNow - _snapshotReadAt <= TimeSpan.FromSeconds(90.0);
			}
		}
	}

	internal int YoutubeBlockCount
	{
		get
		{
			lock (_gate)
			{
				return _blockedYoutubeVideos.Count + _blockedYoutubeHandles.Count + _blockedYoutubeChannels.Count;
			}
		}
	}

	internal IReadOnlyList<WildcardBlockRule> WildcardRules
	{
		get
		{
			lock (_gate)
			{
				return GetActiveWildcardRulesLocked();
			}
		}
	}

		internal void ReplaceLocalWildcardRule(WildcardBlockRule oldRule, WildcardBlockRule newRule)
	{
		if (oldRule == null || newRule == null) return;
		lock (_gate)
		{
			_wildcardRules = _wildcardRules.Where((WildcardBlockRule rule) => !string.Equals(rule.RawKeyword, oldRule.RawKeyword, StringComparison.OrdinalIgnoreCase)).ToArray();
			_localOptimisticWildcardRules.RemoveAll(((WildcardBlockRule Rule, DateTimeOffset AddedAtUtc) item) => string.Equals(item.Rule.RawKeyword, oldRule.RawKeyword, StringComparison.OrdinalIgnoreCase) || string.Equals(item.Rule.RawKeyword, newRule.RawKeyword, StringComparison.OrdinalIgnoreCase));
			if (!_wildcardRules.Any((WildcardBlockRule rule) => string.Equals(rule.RawKeyword, newRule.RawKeyword, StringComparison.OrdinalIgnoreCase))) _localOptimisticWildcardRules.Add((newRule, DateTimeOffset.UtcNow));
		}
		RaiseStatusChanged();
	}

	internal void AddLocalWildcardRule(WildcardBlockRule rule)
	{
		if (rule == null)
		{
			return;
		}
		lock (_gate)
		{
			bool exists = _wildcardRules.Any((WildcardBlockRule existing) => string.Equals(existing.RawKeyword, rule.RawKeyword, StringComparison.OrdinalIgnoreCase))
				|| _localOptimisticWildcardRules.Any(((WildcardBlockRule Rule, DateTimeOffset AddedAtUtc) item) => string.Equals(item.Rule.RawKeyword, rule.RawKeyword, StringComparison.OrdinalIgnoreCase));
			if (!exists)
			{
				_localOptimisticWildcardRules.Add((rule, DateTimeOffset.UtcNow));
			}
		}
		RaiseStatusChanged();
	}

	internal bool IsHistoryHidden(string? title, string? url)
	{
		WildcardBlockRule[] active;
		lock (_gate)
		{
			active = GetActiveWildcardRulesLocked();
		}
		foreach (WildcardBlockRule rule in active)
		{
			if ((rule.MatchTitle && rule.MatchesTitle(title)) || (rule.MatchUrl && rule.MatchesUrl(url)))
			{
				return true;
			}
		}
		return false;
	}

	private WildcardBlockRule[] GetActiveWildcardRulesLocked()
	{
		if (_localOptimisticWildcardRules.Count == 0)
		{
			return _wildcardRules;
		}
		DateTimeOffset cutoff = DateTimeOffset.UtcNow.AddMinutes(-2.0);
		_localOptimisticWildcardRules.RemoveAll(((WildcardBlockRule Rule, DateTimeOffset AddedAtUtc) item) =>
			item.AddedAtUtc < cutoff
			|| _wildcardRules.Any((WildcardBlockRule serverRule) => string.Equals(serverRule.RawKeyword, item.Rule.RawKeyword, StringComparison.OrdinalIgnoreCase)));
		if (_localOptimisticWildcardRules.Count == 0)
		{
			return _wildcardRules;
		}
		return _wildcardRules
			.Concat(_localOptimisticWildcardRules.Select(((WildcardBlockRule Rule, DateTimeOffset AddedAtUtc) item) => item.Rule))
			.DistinctBy((WildcardBlockRule rule) => rule.RawKeyword, StringComparer.OrdinalIgnoreCase)
			.ToArray();
	}

	private bool IsWildcardUrlBlockedLocked(Uri uri)
	{
		foreach (WildcardBlockRule rule in GetActiveWildcardRulesLocked())
		{
			if (rule.MatchUrl && rule.MatchesUrl(uri))
			{
				return true;
			}
		}
		return false;
	}

	private readonly FocusFenseRuleStore? _store;

	internal Task InitialRefreshTask => _initialRefreshTask;

	public event Action<string>? StatusChanged;

	public FocusFenseRuleAdapter(bool autoRefresh = true, Func<CancellationToken, Task<string>>? snapshotReader = null, Func<string, int, Task<bool>>? acknowledgementSender = null, bool acknowledgeReceipt = true, Func<string, string, int, Task<bool>>? navigationDecisionSender = null)
	{
		_snapshotReader = snapshotReader;
		// Injected readers (tests) never touch the on-disk store.
		_store = snapshotReader == null ? FocusFenseRuleStore.CreateDefault() : null;
		_acknowledgementSender = acknowledgementSender;
		_navigationDecisionSender = navigationDecisionSender;
		_acknowledgeReceipt = acknowledgeReceipt;
		_timer = new Timer(OnTimer, null, -1, -1);
		_initialRefreshTask = (autoRefresh ? RefreshAsync() : Task.CompletedTask);
		if (autoRefresh)
		{
			_timer.Change(20000, 20000);
		}
	}

	internal async Task<bool> ReportNavigationDecisionAsync(string decision)
	{
		bool flag;
		switch (decision)
		{
		case "allowed":
		case "blocked":
		case "rewritten":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (!flag || Interlocked.CompareExchange(ref _navigationReportInFlight, 1, 0) != 0)
		{
			return false;
		}
		try
		{
			string revision;
			int port;
			lock (_gate)
			{
				DateTimeOffset utcNow = DateTimeOffset.UtcNow;
				if (utcNow - _lastNavigationReportAt < TimeSpan.FromMilliseconds(300.0))
				{
					return false;
				}
				_lastNavigationReportAt = utcNow;
				revision = _revision;
				port = _port;
			}
			flag = !Regex.IsMatch(revision, "^[a-f0-9]{64}$", RegexOptions.CultureInvariant);
			if (!flag)
			{
				bool flag2 = ((port < 17361 || port > 17372) ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				return false;
			}
			if (_navigationDecisionSender != null)
			{
				return await _navigationDecisionSender(decision, revision, port).ConfigureAwait(continueOnCapturedContext: false);
			}
			using SocketsHttpHandler handler = new SocketsHttpHandler
			{
				UseProxy = false,
				ConnectTimeout = TimeSpan.FromSeconds(1.0)
			};
			using HttpClient client = new HttpClient(handler)
			{
				Timeout = TimeSpan.FromSeconds(2.0)
			};
			using HttpResponseMessage httpResponseMessage = await client.PostAsJsonAsync($"http://127.0.0.1:{port}/browser/3f/navigation-decision?browser=3f", new
			{
				browser = "3f",
				revision = revision,
				decision = decision
			}, _lifetime.Token).ConfigureAwait(continueOnCapturedContext: false);
			return httpResponseMessage.IsSuccessStatusCode;
		}
		catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
		{
			return false;
		}
		catch
		{
			return false;
		}
		finally
		{
			Volatile.Write(ref _navigationReportInFlight, 0);
		}
	}

	internal FocusFenseDnrSnapshot CreateFocusFenseDnrSnapshot()
	{
		lock (_gate)
		{
			bool snapshotFresh = _snapshotReadAt != DateTimeOffset.MinValue && DateTimeOffset.UtcNow - _snapshotReadAt <= TimeSpan.FromSeconds(90.0);
			return FocusFenseWebSocketPolicy.BuildSnapshot(_domains, _revision, _protectionEnabled, snapshotFresh);
		}
	}

	internal string? GetFirstBlockedDomainForQa()
	{
		lock (_gate)
		{
			return _domains.Select(NormalizeDomain).FirstOrDefault((string domain) => domain.Length > 0 && !domain.Contains('*', StringComparison.Ordinal) && Uri.CheckHostName(domain) == UriHostNameType.Dns);
		}
	}

	public bool IsBlocked(Uri uri)
	{
		bool flag;
		switch (uri.Scheme)
		{
		case "http":
		case "https":
		case "ws":
		case "wss":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (!flag)
		{
			return false;
		}
		bool flag2;
		lock (_gate)
		{
			bool? protectionEnabled = _protectionEnabled;
			flag2 = false;
			string[] array;
			if (protectionEnabled == flag2)
			{
				flag2 = false;
			}
			else
			{
				protectionEnabled = _protectionEnabled;
				if (!protectionEnabled.HasValue)
				{
					// Do not block all websites if FocusFense CLI/rules snapshot is unavailable
					// (e.g. Steam distribution or FocusFense HTTP 500 with no local cache).
					flag2 = false;
				}
				else
				{
					// Fail-open to last known rules: if FocusFense hangs or port 17361 is busy,
					// keep existing blocking rules instead of disconnecting the user from the entire internet!
					if (!uri.IdnHost.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) && !uri.IdnHost.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase))
					{
						goto IL_01a5;
					}
					array = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
					string text = HttpUtility.ParseQueryString(uri.Query).Get("v");
					if (!string.IsNullOrWhiteSpace(text) && _blockedYoutubeVideos.Contains(text))
					{
						flag2 = true;
					}
					else
					{
						if (array.Length == 0 || !array[0].StartsWith('@'))
						{
							goto IL_0177;
						}
						HashSet<string> blockedYoutubeHandles = _blockedYoutubeHandles;
						string text2 = array[0];
						if (!blockedYoutubeHandles.Contains(text2.Substring(1, text2.Length - 1)))
						{
							goto IL_0177;
						}
						flag2 = true;
					}
				}
			}
			goto end_IL_004f;
			IL_0177:
			if (array.Length <= 1 || !array[0].Equals("channel", StringComparison.OrdinalIgnoreCase) || !_blockedYoutubeChannels.Contains(array[1]))
			{
				goto IL_01a5;
			}
			flag2 = true;
			goto end_IL_004f;
			IL_01a5:
			string host = uri.IdnHost.TrimEnd('.');
			flag2 = IsDomainBlocked(host) || IsWildcardUrlBlockedLocked(uri);
			end_IL_004f:;
		}
		return flag2;
	}

	public bool TryApplySearchPolicy(Uri uri, out Uri? replacement)
	{
		replacement = null;
		if (!TryGetSearchEngine(uri, out string engine))
		{
			return false;
		}
		bool flag;
		lock (_gate)
		{
			bool? protectionEnabled = _protectionEnabled;
			flag = false;
			if (protectionEnabled == flag)
			{
				flag = false;
				goto IL_00b4;
			}
			protectionEnabled = _protectionEnabled;
			if (!protectionEnabled.HasValue)
			{
				flag = false;
				goto IL_00b4;
			}
			if (!_forceSafeSearch)
			{
				flag = false;
				goto IL_00b4;
			}
		}
		replacement = CreateSafeSearchUri(uri, engine);
		return false;
		IL_00b4:
		return flag;
	}

	internal static Uri? CreateSafeSearchUri(Uri uri, string engine)
	{
		if (engine == "bing")
		{
			if (!uri.IdnHost.Equals("strict.bing.com", StringComparison.OrdinalIgnoreCase))
			{
				return new UriBuilder(uri)
				{
					Host = "strict.bing.com"
				}.Uri;
			}
			return null;
		}
		NameValueCollection nameValueCollection = HttpUtility.ParseQueryString(uri.Query);
		string text = ((engine == "google") ? "safe" : ((!(engine == "duckduckgo")) ? null : "kp"));
		string text2 = text;
		text = ((engine == "google") ? "active" : ((!(engine == "duckduckgo")) ? null : "1"));
		string text3 = text;
		if (text2 == null || text3 == null || string.Equals(nameValueCollection[text2], text3, StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		nameValueCollection[text2] = text3;
		return new UriBuilder(uri)
		{
			Query = (nameValueCollection.ToString() ?? string.Empty)
		}.Uri;
	}

	public bool IsSuppressedResultsPage(Uri uri)
	{
		return false;
	}

	internal GoogleSearchEarlyPolicy CreateEarlySearchPolicy(Uri uri, bool searchResultScanningEnabled, bool youtubeFeedScanningEnabled, bool hideYoutubeResultsWhenBudgetExceeded = false)
	{
		lock (_gate)
		{
			DateTimeOffset expiresAt = (_snapshotReadAt == DateTimeOffset.MinValue) ? DateTimeOffset.UtcNow.AddSeconds(90.0) : _snapshotReadAt.AddSeconds(90.0);
			return new GoogleSearchEarlyPolicy(CreateResultFilterScript(uri, searchResultScanningEnabled, youtubeFeedScanningEnabled, hideYoutubeResultsWhenBudgetExceeded), expiresAt);
		}
	}

	internal bool SetYoutubeStatsExemptTitleKeywords(IEnumerable<string> keywords)
	{
		string[] array = keywords.Select((string value) => value?.Normalize(NormalizationForm.FormKC).Trim() ?? "").Where(delegate(string value)
		{
			int length = value.Length;
			return length >= 2 && length <= 120;
		}).Distinct<string>(StringComparer.OrdinalIgnoreCase)
			.Take(100)
			.ToArray();
		lock (_gate)
		{
			if (_youtubeStatsExemptTitleKeywords.SequenceEqual<string>(array, StringComparer.OrdinalIgnoreCase))
			{
				return false;
			}
			_youtubeStatsExemptTitleKeywords = array;
			return true;
		}
	}

	internal string? CreateResultFilterScript(Uri uri, bool searchResultScanningEnabled = true, bool youtubeFeedScanningEnabled = true, bool hideYoutubeResultsWhenBudgetExceeded = false)
	{
		lock (_gate)
		{
			if (!_protectionEnabled.GetValueOrDefault() || _snapshotReadAt == DateTimeOffset.MinValue || DateTimeOffset.UtcNow - _snapshotReadAt > TimeSpan.FromSeconds(90.0))
			{
				return null;
			}
			string text = uri.IdnHost.ToLowerInvariant();
			bool flag = text == "youtube.com" || text.EndsWith(".youtube.com", StringComparison.Ordinal);
			string absolutePath = uri.AbsolutePath;
			bool flag2 = flag && absolutePath.Equals("/results", StringComparison.OrdinalIgnoreCase);
			bool flag3 = flag;
			if (flag3)
			{
				bool flag4 = ((absolutePath == "/" || (absolutePath != null && absolutePath.Length == 0)) ? true : false);
				flag3 = flag4;
			}
			bool flag5 = flag3;
			bool flag6 = !flag && IsSearchResultsUri(uri);
			if (!flag && !flag6)
			{
				return null;
			}
			WildcardBlockRule[] activeWildcardRules = GetActiveWildcardRulesLocked();
			bool flag7 = flag && (_domains.Length != 0 || _keywords.Length != 0 || activeWildcardRules.Length != 0 || _blockedYoutubeVideos.Count > 0 || _blockedYoutubeHandles.Count > 0 || _blockedYoutubeChannels.Count > 0);
			bool flag8 = flag7 || (youtubeFeedScanningEnabled && ((flag2 && _hideYoutubeResults) || (flag5 && _hideYoutubeHomeFeed))) || (flag2 && (hideYoutubeResultsWhenBudgetExceeded || _youtubeStatsExemptTitleKeywords.Length != 0));
			bool flag9 = searchResultScanningEnabled && flag6 && (_hideSerp || _domains.Length != 0 || _keywords.Length != 0 || activeWildcardRules.Length != 0);
			if (!flag8 && !flag9)
			{
				return null;
			}
			string wildcardRevisionSuffix = activeWildcardRules.Length == 0
				? string.Empty
				: ":wc:" + string.Join(",", activeWildcardRules.Select((WildcardBlockRule rule) => rule.RawKeyword));
			return FocusFenseResultFilter.CreateScript(JsonSerializer.Serialize(new
			{
				revision = _revision,
				filterRevision = _revision + ":yt-exempt:" + string.Join("|", _youtubeStatsExemptTitleKeywords) + ":hide-after-budget:" + (hideYoutubeResultsWhenBudgetExceeded ? "1" : "0") + wildcardRevisionSuffix,
				domains = _domains,
				keywords = _keywords,
				wildcardRules = activeWildcardRules.Select((WildcardBlockRule rule) => new
				{
					pattern = rule.Pattern,
					matchTitle = rule.MatchTitle,
					matchUrl = rule.MatchUrl
				}).ToArray(),
				statisticsExemptTitleKeywords = _youtubeStatsExemptTitleKeywords,
				videoIds = _blockedYoutubeVideos,
				handles = _blockedYoutubeHandles,
				channelIds = _blockedYoutubeChannels,
				youtubeCardRules = (flag8 && flag7),
				youtubeResults = (flag8 && flag2 && _hideYoutubeResults),
				youtubeHome = (flag8 && flag5 && _hideYoutubeHomeFeed),
				hideYoutubeResultsWhenBudgetExceeded = (flag8 && flag2 && hideYoutubeResultsWhenBudgetExceeded),
				searchResults = flag9
			}));
		}
	}

	private bool IsDomainBlocked(string host)
	{
		host = host.TrimEnd('.').Trim('[', ']');
		if (_exactDomainRules.Contains(host))
		{
			return true;
		}
		if (IPAddress.TryParse(host, out IPAddress address))
		{
			return _ipDomainRules.Contains(address);
		}
		int num = host.IndexOf('.');
		while (num >= 0 && num + 1 < host.Length)
		{
			HashSet<string> exactDomainRules = _exactDomainRules;
			string text = host;
			int num2 = num + 1;
			if (exactDomainRules.Contains(text.Substring(num2, text.Length - num2)))
			{
				return true;
			}
			num = host.IndexOf('.', num + 1);
		}
		string[] wildcardDomainRules = _wildcardDomainRules;
		foreach (string pattern in wildcardDomainRules)
		{
			if (HostMatches(host, pattern))
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsSearchResultsUri(Uri uri)
	{
		string text;
		if (!uri.IdnHost.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
		{
			text = uri.IdnHost;
		}
		else
		{
			string idnHost = uri.IdnHost;
			text = idnHost.Substring(4, idnHost.Length - 4);
		}
		string text2 = text;
		bool num = uri.AbsolutePath.Equals("/search", StringComparison.OrdinalIgnoreCase);
		bool flag = text2.Equals("google.com", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(text2, "^google\\.(?:[a-z]{2}|co\\.[a-z]{2}|com\\.[a-z]{2})$", RegexOptions.IgnoreCase);
		if (!num || (!flag && !text2.Equals("bing.com", StringComparison.OrdinalIgnoreCase) && !text2.Equals("strict.bing.com", StringComparison.OrdinalIgnoreCase) && !text2.Equals("duckduckgo.com", StringComparison.OrdinalIgnoreCase)))
		{
			if (text2.Equals("duckduckgo.com", StringComparison.OrdinalIgnoreCase))
			{
				return uri.Query.Contains("q=", StringComparison.OrdinalIgnoreCase);
			}
			return false;
		}
		return true;
	}

	internal Task RefreshNowAsync()
	{
		return RefreshAsync();
	}

	private async void OnTimer(object? state)
	{
		try
		{
			await RefreshAsync().ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (Exception ex)
		{
			lock (_gate)
			{
				Status = "FocusFense · refresh failed (" + ex.GetType().Name + "); web navigation held";
			}
			RaiseStatusChanged();
		}
	}

	internal bool HasMatchingDomainRuleProbe()
	{
		Uri uri = CreateMatchingDomainRuleProbeUri(Uri.UriSchemeHttps);
		if ((object)uri == null)
		{
			return false;
		}
		string idnHost = uri.IdnHost;
		Uri uri2 = new UriBuilder(Uri.UriSchemeHttp, idnHost)
		{
			Path = "/vpn-probe"
		}.Uri;
		Uri uri3 = new UriBuilder(uri)
		{
			Port = 8443,
			UserName = "probe-user"
		}.Uri;
		Uri uri4 = new UriBuilder(uri)
		{
			Scheme = "wss",
			Port = 443
		}.Uri;
		Uri uri5 = new UriBuilder(uri)
		{
			Host = idnHost + "."
		}.Uri;
		List<Uri> list = new List<Uri> { uri, uri2, uri3, uri4, uri5 };
		if (!IPAddress.TryParse(idnHost, out IPAddress _))
		{
			list.Add(new UriBuilder(uri)
			{
				Host = "probe-subdomain." + idnHost
			}.Uri);
		}
		return list.All(IsBlocked);
	}

	internal Uri? CreateMatchingDomainRuleProbeUri(string? scheme = null)
	{
		if (scheme == null)
		{
			scheme = Uri.UriSchemeHttp;
		}
		string text;
		lock (_gate)
		{
			text = _domains.FirstOrDefault();
		}
		if (text != null)
		{
			return new UriBuilder(scheme, text)
			{
				Path = "/vpn-probe"
			}.Uri;
		}
		return null;
	}

	internal bool HasMatchingYoutubeRuleProbe()
	{
		string text;
		lock (_gate)
		{
			text = _blockedYoutubeVideos.FirstOrDefault();
		}
		if (text != null)
		{
			return IsBlocked(new Uri("https://www.youtube.com/watch?v=" + Uri.EscapeDataString(text)));
		}
		return false;
	}

	private static bool TryGetSearchEngine(Uri uri, out string engine)
	{
		string text;
		if (!uri.IdnHost.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
		{
			text = uri.IdnHost.ToLowerInvariant();
		}
		else
		{
			string idnHost = uri.IdnHost;
			text = idnHost.Substring(4, idnHost.Length - 4).ToLowerInvariant();
		}
		string text2 = text;
		string absolutePath = uri.AbsolutePath;
		engine = string.Empty;
		if ((text2 == "google.com" || Regex.IsMatch(text2, "^google\\.(?:[a-z]{2}|co\\.[a-z]{2}|com\\.[a-z]{2})$", RegexOptions.IgnoreCase)) && absolutePath.Equals("/search", StringComparison.OrdinalIgnoreCase))
		{
			engine = "google";
		}
		else
		{
			bool flag;
			switch (text2)
			{
			case "bing.com":
			case "cn.bing.com":
			case "strict.bing.com":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag && absolutePath.Equals("/search", StringComparison.OrdinalIgnoreCase))
			{
				engine = "bing";
			}
			else
			{
				switch (text2)
				{
				case "duckduckgo.com":
				case "duck.com":
				case "safe.duckduckgo.com":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				if (flag && absolutePath == "/")
				{
					engine = "duckduckgo";
				}
				else
				{
					flag = ((text2 == "search.yahoo.com" || text2 == "search.yahoo.co.jp") ? true : false);
					if (flag && absolutePath.StartsWith("/search", StringComparison.OrdinalIgnoreCase))
					{
						engine = "unsupported";
					}
					else
					{
						switch (text2)
						{
						case "search.brave.com":
						case "ecosia.org":
						case "www.ecosia.org":
							flag = true;
							break;
						default:
							flag = false;
							break;
						}
						if (flag && absolutePath.StartsWith("/search", StringComparison.OrdinalIgnoreCase))
						{
							engine = "unsupported";
						}
						else
						{
							flag = ((text2 == "startpage.com" || text2 == "www.startpage.com") ? true : false);
							if (flag && absolutePath.StartsWith("/sp/search", StringComparison.OrdinalIgnoreCase))
							{
								engine = "unsupported";
							}
							else
							{
								flag = ((text2 == "search.naver.com" || text2 == "naver.com") ? true : false);
								if (flag && absolutePath.StartsWith("/search", StringComparison.OrdinalIgnoreCase))
								{
									engine = "unsupported";
								}
								else
								{
									flag = ((text2 == "baidu.com" || text2 == "www.baidu.com") ? true : false);
									if (flag && absolutePath == "/s")
									{
										engine = "unsupported";
									}
									else
									{
										flag = ((text2 == "yandex.com" || text2 == "yandex.ru") ? true : false);
										if (flag && absolutePath.StartsWith("/search", StringComparison.OrdinalIgnoreCase))
										{
											engine = "unsupported";
										}
										else
										{
											flag = ((text2 == "qwant.com" || text2 == "www.qwant.com") ? true : false);
											if (flag && absolutePath.StartsWith("/", StringComparison.Ordinal))
											{
												engine = "unsupported";
											}
											else if (text2 == "search.aol.com" && absolutePath.StartsWith("/", StringComparison.Ordinal))
											{
												engine = "unsupported";
											}
											else
											{
												flag = ((text2 == "ask.com" || text2 == "www.ask.com") ? true : false);
												if (!flag || !absolutePath.StartsWith("/web", StringComparison.OrdinalIgnoreCase))
												{
													return false;
												}
												engine = "unsupported";
											}
										}
									}
								}
							}
						}
					}
				}
			}
		}
		return true;
	}

	internal static bool HostMatches(string host, string pattern)
	{
		string text;
		if (!pattern.StartsWith("*.", StringComparison.Ordinal))
		{
			text = pattern;
		}
		else
		{
			text = pattern.Substring(2, pattern.Length - 2);
		}
		string text2 = text;
		host = host.TrimEnd('.').Trim('[', ']');
		text2 = text2.TrimEnd('.').Trim('[', ']');
		if (IPAddress.TryParse(host, out IPAddress address))
		{
			if (IPAddress.TryParse(text2, out IPAddress address2))
			{
				return address.Equals(address2);
			}
			return false;
		}
		if (IPAddress.TryParse(text2, out IPAddress _))
		{
			return false;
		}
		if (text2.Contains('*'))
		{
			string[] array = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
			for (int i = 0; i < array.Length; i++)
			{
				if (WildcardDomainEquals(string.Join(".", array.Skip(i)), text2))
				{
					return true;
				}
			}
			return false;
		}
		if (!host.Equals(text2, StringComparison.OrdinalIgnoreCase))
		{
			return host.EndsWith("." + text2, StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static bool WildcardDomainEquals(string host, string pattern)
	{
		int num = 0;
		int i = 0;
		int num2 = -1;
		int num3 = -1;
		while (num < host.Length)
		{
			if (i < pattern.Length && pattern[i] != '*' && char.ToUpperInvariant(pattern[i]) == char.ToUpperInvariant(host[num]))
			{
				i++;
				num++;
				continue;
			}
			if (i < pattern.Length && pattern[i] == '*')
			{
				num2 = i++;
				num3 = num;
				continue;
			}
			if (num2 >= 0 && num3 < host.Length && host[num3] != '.')
			{
				i = num2 + 1;
				num = ++num3;
				continue;
			}
			return false;
		}
		for (; i < pattern.Length && pattern[i] == '*'; i++)
		{
		}
		return i == pattern.Length;
	}

	private Task RefreshAsync()
	{
		lock (_refreshGate)
		{
			if (Volatile.Read(ref _disposed) != 0)
			{
				return Task.CompletedTask;
			}
			if (!_refreshTask.IsCompleted)
			{
				return _refreshTask;
			}
			return _refreshTask = RefreshCoreAsync();
		}
	}

	private async Task RefreshCoreAsync()
	{
		if (Interlocked.Exchange(ref _refreshing, 1) != 0)
		{
			return;
		}
		try
		{
			// Never run the CLI or the database export on the caller's (UI) thread.
			if (_snapshotReader == null)
			{
				await Task.Yield();
			}
			_lifetime.Token.ThrowIfCancellationRequested();
			string json;
			if (_snapshotReader != null)
			{
				json = await _snapshotReader(_lifetime.Token).ConfigureAwait(continueOnCapturedContext: false);
			}
			else
			{
					if (FocusFenseRuleStore.SimulateOffline)
					{
						throw new FileNotFoundException("FocusFense is simulated as unavailable.");
					}
					ProcessStartInfo processStartInfo = ResolveCliStartInfo();
					processStartInfo.ArgumentList.Add("--json");
					processStartInfo.ArgumentList.Add("rules");
					processStartInfo.ArgumentList.Add("list");
					processStartInfo.ArgumentList.Add("--browser");
					processStartInfo.ArgumentList.Add("3f");
					processStartInfo.UseShellExecute = false;
					processStartInfo.CreateNoWindow = true;
					processStartInfo.RedirectStandardOutput = true;
					processStartInfo.RedirectStandardError = true;
					using Process process = Process.Start(processStartInfo);
					if (process == null)
					{
						throw new IOException("FocusFense CLI did not start.");
					}
					Task<string> stdout = process.StandardOutput.ReadToEndAsync(_lifetime.Token);
					Task<string> stderr = process.StandardError.ReadToEndAsync(_lifetime.Token);
					using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
					timeout.CancelAfter(TimeSpan.FromSeconds(20.0));
					try
					{
						await process.WaitForExitAsync(timeout.Token).ConfigureAwait(continueOnCapturedContext: false);
					}
					catch (OperationCanceledException)
					{
						try
						{
							process.Kill(entireProcessTree: true);
						}
						catch (InvalidOperationException)
						{
						}
						if (_lifetime.IsCancellationRequested)
						{
							throw;
						}
						throw new TimeoutException("FocusFense rule read timed out.");
					}
					json = await stdout.ConfigureAwait(continueOnCapturedContext: false);
					await stderr.ConfigureAwait(continueOnCapturedContext: false);
					if (process.ExitCode != 0)
					{
						throw new IOException("FocusFense rule read failed.");
					}
			}
			await ApplySnapshotJsonAsync(json, _acknowledgeReceipt).ConfigureAwait(continueOnCapturedContext: false);
			if (_store != null)
			{
				_store.SaveGood(json);
				_store.MirrorSchedules(_lifetime.Token);
			}
		}
		catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
		{
		}
		catch (Exception ex4) when (_store != null)
		{
			BrowserOpsLog.Write("FocusFense refresh failed type=" + ex4.GetType().Name + " message=" + ex4.Message + "; applying 3F saved rules");
			try
			{
				TryReadCachedSnapshotJson(out string cachedJson);
				string fallback = _store.BuildFallback(cachedJson.Length == 0 ? null : cachedJson, DateTimeOffset.UtcNow);
				await ApplySnapshotJsonAsync(fallback, acknowledge: false).ConfigureAwait(continueOnCapturedContext: false);
				lock (_gate)
				{
					Status = "FocusFense unavailable (" + ex4.GetType().Name + ") · 3F saved rules applied · " + _domains.Length + " domains";
				}
			}
			catch (Exception fallbackError)
			{
				BrowserOpsLog.Write("FocusFense saved rules could not be applied type=" + fallbackError.GetType().Name + " message=" + fallbackError.Message);
			}
			RaiseStatusChanged();
		}
		catch (Exception ex4)
		{
			lock (_gate)
			{
				Status = "FocusFense · rules unavailable (" + ex4.GetType().Name + ")";
			}
			RaiseStatusChanged();
		}
		finally
		{
			Volatile.Write(ref _refreshing, 0);
		}
	}

	private async Task ApplySnapshotJsonAsync(string json, bool acknowledge)
	{
			using JsonDocument document = JsonDocument.Parse(json);
			JsonElement rootElement = document.RootElement;
			if (!rootElement.TryGetProperty("ok", out var value2) || !value2.GetBoolean() || !rootElement.TryGetProperty("data", out var value3))
			{
				throw new InvalidDataException("FocusFense returned an unavailable rule snapshot.");
			}
			JsonElement flag = default(JsonElement);
			bool flag2 = !value3.TryGetProperty("blockedDomains", out var value4) || value4.ValueKind != JsonValueKind.Array || !value3.TryGetProperty("protectionEnabled", out flag);
			if (!flag2)
			{
				JsonValueKind valueKind = flag.ValueKind;
				bool flag3 = valueKind - 5 <= JsonValueKind.Object;
				flag2 = !flag3;
			}
			if (flag2 || !value3.TryGetProperty("updatedAtMs", out var value5) || !value5.TryGetInt64(out var value6))
			{
				throw new InvalidDataException("FocusFense rule snapshot is missing required fields.");
			}
			string[] domains = (from x in value4.EnumerateArray()
				where x.ValueKind == JsonValueKind.String
				select NormalizeDomain(x.GetString()) into x
				where x.Length > 0
				select x).Distinct<string>(StringComparer.OrdinalIgnoreCase).ToArray();
			HashSet<string> rawKeywords = ReadStringSet(value3, "keywords");
			List<string> normalKeywords = new List<string>();
			List<WildcardBlockRule> parsedWildcardRules = new List<WildcardBlockRule>();
			foreach (string rawKeyword in rawKeywords)
			{
				if (WildcardBlockRule.IsWildcardKeyword(rawKeyword))
				{
					if (WildcardBlockRule.TryParseKeyword(rawKeyword, out WildcardBlockRule? parsedRule) && parsedRule != null)
					{
						parsedWildcardRules.Add(parsedRule);
					}
					continue;
				}
				normalKeywords.Add(rawKeyword);
			}
			string[] keywords = normalKeywords.ToArray();
			WildcardBlockRule[] wildcardRules = parsedWildcardRules
				.DistinctBy((WildcardBlockRule rule) => rule.RawKeyword, StringComparer.OrdinalIgnoreCase)
				.ToArray();
			bool? enabled = flag.GetBoolean();
			DateTimeOffset dateTimeOffset = DateTimeOffset.FromUnixTimeMilliseconds(value6);
			if (dateTimeOffset > DateTimeOffset.UtcNow.AddMinutes(2.0) || dateTimeOffset < DateTimeOffset.UtcNow.AddDays(-7.0))
			{
				throw new InvalidDataException("FocusFense rule snapshot timestamp is outside the accepted range.");
			}
			JsonElement value7;
			string revision = ((value3.TryGetProperty("rulesRevision", out value7) && value7.ValueKind == JsonValueKind.String) ? (value7.GetString() ?? "unknown") : "unknown");
			JsonElement value8;
			int value9;
			int num = ((value3.TryGetProperty("port", out value8) && value8.TryGetInt32(out value9)) ? value9 : 0);
			HashSet<string> videoIds = ReadStringSet(value3, "blockedYoutubeVideoIds");
			HashSet<string> handles = (from value in ReadStringSet(value3, "blockedYoutubeHandles")
				select value.TrimStart('@') into value
				where value.Length > 0
				select value).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
			HashSet<string> channels = ReadStringSet(value3, "blockedYoutubeChannelIds");
			bool forceSafeSearch = ReadBoolean(value3, "forceSafeSearch");
			bool hideSerp = ReadBoolean(value3, "hideSerp");
			bool hideYoutubeResults = ReadBoolean(value3, "hideYoutubeResults");
			bool hideYoutubeHomeFeed = ReadBoolean(value3, "hideYtHomeFeed");
			lock (_gate)
			{
				_domains = domains;
				_exactDomainRules = domains.Where((string x) => !x.Contains('*') && !IPAddress.TryParse(x, out IPAddress _)).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
				_ipDomainRules = (from x in domains
					where IPAddress.TryParse(x, out IPAddress _)
					select IPAddress.Parse(x)).ToHashSet();
				_wildcardDomainRules = domains.Where((string x) => x.Contains('*')).ToArray();
				_keywords = keywords;
				_wildcardRules = wildcardRules;
				_localOptimisticWildcardRules.RemoveAll(((WildcardBlockRule Rule, DateTimeOffset AddedAtUtc) item) =>
					wildcardRules.Any((WildcardBlockRule serverRule) => string.Equals(serverRule.RawKeyword, item.Rule.RawKeyword, StringComparison.OrdinalIgnoreCase)));
				_blockedYoutubeVideos = videoIds;
				_blockedYoutubeHandles = handles;
				_blockedYoutubeChannels = channels;
				_protectionEnabled = enabled;
				_forceSafeSearch = forceSafeSearch;
				_hideSerp = hideSerp;
				_hideYoutubeResults = hideYoutubeResults;
				_hideYoutubeHomeFeed = hideYoutubeHomeFeed;
				_updatedAt = dateTimeOffset;
				_snapshotReadAt = DateTimeOffset.UtcNow;
				_revision = revision;
				_port = ((num >= 17361 && num <= 17372) ? num : 0);
			}
			flag2 = acknowledge;
			if (flag2)
			{
				flag2 = await TryAcknowledgeAsync(revision, num).ConfigureAwait(continueOnCapturedContext: false);
			}
			bool flag4 = flag2;
			lock (_gate)
			{
				_deliveryReceiptApplied = flag4;
				string value10 = ((!_acknowledgeReceipt) ? "not requested" : (flag4 ? "reported" : "unavailable"));
				Status = $"FocusFense 3F rules loaded · {domains.Length} domains · {keywords.Length} search terms · {videoIds.Count + handles.Count + channels.Count} YouTube rules · selective filtering {((hideSerp || hideYoutubeResults || hideYoutubeHomeFeed) ? "on" : "off")} · SafeSearch {(forceSafeSearch ? "on" : "off")} · protection {(enabled.GetValueOrDefault() ? "on" : "off")} · delivery receipt {value10} · CEF runtime interception unverified · extension-managed switch unsupported";
			}
			RaiseStatusChanged();
	}

	private static string GetCachedSnapshotPath()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "3F", "FocusFense", "rules-cache-v1.json");
	}

	private static bool TryReadCachedSnapshotJson(out string cachedJson)
	{
		cachedJson = string.Empty;
		string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		string[] candidates = new string[3]
		{
			GetCachedSnapshotPath(),
			Path.Combine(localAppData, "SixVPNBlocker", "firefox_blocker", "rules_snapshot.json"),
			Path.Combine(localAppData, "SixVPNBlocker", "chrome_blocker", "rules_snapshot.json")
		};
		foreach (string path in candidates)
		{
			try
			{
				if (!File.Exists(path))
				{
					continue;
				}
				string raw = File.ReadAllText(path);
				using JsonDocument doc = JsonDocument.Parse(raw);
				JsonElement root = doc.RootElement;
				if (root.ValueKind != JsonValueKind.Object)
				{
					continue;
				}
				if (root.TryGetProperty("ok", out JsonElement ok) && ok.ValueKind == JsonValueKind.True && root.TryGetProperty("data", out JsonElement data) && data.TryGetProperty("blockedDomains", out _))
				{
					cachedJson = raw;
					return true;
				}
				if (root.TryGetProperty("blockedDomains", out _))
				{
					string revision = (root.TryGetProperty("rulesRevision", out JsonElement rev) && rev.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(rev.GetString()))
						? rev.GetString()!
						: Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
					long updatedAtMs = (root.TryGetProperty("updatedAtMs", out JsonElement upd) && upd.TryGetInt64(out long ms))
						? ms
						: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
					var wrapped = new Dictionary<string, object?>
					{
						["ok"] = true,
						["data"] = JsonSerializer.Deserialize<Dictionary<string, object?>>(raw) ?? new Dictionary<string, object?>()
					};
					var dataDict = (Dictionary<string, object?>)wrapped["data"]!;
					if (!dataDict.ContainsKey("rulesRevision"))
					{
						dataDict["rulesRevision"] = revision;
					}
					if (!dataDict.ContainsKey("updatedAtMs"))
					{
						dataDict["updatedAtMs"] = updatedAtMs;
					}
					if (!dataDict.ContainsKey("protectionEnabled"))
					{
						dataDict["protectionEnabled"] = true;
					}
					if (IsThreeFAllowedYoutubeInFocusFense() && dataDict.TryGetValue("blockedDomains", out object? rawDomains) && rawDomains is JsonElement domEl && domEl.ValueKind == JsonValueKind.Array)
					{
						var filtered = new List<string>();
						foreach (JsonElement item in domEl.EnumerateArray())
						{
							string? d = item.GetString();
							if (string.IsNullOrWhiteSpace(d)) continue;
							string norm = d.Trim().ToLowerInvariant();
							if (norm == "youtube.com" || norm == "youtu.be" || norm == "youtube-nocookie.com") continue;
							filtered.Add(d);
						}
						dataDict["blockedDomains"] = filtered;
						dataDict["rulesRevision"] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(raw + "|3f-yt-allow"))).ToLowerInvariant();
					}
					cachedJson = JsonSerializer.Serialize(wrapped);
					return true;
				}
			}
			catch
			{
			}
		}
		return false;
	}

	private static bool IsThreeFAllowedYoutubeInFocusFense()
	{
		try
		{
			string prefsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "com.sixcleanroom", "Focus Fense", "shared_preferences.json");
			if (!File.Exists(prefsPath))
			{
				return true;
			}
			using JsonDocument prefsDoc = JsonDocument.Parse(File.ReadAllText(prefsPath));
			if (!prefsDoc.RootElement.TryGetProperty("flutter.focusfense.youtube_browser_access_policy.v1", out JsonElement policyProp))
			{
				return true;
			}
			string? policyRaw = policyProp.ValueKind == JsonValueKind.String ? policyProp.GetString() : policyProp.GetRawText();
			if (string.IsNullOrWhiteSpace(policyRaw))
			{
				return true;
			}
			using JsonDocument policyDoc = JsonDocument.Parse(policyRaw);
			bool enabled = policyDoc.RootElement.TryGetProperty("enabled", out JsonElement en) && en.ValueKind == JsonValueKind.True;
			if (!enabled)
			{
				return true;
			}
			if (policyDoc.RootElement.TryGetProperty("allowedBrowserIds", out JsonElement allowed) && allowed.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement item in allowed.EnumerateArray())
				{
					if (string.Equals(item.GetString()?.Trim(), "3f", StringComparison.OrdinalIgnoreCase))
					{
						return true;
					}
				}
			}
			return false;
		}
		catch
		{
			return false;
		}
	}

	private async Task<bool> TryAcknowledgeAsync(string revision, int port)
	{
		bool flag = !Regex.IsMatch(revision, "^[a-f0-9]{64}$", RegexOptions.CultureInvariant);
		if (!flag)
		{
			bool flag2 = ((port < 17361 || port > 17372) ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			return false;
		}
		if (_acknowledgementSender != null)
		{
			try
			{
				return await _acknowledgementSender(revision, port).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch
			{
				return false;
			}
		}
		try
		{
			using SocketsHttpHandler handler = new SocketsHttpHandler
			{
				UseProxy = false
			};
			using HttpClient client = new HttpClient(handler)
			{
				Timeout = TimeSpan.FromSeconds(2.0)
			};
			using HttpResponseMessage httpResponseMessage = await client.PostAsJsonAsync($"http://127.0.0.1:{port}/extension/rules-ack", new
			{
				browser = "3f",
				revision = revision,
				applied = true
			}, _lifetime.Token).ConfigureAwait(continueOnCapturedContext: false);
			return httpResponseMessage.IsSuccessStatusCode;
		}
		catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
		{
			throw;
		}
		catch
		{
			return false;
		}
	}

	private static bool ReadBoolean(JsonElement data, string key)
	{
		if (data.TryGetProperty(key, out var value))
		{
			return value.ValueKind == JsonValueKind.True;
		}
		return false;
	}

	private void RaiseStatusChanged()
	{
		Action<string> statusChanged = this.StatusChanged;
		if (statusChanged == null)
		{
			return;
		}
		Delegate[] invocationList = statusChanged.GetInvocationList();
		for (int i = 0; i < invocationList.Length; i++)
		{
			Action<string> action = (Action<string>)invocationList[i];
			try
			{
				action(Status);
			}
			catch
			{
			}
		}
	}

	internal static ProcessStartInfo ResolveCliStartInfo(string? overridePath = null, string? localAppData = null)
	{
		if (overridePath == null)
		{
			overridePath = Environment.GetEnvironmentVariable("FOCUSFENSE_CLI");
		}
		if (!string.IsNullOrWhiteSpace(overridePath) && TryCreateCliStartInfo(overridePath, out ProcessStartInfo info))
		{
			return info;
		}
		string path2 = Path.Combine(localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python");
		IEnumerable<string> enumerable2;
		if (!Directory.Exists(path2))
		{
			IEnumerable<string> enumerable = Array.Empty<string>();
			enumerable2 = enumerable;
		}
		else
		{
			enumerable2 = Directory.EnumerateDirectories(path2, "Python*").OrderByDescending<string, string>((string path) => path, StringComparer.OrdinalIgnoreCase).SelectMany((string path) => new string[2]
			{
				Path.Combine(path, "Scripts", "focusfense.exe"),
				Path.Combine(path, "Scripts", "focusfense.cmd")
			});
		}
		foreach (string item in enumerable2)
		{
			if (TryCreateCliStartInfo(item, out ProcessStartInfo info2))
			{
				return info2;
			}
		}
		throw new FileNotFoundException("FocusFense CLI launcher was not found in the current user installation.");
	}

	private static bool TryCreateCliStartInfo(string path, out ProcessStartInfo info)
	{
		info = new ProcessStartInfo();
		if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
		{
			return false;
		}
		if (Path.GetFileName(path).Equals("focusfense.exe", StringComparison.OrdinalIgnoreCase))
		{
			info = new ProcessStartInfo(path);
			return true;
		}
		if ((Path.GetFileName(path).Equals("focusfense.cmd", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).Equals("focusfense.bat", StringComparison.OrdinalIgnoreCase)) && TryReadPythonShim(path, out string python, out string script))
		{
			info = new ProcessStartInfo(python);
			info.ArgumentList.Add(script);
			return true;
		}
		return false;
	}

	private static bool TryReadPythonShim(string shimPath, out string python, out string script)
	{
		python = string.Empty;
		script = string.Empty;
		try
		{
			Match match = Regex.Match(File.ReadAllText(shimPath), "^\\s*\\\"(?<python>[^\\\"]+\\\\python(?:w)?\\.exe)\\\"\\s+\\\"(?<script>[^\\\"]+\\.py)\\\"", RegexOptions.IgnoreCase | RegexOptions.Multiline);
			if (!match.Success)
			{
				return false;
			}
			python = match.Groups["python"].Value;
			script = match.Groups["script"].Value;
			return File.Exists(python) && File.Exists(script);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
			return false;
		}
	}

	internal static string NormalizeDomain(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return "";
		}
		string text = value.Trim().TrimStart('.');
		if (text.StartsWith("*.", StringComparison.Ordinal))
		{
			string text2 = text;
			text = text2.Substring(2, text2.Length - 2);
		}
		text = text.TrimEnd('.');
		text = text.Trim('[', ']');
		if (IPAddress.TryParse(text, out IPAddress address))
		{
			return address.ToString();
		}
		if (text.Contains('*'))
		{
			if (text.Length > 253 || text.Any((char character) => character > '\u007f') || Uri.CheckHostName(text.Replace('*', 'x')) != UriHostNameType.Dns)
			{
				return "";
			}
			return text.ToLowerInvariant();
		}
		if (Uri.CheckHostName(text) != UriHostNameType.Dns || text.Length > 253)
		{
			return "";
		}
		return new IdnMapping().GetAscii(text);
	}

	private static HashSet<string> ReadStringSet(JsonElement data, string key)
	{
		if (!data.TryGetProperty(key, out var value2) || value2.ValueKind != JsonValueKind.Array)
		{
			return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		}
		return (from value in value2.EnumerateArray()
			where value.ValueKind == JsonValueKind.String
			select value.GetString()?.Trim() ?? "").Where(delegate(string value)
		{
			int length = value.Length;
			return length > 0 && length <= 200;
		}).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) == 0)
		{
			_timer.Dispose();
			_lifetime.Cancel();
			_disposeTask = DisposeCoreAsync();
		}
	}

	public async ValueTask DisposeAsync()
	{
		Dispose();
		await _disposeTask.ConfigureAwait(continueOnCapturedContext: false);
	}

	private async Task DisposeCoreAsync()
	{
		try
		{
			Task refreshTask;
			lock (_refreshGate)
			{
				refreshTask = _refreshTask;
			}
			await refreshTask.ConfigureAwait(continueOnCapturedContext: false);
		}
		catch
		{
		}
		finally
		{
			_lifetime.Dispose();
		}
	}
}

