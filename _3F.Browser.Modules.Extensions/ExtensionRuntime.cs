using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CefSharp;
using CefSharp.DevTools;
using CefSharp.DevTools.Extensions;

namespace _3F.Browser.Modules.Extensions;

internal sealed class ExtensionRuntime
{
	private readonly ConcurrentDictionary<string, string> _loadedPaths = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private readonly string _dataRoot;

	private readonly SemaphoreSlim _mutation = new SemaphoreSlim(1, 1);

	public IReadOnlyCollection<string> LoadedIds => (IReadOnlyCollection<string>)(object)_loadedPaths.Values.ToArray();

	public ExtensionRuntime(string dataRoot)
	{
		_dataRoot = Path.GetFullPath(dataRoot);
	}

	public async Task<string> LoadAsync(IWebBrowser browser, string path)
	{
		if (!browser.IsBrowserInitialized)
		{
			throw new InvalidOperationException("Chromium is not initialized yet.");
		}
		string fullPath = Path.GetFullPath(path);
		if (!ExtensionStore.LoadPaths(_dataRoot).Contains<string>(fullPath, StringComparer.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("Only a hash-verified extension registered in the 3F store can be loaded.");
		}
		await _mutation.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			ExtensionRegistration registration = ExtensionStore.ReadInstalled(_dataRoot).FirstOrDefault((ExtensionRegistration entry) => string.Equals(Path.GetFullPath(Path.Combine(ExtensionStore.Root(_dataRoot), entry.RelativePath)), fullPath, StringComparison.OrdinalIgnoreCase));
			if ((object)registration == null)
			{
				throw new InvalidDataException("Extension registration was removed before runtime load.");
			}
			string hash = await HashTreeAsync(fullPath).ConfigureAwait(continueOnCapturedContext: false);
			if (!string.Equals(hash, registration.Sha256, StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidDataException("Extension contents changed after registration; runtime load rejected.");
			}
			if (_loadedPaths.TryGetValue(hash, out string value))
			{
				return value;
			}
			LoadUnpackedResponse loadUnpackedResponse;
			try
			{
				loadUnpackedResponse = await browser.GetDevToolsClient().Extensions.LoadUnpackedAsync(fullPath, false).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (DevToolsClientException ex) when (IsUnavailableExtensionMethod(ex))
			{
				throw new ExtensionLoadMethodUnavailableException("This CefSharp runtime does not expose DevTools Extensions.loadUnpacked; the extension remains registered but is not active.", ex);
			}
			if (string.IsNullOrWhiteSpace(loadUnpackedResponse.Id))
			{
				throw new InvalidDataException("Chromium did not return an extension ID.");
			}
			_loadedPaths[hash] = loadUnpackedResponse.Id;
			return loadUnpackedResponse.Id;
		}
		finally
		{
			_mutation.Release();
		}
	}

	public async Task<bool> RemoveAsync(IWebBrowser browser, string path)
	{
		if (!browser.IsBrowserInitialized)
		{
			return false;
		}
		string fullPath = Path.GetFullPath(path);
		await _mutation.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			string value = await HashTreeAsync(fullPath).ConfigureAwait(continueOnCapturedContext: false);
			string hash = value;
			if (!_loadedPaths.TryGetValue(hash, out string value2))
			{
				return false;
			}
			DevToolsMethodResponse devToolsMethodResponse;
			try
			{
				devToolsMethodResponse = await browser.GetDevToolsClient().Extensions.UninstallAsync(value2).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (DevToolsClientException ex) when (IsUnavailableExtensionMethod(ex))
			{
				throw new ExtensionLoadMethodUnavailableException("This CefSharp runtime does not expose DevTools Extensions.uninstall; the extension may still be active in this browser process.", ex);
			}
			if (devToolsMethodResponse.Success)
			{
				_loadedPaths.TryRemove(hash, out value);
			}
			return devToolsMethodResponse.Success;
		}
		finally
		{
			_mutation.Release();
		}
	}

	private static async Task<string> HashTreeAsync(string root)
	{
		string root2 = root;
		string[] array = Directory.EnumerateFiles(root2, "*", SearchOption.AllDirectories).OrderBy<string, string>((string path) => Path.GetRelativePath(root2, path), StringComparer.OrdinalIgnoreCase).ToArray();
		using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		string[] array2 = array;
		foreach (string path2 in array2)
		{
			if ((File.GetAttributes(path2) & FileAttributes.ReparsePoint) != 0)
			{
				throw new InvalidDataException("Extension source contains a reparse point.");
			}
			hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(root2, path2).Replace('\\', '/') + "\0"));
			FileStream stream = File.OpenRead(path2);
			try
			{
				IncrementalHash incrementalHash = hash;
				incrementalHash.AppendData(await SHA256.HashDataAsync(stream).ConfigureAwait(continueOnCapturedContext: false));
			}
			finally
			{
				if (stream != null)
				{
					await stream.DisposeAsync();
				}
			}
		}
		return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
	}

	private static bool IsUnavailableExtensionMethod(DevToolsClientException exception)
	{
		return exception.Message.Contains("Method not available", StringComparison.OrdinalIgnoreCase);
	}
}
