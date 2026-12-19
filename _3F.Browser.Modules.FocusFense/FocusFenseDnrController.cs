using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CefSharp;
using CefSharp.WinForms;

namespace _3F.Browser.Modules.FocusFense;

internal sealed class FocusFenseDnrController : IDisposable
{
	internal const string ModuleId = "focusfense.websocket.dnr";

	internal const int ApiVersion = 1;

	internal const string ModuleVersion = "1.0.0";

	internal const string ExtensionId = "jihaffpcabhjidbhehagcnmmebhmokkp";

	internal const string ControlUrl = "chrome-extension://jihaffpcabhjidbhehagcnmmebhmokkp/control.html";

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

	private TaskCompletionSource<ChromiumWebBrowser> _controlBrowser = new TaskCompletionSource<ChromiumWebBrowser>(TaskCreationOptions.RunContinuationsAsynchronously);

	private readonly SemaphoreSlim _applyGate = new SemaphoreSlim(1, 1);

	private string? _packageHash;

	private string? _appliedPolicyHash;

	private string _appliedRevision = "";

	private string _lastRegistrationDiagnostic = "not-attempted";

	private int _disposed;

	private static string _configuredPackageHash = "";

	internal static string ExtensionDirectory => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Modules", "FocusFense", "Extension"));

	internal string LastRegistrationDiagnostic => _lastRegistrationDiagnostic;

	internal string AppliedRevision => _appliedRevision;

	internal string LastApplyDiagnostic { get; private set; } = "not-attempted";

	internal bool IsRegistered => _controlBrowser.Task.IsCompletedSuccessfully;

	/// <summary>Forgets the current control page so a reloaded or recreated one can register.</summary>
	internal void ResetRegistration()
	{
		if (Volatile.Read(ref _disposed) != 0)
		{
			return;
		}
		if (_controlBrowser.Task.IsCompleted)
		{
			_controlBrowser = new TaskCompletionSource<ChromiumWebBrowser>(TaskCreationOptions.RunContinuationsAsynchronously);
		}
		_appliedPolicyHash = null;
		_appliedRevision = "";
		_lastRegistrationDiagnostic = "not-attempted";
	}

	private bool Fail(string reason)
	{
		LastApplyDiagnostic = reason + " registration=" + _lastRegistrationDiagnostic;
		return false;
	}

	internal static string ConfigureCef(CefSettings settings, bool isolatedQa)
	{
		string extensionDirectory = ExtensionDirectory;
		ValidatePackage(extensionDirectory);
		string text = ComputePackageHash(extensionDirectory);
		Volatile.Write(ref _configuredPackageHash, text);
		settings.CefCommandLineArgs["load-extension"] = extensionDirectory;
		if (isolatedQa)
		{
			settings.CefCommandLineArgs.Remove("disable-extensions");
			settings.CefCommandLineArgs["disable-extensions-except"] = extensionDirectory;
		}
		return text;
	}

	internal async Task<bool> RegisterControlPageAsync(ChromiumWebBrowser browser, string url)
	{
		if (Volatile.Read(ref _disposed) != 0)
		{
			return RejectRegistration("controller-disposed");
		}
		if (browser.IsDisposed)
		{
			return RejectRegistration("browser-disposed");
		}
		if (!browser.IsBrowserInitialized)
		{
			return RejectRegistration("browser-not-initialized");
		}
		if (!IsControlUrl(url))
		{
			return RejectRegistration("not-control-url");
		}
		try
		{
			string currentHash = ComputePackageHash(ExtensionDirectory);
			string text = Volatile.Read(ref _configuredPackageHash);
			if (!string.Equals(currentHash, text, StringComparison.Ordinal))
			{
				return RejectRegistration("package-hash-mismatch configured=" + HashPrefix(text) + " current=" + HashPrefix(currentHash));
			}
			JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fFocusFenseDnrModule || null)").WaitAsync(TimeSpan.FromSeconds(5.0)).ConfigureAwait(continueOnCapturedContext: false);
			if (!javascriptResponse.Success || !(javascriptResponse.Result is string json))
			{
				return RejectRegistration("module-descriptor-unavailable");
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(json);
			JsonElement rootElement = jsonDocument.RootElement;
			if (rootElement.ValueKind != JsonValueKind.Object || !(rootElement.GetProperty("moduleId").GetString() == "focusfense.websocket.dnr") || rootElement.GetProperty("apiVersion").GetInt32() != 1 || !(rootElement.GetProperty("version").GetString() == "1.0.0") || !(rootElement.GetProperty("extensionId").GetString() == "jihaffpcabhjidbhehagcnmmebhmokkp"))
			{
				JsonElement value;
				JsonElement value2;
				JsonElement value3;
				JsonElement value4;
				string text2 = ((rootElement.ValueKind == JsonValueKind.Object) ? $"module={(rootElement.TryGetProperty("moduleId", out value) ? value.GetString() : "missing")},api={(rootElement.TryGetProperty("apiVersion", out value2) ? value2.ToString() : "missing")},version={(rootElement.TryGetProperty("version", out value3) ? value3.GetString() : "missing")},extensionMatch={rootElement.TryGetProperty("extensionId", out value4) && value4.GetString() == "jihaffpcabhjidbhehagcnmmebhmokkp"}" : "descriptor-not-object");
				return RejectRegistration("module-identity-mismatch " + text2);
			}
			_packageHash = currentHash;
			_controlBrowser.TrySetResult(browser);
			_lastRegistrationDiagnostic = "registered";
			return true;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidOperationException || ex is KeyNotFoundException || ex is TimeoutException) ? 1 : 0) != 0)
		{
			return RejectRegistration("validation-exception-" + ex.GetType().Name);
		}
	}

	internal bool IsRegisteredFor(ChromiumWebBrowser browser)
	{
		if (_controlBrowser.Task.IsCompletedSuccessfully)
		{
			return _controlBrowser.Task.Result == browser;
		}
		return false;
	}

	private bool RejectRegistration(string reason)
	{
		_lastRegistrationDiagnostic = reason;
		return false;
	}

	private static string HashPrefix(string hash)
	{
		if (hash.Length > 12)
		{
			return hash.Substring(0, 12);
		}
		return hash;
	}

	internal async Task<bool> ApplyAsync(FocusFenseDnrSnapshot snapshot, Action<string>? report = null)
	{
		if (Volatile.Read(ref _disposed) != 0)
		{
			return false;
		}
		await _applyGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			ChromiumWebBrowser browser = await _controlBrowser.Task.WaitAsync(TimeSpan.FromSeconds(12.0)).ConfigureAwait(continueOnCapturedContext: false);
			if (browser.IsDisposed || !browser.IsBrowserInitialized)
			{
				return Fail("control-browser-unavailable");
			}
			string currentHash = ComputePackageHash(ExtensionDirectory);
			if (_packageHash == null || !string.Equals(currentHash, _packageHash, StringComparison.Ordinal))
			{
				return Fail("package-hash-changed");
			}
			if (string.Equals(_appliedPolicyHash, snapshot.PolicyHash, StringComparison.Ordinal))
			{
				_appliedRevision = snapshot.Revision;
				return true;
			}
			string script = "window.__3fApplyFocusFenseDnr(" + FocusFenseWebSocketPolicy.SerializePolicy(snapshot) + "); true;";
			JavascriptResponse javascriptResponse = await browser.EvaluateScriptAsync(script).ConfigureAwait(continueOnCapturedContext: false);
			if (javascriptResponse.Success)
			{
				object result = javascriptResponse.Result;
				if (result is bool && (bool)result)
				{
					DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5.0);
					while (DateTimeOffset.UtcNow < deadline)
					{
						if (browser.IsDisposed || !browser.IsBrowserInitialized)
						{
							return false;
						}
						JavascriptResponse javascriptResponse2 = await browser.EvaluateScriptAsync("JSON.stringify(window.__3fFocusFenseDnrResult || null)").ConfigureAwait(continueOnCapturedContext: false);
						if (javascriptResponse2.Success && javascriptResponse2.Result is string text && text != "null")
						{
							using (JsonDocument jsonDocument = JsonDocument.Parse(text))
							{
								JsonElement rootElement = jsonDocument.RootElement;
								if (rootElement.TryGetProperty("ok", out var value) && value.GetBoolean())
								{
									if (!(rootElement.GetProperty("moduleId").GetString() == "focusfense.websocket.dnr") || rootElement.GetProperty("apiVersion").GetInt32() != 1 || !(rootElement.GetProperty("version").GetString() == "1.0.0") || !(rootElement.GetProperty("extensionId").GetString() == "jihaffpcabhjidbhehagcnmmebhmokkp") || !(rootElement.GetProperty("policyHash").GetString() == snapshot.PolicyHash) || !(rootElement.GetProperty("revision").GetString() == snapshot.Revision) || rootElement.GetProperty("appliedRuleCount").GetInt32() != snapshot.Rules.Count)
									{
										return Fail("acknowledgement-mismatch");
									}
									_appliedPolicyHash = snapshot.PolicyHash;
									_appliedRevision = snapshot.Revision;
									report?.Invoke($"module={"focusfense.websocket.dnr"}@{"1.0.0"} api={1} sha256={currentHash} rules={snapshot.Rules.Count} revision={snapshot.Revision}");
									return true;
								}
								return Fail("extension-rejected-policy");
							}
						}
						await Task.Delay(50).ConfigureAwait(continueOnCapturedContext: false);
					}
					return Fail("extension-no-response");
				}
			}
			return Fail("apply-script-failed");
		}
		catch (Exception ex) when (((ex is TimeoutException || ex is OperationCanceledException || ex is ObjectDisposedException || ex is InvalidOperationException || ex is IOException || ex is JsonException || ex is KeyNotFoundException) ? 1 : 0) != 0)
		{
			return Fail("exception-" + ex.GetType().Name);
		}
		finally
		{
			_applyGate.Release();
		}
	}

	internal static bool IsControlUrl(string url)
	{
		if (Uri.TryCreate(url, UriKind.Absolute, out Uri result) && result.Scheme == "chrome-extension" && result.Host.Equals("jihaffpcabhjidbhehagcnmmebhmokkp", StringComparison.OrdinalIgnoreCase))
		{
			return result.AbsolutePath.Equals("/control.html", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	internal static void ValidatePackage(string root)
	{
		string root2 = root;
		string[] source = new string[4] { "manifest.json", "background.js", "control.html", "control.js" };
		if (!Directory.Exists(root2) || source.Any((string name) => !File.Exists(Path.Combine(root2, name))))
		{
			throw new InvalidDataException("The bundled FocusFense DNR extension is incomplete.");
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(root2, "manifest.json")));
		JsonElement rootElement = jsonDocument.RootElement;
		string @string = rootElement.GetProperty("key").GetString();
		if (rootElement.GetProperty("manifest_version").GetInt32() != 3 || string.IsNullOrWhiteSpace(@string) || !rootElement.GetProperty("permissions").EnumerateArray().Any((JsonElement item) => item.GetString() == "declarativeNetRequest"))
		{
			throw new InvalidDataException("The bundled FocusFense DNR extension manifest is invalid.");
		}
		if (!string.Equals(ComputeExtensionId(@string), "jihaffpcabhjidbhehagcnmmebhmokkp", StringComparison.Ordinal))
		{
			throw new InvalidDataException("The bundled FocusFense DNR extension ID does not match its manifest key.");
		}
	}

	private static string ComputeExtensionId(string publicKey)
	{
		byte[] array = SHA256.HashData(Convert.FromBase64String(publicKey));
		char[] array2 = new char[32];
		for (int i = 0; i < 16; i++)
		{
			array2[i * 2] = (char)(97 + (array[i] >> 4));
			array2[i * 2 + 1] = (char)(97 + (array[i] & 0xF));
		}
		return new string(array2);
	}

	private static string ComputePackageHash(string root)
	{
		using IncrementalHash incrementalHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		foreach (string item in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order<string>(StringComparer.OrdinalIgnoreCase))
		{
			if ((new FileInfo(item).Attributes & FileAttributes.ReparsePoint) != 0)
			{
				throw new InvalidDataException("Extension package cannot contain reparse points.");
			}
			string text = Path.GetRelativePath(root, item).Replace('\\', '/');
			incrementalHash.AppendData(Encoding.UTF8.GetBytes(text + "\0"));
			byte[] array = File.ReadAllBytes(item);
			incrementalHash.AppendData(BitConverter.GetBytes(array.Length));
			incrementalHash.AppendData(array);
		}
		return Convert.ToHexString(incrementalHash.GetHashAndReset());
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) == 0)
		{
			_controlBrowser.TrySetCanceled();
		}
	}
}
