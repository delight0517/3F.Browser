using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace _3F.Browser.Modules.BrowserShell;

internal static class BrowserInstanceIpc
{
	public static string GetPipeName(string dataRoot)
	{
		string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataRoot))).Substring(0, 16);
		return "3F.Browser.IPC." + hash;
	}

	public const string AppLaunchPrefix = "__3F_APP__|";

	public static string EncodeAppLaunchPayload(string? appUrl, string? appId, string? appName)
	{
		return string.Join("|", new[]
		{
			"__3F_APP__",
			appUrl ?? string.Empty,
			appId ?? string.Empty,
			appName ?? string.Empty
		});
	}

	public static bool TrySendUrlToRunningInstance(string? url, string dataRoot, int timeoutMs = 1500)
	{
		try
		{
			string pipeName = GetPipeName(dataRoot);
			using NamedPipeClientStream client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
			client.Connect(timeoutMs);
			using StreamWriter writer = new StreamWriter(client, Encoding.UTF8, leaveOpen: true);
			using StreamReader reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);
			writer.WriteLine(url ?? string.Empty);
			writer.Flush();
			string? response = reader.ReadLine();
			return response == "ACK";
		}
		catch (Exception ex)
		{
			Program.QaLog($"IPC TrySendUrlToRunningInstance failed: {ex.Message}");
			return false;
		}
	}

	public static IDisposable StartServer(MainForm mainForm, string dataRoot)
	{
		return new ServerInstance(mainForm, dataRoot);
	}

	private sealed class ServerInstance : IDisposable
	{
		private readonly MainForm _mainForm;
		private readonly string _pipeName;
		private readonly CancellationTokenSource _cts = new CancellationTokenSource();
		private readonly Task _serverTask;

		public ServerInstance(MainForm mainForm, string dataRoot)
		{
			_mainForm = mainForm;
			_pipeName = GetPipeName(dataRoot);
			_serverTask = Task.Run(ListenLoopAsync);
		}

		private async Task ListenLoopAsync()
		{
			while (!_cts.IsCancellationRequested)
			{
				try
				{
					using NamedPipeServerStream server = new NamedPipeServerStream(
						_pipeName,
						PipeDirection.InOut,
						NamedPipeServerStream.MaxAllowedServerInstances,
						PipeTransmissionMode.Byte,
						PipeOptions.Asynchronous);

					await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);

					using (StreamReader reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true))
					using (StreamWriter writer = new StreamWriter(server, Encoding.UTF8, leaveOpen: true))
					{
						string? line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
						await writer.WriteLineAsync("ACK").ConfigureAwait(false);
						await writer.FlushAsync(_cts.Token).ConfigureAwait(false);

						string? targetUrl = string.IsNullOrWhiteSpace(line) ? null : line.Trim();
						if (targetUrl != null && targetUrl.StartsWith(AppLaunchPrefix, StringComparison.Ordinal))
						{
							string[] parts = targetUrl.Split('|');
							string? appUrl = parts.Length > 1 ? parts[1] : null;
							string? appId = parts.Length > 2 ? parts[2] : null;
							string? appName = parts.Length > 3 ? parts[3] : null;
							_mainForm.OpenWebAppWindow(appUrl, appId, appName);
						}
						else
						{
							_mainForm.OpenExternalUrl(targetUrl);
						}
					}
				}
				catch (OperationCanceledException)
				{
					break;
				}
				catch (Exception ex)
				{
					Program.QaLog($"IPC server loop error: {ex.Message}");
					try
					{
						await Task.Delay(200, _cts.Token).ConfigureAwait(false);
					}
					catch (OperationCanceledException)
					{
						break;
					}
				}
			}
		}

		public void Dispose()
		{
			_cts.Cancel();
			try
			{
				// Attempt a quick connection to unblock any waiting server stream
				using (NamedPipeClientStream dummy = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut))
				{
					dummy.Connect(50);
				}
			}
			catch
			{
			}
			_cts.Dispose();
		}
	}
}
