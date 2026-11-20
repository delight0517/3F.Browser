using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace _3F.Browser.Modules.BrowserShell;

internal sealed class ThreeFControlServer : IDisposable
{
	private readonly string _pipeName;

	private static readonly TimeSpan PipeRetryDelay = TimeSpan.FromMilliseconds(250.0);

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		PropertyNameCaseInsensitive = true
	};

	private readonly MainForm _form;

	private readonly string _dataRoot;

	private readonly byte[] _token = RandomNumberGenerator.GetBytes(32);

	private CancellationTokenSource? _stop;

	private Task? _acceptTask;

	private string TokenPath => Path.Combine(_dataRoot, "Integrations", "OnlyChat.token");

	public event Action<string>? StatusChanged;

	public ThreeFControlServer(MainForm form, string dataRoot)
	{
		_form = form;
		_dataRoot = Path.GetFullPath(dataRoot);
		_pipeName = ThreeFPipeIdentity.Resolve(_dataRoot);
	}

	public void Start()
	{
		if (_stop == null)
		{
			_stop = new CancellationTokenSource();
			Program.QaLog("Only Chat named-pipe listener starting");
			CancellationToken token = _stop.Token;
			_acceptTask = Task.Run(() => AcceptLoopAsync(token));
		}
	}

	public string EnableForOnlyChat(string? currentUrl)
	{
		if (_stop == null)
		{
			Start();
		}
		string tokenPath = TokenPath;
		Directory.CreateDirectory(Path.GetDirectoryName(tokenPath));
		byte[] bytes = Encoding.UTF8.GetBytes(Convert.ToBase64String(_token));
		using (FileStream fileStream = new FileStream(tokenPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
		{
			fileStream.Write(bytes);
			fileStream.Flush(flushToDisk: true);
		}
		string text = Path.Combine(_dataRoot, "Integrations", "OnlyChat.endpoint.json");
		string text2 = text + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			File.WriteAllText(text2, JsonSerializer.Serialize(new
			{
				schemaVersion = 1,
				pipeName = _pipeName,
				processId = Environment.ProcessId,
				dataRoot = _dataRoot
			}, JsonOptions), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			File.Move(text2, text, overwrite: true);
		}
		finally
		{
			if (File.Exists(text2))
			{
				File.Delete(text2);
			}
		}
		Program.QaLog("Only Chat bridge token written to the app-local integration path");
		string text3 = ((currentUrl == null) ? "" : ("\n\nCurrent tab: " + currentUrl));
		this.StatusChanged?.Invoke("Only Chat browser bridge ready · 3F owns navigation, no desktop input");
		return "Only Chat 3F browser bridge is enabled for the current Windows account." + text3;
	}

	public void DisableForOnlyChat()
	{
		_stop?.Cancel();
		_stop?.Dispose();
		_stop = null;
		try
		{
			if (File.Exists(TokenPath))
			{
				File.Delete(TokenPath);
			}
		}
		catch (IOException)
		{
		}
		string path = Path.Combine(_dataRoot, "Integrations", "OnlyChat.endpoint.json");
		try
		{
			if (File.Exists(path))
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(path));
				if (jsonDocument.RootElement.TryGetProperty("processId", out var value) && value.TryGetInt32(out var value2) && value2 == Environment.ProcessId && jsonDocument.RootElement.TryGetProperty("pipeName", out var value3) && value3.GetString() == _pipeName)
				{
					File.Delete(path);
				}
			}
		}
		catch (Exception ex2) when (((ex2 is IOException || ex2 is UnauthorizedAccessException || ex2 is JsonException || ex2 is InvalidOperationException) ? 1 : 0) != 0)
		{
		}
		this.StatusChanged?.Invoke("Only Chat browser bridge disabled");
	}

	private async Task AcceptLoopAsync(CancellationToken cancellationToken)
	{
		bool contentionReported = false;
		while (!cancellationToken.IsCancellationRequested)
		{
			NamedPipeServerStream pipe = null;
			try
			{
				pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 16384, 16384);
				contentionReported = false;
				Program.QaLog("Only Chat named-pipe instance ready");
				await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
				Program.QaLog("Only Chat named-pipe client connected");
				await HandleClientAsync(pipe, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				pipe?.Dispose();
				break;
			}
			catch (IOException)
			{
				pipe?.Dispose();
				if (!contentionReported)
				{
					Program.QaLog("Only Chat named-pipe instance unavailable; retrying after backoff");
					contentionReported = true;
				}
				await DelayAfterPipeFailureAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (ObjectDisposedException)
			{
				pipe?.Dispose();
				await DelayAfterPipeFailureAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (Exception ex4) when (((ex4 is UnauthorizedAccessException || ex4 is InvalidDataException || ex4 is JsonException) ? 1 : 0) != 0)
			{
				this.StatusChanged?.Invoke("Only Chat bridge rejected request · " + ex4.GetType().Name);
				pipe?.Dispose();
			}
			catch (Exception ex5)
			{
				Program.QaLog("Only Chat named-pipe listener error type=" + ex5.GetType().Name);
				this.StatusChanged?.Invoke("Only Chat browser bridge unavailable · " + ex5.GetType().Name);
				pipe?.Dispose();
				if (!cancellationToken.IsCancellationRequested)
				{
					await Task.Delay(250, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
		}
	}

	private static async Task DelayAfterPipeFailureAsync(CancellationToken cancellationToken)
	{
		if (cancellationToken.IsCancellationRequested)
		{
			return;
		}
		try
		{
			await Task.Delay(PipeRetryDelay, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
		}
	}

	private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
	{
		using (pipe)
		{
			using StreamReader reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 4096, leaveOpen: true);
			using StreamWriter writer = new StreamWriter(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 4096, leaveOpen: true)
			{
				AutoFlush = true
			};
			string text = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			if (text == null || text.Length > 65536)
			{
				return;
			}
			ThreeFControlRequest request = JsonSerializer.Deserialize<ThreeFControlRequest>(text, JsonOptions);
			Program.QaLog("Only Chat request received operation=" + (request?.Operation ?? "invalid"));
			if ((object)request == null || request.Version != 1 || !FixedTokenEquals(request.Token))
			{
				Program.QaLog("Only Chat request rejected by version/token validation");
				await writer.WriteLineAsync(JsonSerializer.Serialize(new ThreeFControlResponse(Ok: false, "unauthorized"), JsonOptions)).ConfigureAwait(continueOnCapturedContext: false);
				return;
			}
			try
			{
				object data = await OnUiAsync(() => DispatchAsync(request), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
				Program.QaLog("Only Chat request completed operation=" + request.Operation);
				await writer.WriteLineAsync(JsonSerializer.Serialize(new ThreeFControlResponse(Ok: true, null, data), JsonOptions)).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (Exception ex) when (((ex is InvalidOperationException || ex is ArgumentException || ex is IOException || ex is InvalidDataException || ex is TimeoutException) ? 1 : 0) != 0)
			{
				Program.QaLog("Only Chat request failed operation=" + request.Operation + " type=" + ex.GetType().Name);
				await writer.WriteLineAsync(JsonSerializer.Serialize(new ThreeFControlResponse(Ok: false, ex.Message), JsonOptions)).ConfigureAwait(continueOnCapturedContext: false);
			}
		}
	}

	private bool FixedTokenEquals(string supplied)
	{
		try
		{
			return CryptographicOperations.FixedTimeEquals(_token, Convert.FromBase64String(supplied));
		}
		catch (FormatException)
		{
			return false;
		}
	}

	private Task<object?> DispatchAsync(ThreeFControlRequest request)
	{
		return request.Operation switch
		{
			"status" => Task.FromResult((object)_form.GetControlStatus()), 
			"navigate" => NavigateAsync(request.Url, request.TabId), 
			"close" => CloseAsync(request.TabId), 
			"read" => ReadAsync(request.TabId), 
			"aria" => AriaAsync(request.TabId), 
			"act" => ActAsync(request.Action, request.TabId), 
			_ => throw new ArgumentException("Unknown 3F browser operation."), 
		};
	}

	private async Task<object?> NavigateAsync(string? value, string? tabId)
	{
		Uri result;
		bool flag = !Uri.TryCreate(value, UriKind.Absolute, out result);
		if (!flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
			flag = !flag2;
		}
		if (flag)
		{
			throw new ArgumentException("Only absolute HTTP/HTTPS URLs are supported.");
		}
		return await _form.OpenControlTabAsync(result.AbsoluteUri, tabId).ConfigureAwait(continueOnCapturedContext: true);
	}

	private async Task<object?> CloseAsync(string? tabId)
	{
		return await _form.CloseControlTabAsync(tabId).ConfigureAwait(continueOnCapturedContext: true);
	}

	private async Task<object?> ReadAsync(string? tabId)
	{
		return await _form.ReadControlPageAsync(tabId).ConfigureAwait(continueOnCapturedContext: true);
	}

	private async Task<object?> AriaAsync(string? tabId)
	{
		return await _form.GetControlAriaAsync(tabId).ConfigureAwait(continueOnCapturedContext: true);
	}

	private async Task<object?> ActAsync(string? action, string? tabId)
	{
		return await _form.ActControlPageAsync(action ?? "", tabId).ConfigureAwait(continueOnCapturedContext: true);
	}

	private Task<T> OnUiAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
	{
		Func<Task<T>> action2 = action;
		if (_form.IsDisposed || !_form.IsHandleCreated)
		{
			throw new InvalidOperationException("3F browser is closing.");
		}
		TaskCompletionSource<T> completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		_form.BeginInvoke(async delegate
		{
			try
			{
				TaskCompletionSource<T> taskCompletionSource = completion;
				taskCompletionSource.TrySetResult(await action2().ConfigureAwait(continueOnCapturedContext: true));
			}
			catch (Exception exception)
			{
				completion.TrySetException(exception);
			}
		});
		return completion.Task.WaitAsync(TimeSpan.FromSeconds(30.0), cancellationToken);
	}

	public void Dispose()
	{
		DisableForOnlyChat();
	}
}
