using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using CefSharp;
using CefSharp.Handler;

namespace _3F.Browser.Modules.Permissions;

internal sealed class SitePermissionHandler : PermissionHandler, IDisposable
{
	private sealed record PendingPrompt(string Origin, IReadOnlyList<string> Permissions, IPermissionPromptCallback Callback, SitePermissionPrompt? Form);

	private sealed record PendingMedia(string Origin, IReadOnlyList<string> Permissions, MediaAccessPermissionType Requested, IMediaAccessCallback Callback, SitePermissionPrompt? Form);

	private static readonly IReadOnlyDictionary<string, string> PermissionLabels = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		["ArSession"] = "AR 기기 접근",
		["CameraPanTiltZoom"] = "카메라 방향 제어",
		["CameraStream"] = "카메라 사용",
		["CapturedSurfaceControl"] = "화면 공유 제어",
		["Clipboard"] = "클립보드 읽기",
		["TopLevelStorageAccess"] = "사이트 저장소 접근",
		["DiskQuota"] = "저장 공간 사용",
		["LocalFonts"] = "로컬 글꼴 접근",
		["Geolocation"] = "위치 정보",
		["HandTracking"] = "손 추적 센서",
		["IdentityProvider"] = "로그인 제공자 정보",
		["IdleDetection"] = "기기 유휴 상태",
		["MicStream"] = "마이크 사용",
		["MidiSysex"] = "MIDI 기기 접근",
		["MultipleDownloads"] = "여러 파일 다운로드",
		["Notifications"] = "알림 표시",
		["KeyboardLock"] = "키 입력 잠금",
		["PointerLock"] = "마우스 포인터 잠금",
		["ProtectedMediaIdentifier"] = "보호된 미디어 재생",
		["RegisterProtocolHandler"] = "링크 처리기 등록",
		["StorageAccess"] = "교차 사이트 저장소",
		["VrSession"] = "VR 기기 접근",
		["WebAppInstallation"] = "웹 앱 설치",
		["WindowManagement"] = "창 관리",
		["FileSystemAccess"] = "파일 시스템 접근",
		["LocalNetworkAccess"] = "로컬 네트워크 접근",
		["LocalNetwork"] = "로컬 네트워크 접근",
		["LoopbackNetwork"] = "로컬 기기 연결",
		["Sensors"] = "기기 센서 접근"
	};

	private readonly Form _owner;

	private readonly SitePermissionStore? _persistentStore;

	private readonly bool _privateBrowsing;

	private readonly ConcurrentDictionary<ulong, PendingPrompt> _prompts = new ConcurrentDictionary<ulong, PendingPrompt>();

	private readonly ConcurrentDictionary<Guid, PendingMedia> _media = new ConcurrentDictionary<Guid, PendingMedia>();

	private int _disposed;

	public IReadOnlyList<SitePermissionEntry> SavedPermissions => _persistentStore?.List() ?? Array.Empty<SitePermissionEntry>();

	public SitePermissionHandler(Form owner, string dataRoot, bool privateBrowsing)
	{
		_owner = owner;
		_privateBrowsing = privateBrowsing;
		if (!privateBrowsing)
		{
			_persistentStore = new SitePermissionStore(dataRoot);
		}
	}

	protected override bool OnShowPermissionPrompt(IWebBrowser chromiumWebBrowser, IBrowser browser, ulong promptId, string requestingOrigin, PermissionRequestType requestedPermissions, IPermissionPromptCallback callback)
	{
		IReadOnlyList<string> permissions = FlagNames(requestedPermissions);
		if (!TryAcceptRequest(requestingOrigin, permissions, out string origin) || Volatile.Read(ref _disposed) != 0)
		{
			Complete(callback, PermissionRequestResult.Deny);
			return true;
		}
		SitePermissionChoice? sitePermissionChoice = _persistentStore?.Resolve(origin, permissions);
		if (sitePermissionChoice.HasValue)
		{
			SitePermissionChoice valueOrDefault = sitePermissionChoice.GetValueOrDefault();
			Complete(callback, ToResult(valueOrDefault));
			return true;
		}
		PendingPrompt pending = new PendingPrompt(origin, permissions, callback, null);
		if (!_prompts.TryAdd(promptId, pending))
		{
			Complete(callback, PermissionRequestResult.Deny);
			return true;
		}
		PostPrompt(origin, permissions, (SitePermissionChoice choice, bool remember) => CompletePrompt(promptId, choice, remember), delegate(SitePermissionPrompt form)
		{
			SitePermissionPrompt form2 = form;
			_prompts.AddOrUpdate(promptId, pending with
			{
				Form = form2
			}, (ulong _, PendingPrompt current) => current with
			{
				Form = form2
			});
		});
		return true;
	}

	protected override void OnDismissPermissionPrompt(IWebBrowser chromiumWebBrowser, IBrowser browser, ulong promptId, PermissionRequestResult result)
	{
		if (!_prompts.TryRemove(promptId, out PendingPrompt pending))
		{
			return;
		}
		if (_owner.IsDisposed || _owner.Disposing)
		{
			pending.Callback.Dispose();
			return;
		}
		Post(delegate
		{
			pending.Form?.DismissWithoutDecision();
			pending.Callback.Dispose();
		});
	}

	protected override bool OnRequestMediaAccessPermission(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, string requestingOrigin, MediaAccessPermissionType requestedPermissions, IMediaAccessCallback callback)
	{
		IReadOnlyList<string> permissions = FlagNames(requestedPermissions);
		if (!TryAcceptRequest(requestingOrigin, permissions, out string origin) || Volatile.Read(ref _disposed) != 0)
		{
			Cancel(callback);
			return true;
		}
		SitePermissionChoice? sitePermissionChoice = _persistentStore?.Resolve(origin, permissions);
		if (sitePermissionChoice.HasValue)
		{
			SitePermissionChoice valueOrDefault = sitePermissionChoice.GetValueOrDefault();
			CompleteMedia(callback, requestedPermissions, valueOrDefault);
			return true;
		}
		Guid id = Guid.NewGuid();
		PendingMedia pending = new PendingMedia(origin, permissions, requestedPermissions, callback, null);
		if (!_media.TryAdd(id, pending))
		{
			Cancel(callback);
			return true;
		}
		PostPrompt(origin, permissions, (SitePermissionChoice choice, bool remember) => CompleteMediaPrompt(id, choice, remember), delegate(SitePermissionPrompt form)
		{
			SitePermissionPrompt form2 = form;
			_media.AddOrUpdate(id, pending with
			{
				Form = form2
			}, (Guid _, PendingMedia current) => current with
			{
				Form = form2
			});
		});
		return true;
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}
		KeyValuePair<ulong, PendingPrompt>[] array = _prompts.ToArray();
		foreach (KeyValuePair<ulong, PendingPrompt> keyValuePair in array)
		{
			if (_prompts.TryRemove(keyValuePair.Key, out PendingPrompt pending))
			{
				Complete(pending.Callback, PermissionRequestResult.Deny);
				Post(delegate
				{
					pending.Form?.DismissWithoutDecision();
				});
			}
		}
		KeyValuePair<Guid, PendingMedia>[] array2 = _media.ToArray();
		foreach (KeyValuePair<Guid, PendingMedia> keyValuePair2 in array2)
		{
			if (_media.TryRemove(keyValuePair2.Key, out PendingMedia pending2))
			{
				Cancel(pending2.Callback);
				Post(delegate
				{
					pending2.Form?.DismissWithoutDecision();
				});
			}
		}
	}

	internal bool RequestPromptForQa(ulong id, string origin, PermissionRequestType permissions, IPermissionPromptCallback callback)
	{
		return OnShowPermissionPrompt(null, null, id, origin, permissions, callback);
	}

	internal bool RequestMediaForQa(string origin, MediaAccessPermissionType permissions, IMediaAccessCallback callback)
	{
		return OnRequestMediaAccessPermission(null, null, null, origin, permissions, callback);
	}

	private bool CompletePrompt(ulong id, SitePermissionChoice choice, bool remember)
	{
		if (!_prompts.TryGetValue(id, out PendingPrompt value))
		{
			return true;
		}
		if (remember && (_persistentStore == null || !_persistentStore.Save(value.Origin, value.Permissions, choice)))
		{
			return false;
		}
		if (!_prompts.TryRemove(id, out value))
		{
			return true;
		}
		Complete(value.Callback, ToResult(choice));
		return true;
	}

	private bool CompleteMediaPrompt(Guid id, SitePermissionChoice choice, bool remember)
	{
		if (!_media.TryGetValue(id, out PendingMedia value))
		{
			return true;
		}
		if (remember && (_persistentStore == null || !_persistentStore.Save(value.Origin, value.Permissions, choice)))
		{
			return false;
		}
		if (!_media.TryRemove(id, out value))
		{
			return true;
		}
		CompleteMedia(value.Callback, value.Requested, choice);
		return true;
	}

	private void PostPrompt(string origin, IReadOnlyList<string> permissions, Func<SitePermissionChoice, bool, bool> decide, Action<SitePermissionPrompt> assign)
	{
		Func<SitePermissionChoice, bool, bool> decide2 = decide;
		string origin2 = origin;
		IReadOnlyList<string> permissions2 = permissions;
		Action<SitePermissionPrompt> assign2 = assign;
		Post(delegate
		{
			if (Volatile.Read(ref _disposed) != 0 || _owner.IsDisposed || _owner.Disposing)
			{
				decide2(SitePermissionChoice.Block, arg2: false);
			}
			else
			{
				SitePermissionPrompt form = new SitePermissionPrompt(origin2, permissions2.Select(Describe).ToArray(), _privateBrowsing, decide2);
				assign2(form);
				form.FormClosed += delegate
				{
					if (!form.IsCompleted)
					{
						decide2(SitePermissionChoice.Block, arg2: false);
					}
				};
				form.Show(_owner);
			}
		});
	}

	private void Post(Action action)
	{
		if (_owner.IsDisposed || _owner.Disposing)
		{
			return;
		}
		if (!_owner.IsHandleCreated)
		{
			action();
			return;
		}
		try
		{
			_owner.BeginInvoke(action);
		}
		catch (ObjectDisposedException)
		{
		}
		catch (InvalidOperationException)
		{
		}
	}

	private static bool TryAcceptRequest(string requestOrigin, IReadOnlyList<string> permissions, out string origin)
	{
		origin = string.Empty;
		int count = permissions.Count;
		if (count > 0 && count <= 16 && permissions.All(SitePermissionStore.IsPermissionKey))
		{
			return SitePermissionStore.TryNormalizeOrigin(requestOrigin, out origin);
		}
		return false;
	}

	private static IReadOnlyList<string> FlagNames<TEnum>(TEnum flags) where TEnum : struct, Enum
	{
		ulong value = Convert.ToUInt64(flags);
		return (from item in Enum.GetValues<TEnum>()
			select (Name: item.ToString(), Mask: Convert.ToUInt64(item)) into item
			where item.Mask != 0L && (item.Mask & (item.Mask - 1)) == 0L && (value & item.Mask) == item.Mask
			select item.Name).OrderBy<string, string>((string name) => name, StringComparer.Ordinal).ToArray();
	}

	private static string Describe(string key)
	{
		if (PermissionLabels.TryGetValue(key, out string value))
		{
			return value;
		}
		switch (key)
		{
		case "AudioCapture":
		case "DesktopAudioCapture":
			return "마이크/오디오 입력";
		case "VideoCapture":
		case "DesktopVideoCapture":
			return "카메라/화면 입력";
		default:
			return key;
		}
	}

	private static PermissionRequestResult ToResult(SitePermissionChoice choice)
	{
		if (choice != 0)
		{
			return PermissionRequestResult.Deny;
		}
		return PermissionRequestResult.Accept;
	}

	private static void Complete(IPermissionPromptCallback callback, PermissionRequestResult result)
	{
		try
		{
			callback.Continue(result);
		}
		catch (ObjectDisposedException)
		{
		}
		catch (InvalidOperationException)
		{
		}
		finally
		{
			callback.Dispose();
		}
	}

	private static void CompleteMedia(IMediaAccessCallback callback, MediaAccessPermissionType requested, SitePermissionChoice choice)
	{
		try
		{
			if (choice == SitePermissionChoice.Allow)
			{
				callback.Continue(requested);
			}
			else
			{
				callback.Cancel();
			}
		}
		catch (ObjectDisposedException)
		{
		}
		catch (InvalidOperationException)
		{
		}
		finally
		{
			callback.Dispose();
		}
	}

	private static void Cancel(IMediaAccessCallback callback)
	{
		try
		{
			callback.Cancel();
		}
		catch (ObjectDisposedException)
		{
		}
		catch (InvalidOperationException)
		{
		}
		finally
		{
			callback.Dispose();
		}
	}
}
