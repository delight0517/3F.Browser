using System;
using System.Text.RegularExpressions;
using System.Web;

namespace _3F.Browser.Modules.FocusFense;

internal sealed class YoutubePlaybackIntervalTracker
{
	internal readonly record struct PlaybackSample(string DocumentId, string VideoId, long MonotonicMilliseconds, double PositionSeconds, double PlaybackRate, bool Foreground, bool Visible, bool Playing, bool Seeking, bool AdShowing, bool Ready);

	internal const long MaximumSampleMilliseconds = 60000L;

	internal const long MaximumSeekBridgeMilliseconds = 5000L;

	internal const string VideoIdExpression = "(()=>{const u=new URL(location.href);return u.searchParams.get('v')||u.pathname.match(/^\\/(?:shorts|live|embed)\\/([^/?#]+)/)?.[1]||'';})()";

	private PlaybackSample? _previous;

	internal string LastObservationOutcome { get; private set; } = "no-previous-sample";


	internal long Observe(PlaybackSample current)
	{
		PlaybackSample? previous = _previous;
		_previous = (IsWellFormed(current) ? new PlaybackSample?(current) : null);
		PlaybackSample? previous2;
		if (previous.HasValue)
		{
			previous2 = _previous;
			if (previous2.HasValue)
			{
				PlaybackSample value = previous.Value;
				if (!value.Playing || !current.Playing)
				{
					return Reject("media-not-playing");
				}
				if (!value.Foreground || !current.Foreground)
				{
					return Reject("window-not-foreground");
				}
				if (!value.Visible || !current.Visible)
				{
					return Reject("document-hidden");
				}
				if (value.AdShowing || current.AdShowing)
				{
					return Reject("advertisement-active");
				}
				if (!string.Equals(value.DocumentId, current.DocumentId, StringComparison.Ordinal))
				{
					return Reject("document-changed");
				}
				long num = current.MonotonicMilliseconds - value.MonotonicMilliseconds;
				if (num <= 0 || num > MaximumSampleMilliseconds)
				{
					return Reject("sample-gap-out-of-range");
				}
				double num2 = current.PositionSeconds - value.PositionSeconds;
				double num3 = (double)num / 1000.0 * current.PlaybackRate;
				bool isContiguousPlayback = !value.Seeking
					&& !current.Seeking
					&& value.Ready
					&& current.Ready
					&& string.Equals(value.VideoId, current.VideoId, StringComparison.Ordinal)
					&& value.PlaybackRate == current.PlaybackRate
					&& num2 > 0.0
					&& num2 <= num3 + Math.Max(0.35, num3 * 0.1);
				if (isContiguousPlayback)
				{
					long num4 = Math.Min(num, (long)Math.Floor(num2 / current.PlaybackRate * 1000.0));
					LastObservationOutcome = ((num4 > 0) ? "verified-playback" : "verified-duration-zero");
					return num4;
				}
				// 화살표 키 연타(탐색/버퍼링/재생 위치 점프/쇼츠 전환) 중에도 포그라운드에서 실제 시청 중인 짧은 구간은 계측을 유지한다.
				if (num <= MaximumSeekBridgeMilliseconds)
				{
					LastObservationOutcome = "verified-seek-playback";
					return num;
				}
				if (value.Seeking || current.Seeking)
				{
					return Reject("media-seeking");
				}
				if (!value.Ready || !current.Ready)
				{
					return Reject("media-not-ready");
				}
				if (!string.Equals(value.VideoId, current.VideoId, StringComparison.Ordinal))
				{
					return Reject("video-changed");
				}
				if (value.PlaybackRate != current.PlaybackRate)
				{
					return Reject("playback-rate-changed");
				}
				if (num2 <= 0.0)
				{
					return Reject("media-position-did-not-advance");
				}
				return Reject("media-position-jumped");
			}
		}
		previous2 = _previous;
		LastObservationOutcome = ((!previous2.HasValue) ? "invalid-sample" : "first-sample");
		return 0L;
	}

	private long Reject(string reason)
	{
		LastObservationOutcome = reason;
		return 0L;
	}

	internal void Reset()
	{
		_previous = null;
		LastObservationOutcome = "reset";
	}

	internal static string? ExtractVideoId(Uri uri)
	{
		string text = HttpUtility.ParseQueryString(uri.Query)["v"];
		if (!string.IsNullOrWhiteSpace(text))
		{
			return text;
		}
		Match match = Regex.Match(uri.AbsolutePath, "^/(?:shorts|live|embed)/([^/?#]+)(?:/|$)", RegexOptions.IgnoreCase);
		if (!match.Success)
		{
			return null;
		}
		return Uri.UnescapeDataString(match.Groups[1].Value);
	}

	private static bool IsWellFormed(PlaybackSample s)
	{
		if (!string.IsNullOrWhiteSpace(s.DocumentId) && s.DocumentId.Length <= 100 && !string.IsNullOrWhiteSpace(s.VideoId) && s.VideoId.Length <= 32 && s.MonotonicMilliseconds >= 0 && double.IsFinite(s.PositionSeconds) && s.PositionSeconds >= 0.0 && double.IsFinite(s.PlaybackRate))
		{
			double playbackRate = s.PlaybackRate;
			if (playbackRate > 0.0)
			{
				return playbackRate <= 16.0;
			}
			return false;
		}
		return false;
	}
}
