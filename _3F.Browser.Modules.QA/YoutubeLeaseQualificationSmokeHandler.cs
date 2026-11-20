using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace _3F.Browser.Modules.QA;

internal sealed class YoutubeLeaseQualificationSmokeHandler : HttpMessageHandler
{
	private int _requestCount;

	internal int RequestCount => Volatile.Read(ref _requestCount);

	internal string? CapturedBody { get; private set; }

	internal string? CapturedPathAndQuery { get; private set; }

	internal string? CapturedClientHeader { get; private set; }

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		if (request.Method != HttpMethod.Post || request.RequestUri?.AbsolutePath != "/youtube/budget/lease")
		{
			throw new InvalidOperationException("The isolated qualification smoke made an unexpected HTTP request.");
		}
		CapturedPathAndQuery = request.RequestUri.PathAndQuery;
		CapturedClientHeader = (request.Headers.TryGetValues("X-3F-Client", out IEnumerable<string> values) ? values.SingleOrDefault() : null);
		string capturedBody = ((request.Content != null) ? (await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false)) : null);
		CapturedBody = capturedBody;
		Interlocked.Increment(ref _requestCount);
		long num = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		var value = new
		{
			ok = true,
			schemaVersion = 3,
			billingMode = "minimum_5s_qualified_30s_account_lease_v1",
			qualificationMs = 5000,
			quantumMs = 30000,
			policy = new
			{
				timeZone = "UTC"
			},
			serverNowMs = num,
			actualRollingMs = 0,
			actualDailyMs = 0,
			protectedRollingMs = 30000,
			protectedDailyMs = 30000,
			reservedUnconfirmedRollingMs = 30000,
			reservedUpcomingMs = 30000,
			allowed = true,
			grantId = "qa-in-memory-grant",
			startMs = num,
			endMs = num + 30000
		};
		return new HttpResponseMessage(HttpStatusCode.OK)
		{
			Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
		};
	}
}
