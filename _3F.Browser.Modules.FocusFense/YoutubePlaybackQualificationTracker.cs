using System;

namespace _3F.Browser.Modules.FocusFense;

internal sealed class YoutubePlaybackQualificationTracker
{
	internal const long QualificationThresholdMilliseconds = 5000L;

	private string? _documentId;

	private string? _videoId;

	private long _verifiedMilliseconds;

	internal bool IsQualified => _verifiedMilliseconds >= 5000;

	internal long VerifiedMilliseconds => _verifiedMilliseconds;

	internal long Observe(string documentId, string videoId, long verifiedElapsedMilliseconds, bool eligible, string observationOutcome)
	{
		if (!eligible || string.IsNullOrWhiteSpace(documentId) || documentId.Length > 100 || string.IsNullOrWhiteSpace(videoId) || videoId.Length > 32)
		{
			Reset();
			return 0L;
		}
		if (observationOutcome == "first-sample" || observationOutcome == "document-changed")
		{
			Begin(documentId, videoId);
			return 0L;
		}
		if (observationOutcome == "video-changed")
		{
			if (_documentId != documentId)
			{
				Begin(documentId, videoId);
			}
			else
			{
				_videoId = videoId;
			}
			return 0L;
		}
		if (observationOutcome == "media-seeking"
			|| observationOutcome == "media-not-ready"
			|| observationOutcome == "media-position-jumped"
			|| observationOutcome == "media-position-did-not-advance"
			|| observationOutcome == "verified-duration-zero")
		{
			return 0L;
		}
		if ((observationOutcome != "verified-playback" && observationOutcome != "verified-seek-playback") || verifiedElapsedMilliseconds <= 0)
		{
			Reset();
			return 0L;
		}
		if (_documentId != documentId)
		{
			Begin(documentId, videoId);
		}
		else if (_videoId != videoId)
		{
			_videoId = videoId;
		}
		long verifiedMilliseconds = _verifiedMilliseconds;
		_verifiedMilliseconds = ((verifiedMilliseconds > long.MaxValue - verifiedElapsedMilliseconds) ? long.MaxValue : (verifiedMilliseconds + verifiedElapsedMilliseconds));
		return Math.Max(0L, _verifiedMilliseconds - 5000) - Math.Max(0L, verifiedMilliseconds - 5000);
	}

	internal void Reset()
	{
		_documentId = null;
		_videoId = null;
		_verifiedMilliseconds = 0L;
	}

	private void Begin(string documentId, string videoId)
	{
		_documentId = documentId;
		_videoId = videoId;
		_verifiedMilliseconds = 0L;
	}
}
