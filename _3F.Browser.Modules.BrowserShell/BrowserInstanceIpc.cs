using System;
using System.IO;
using System.IO.Pipes;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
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

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool AllowSetForegroundWindow(uint processId);

	private static void GrantForegroundPermissionToServer(NamedPipeClientStream client)
	{
		try
		{
			if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out uint serverProcessId) || serverProcessId == 0)
			{
				Program.QaLog($"IPC foreground handoff target lookup failed error={Marshal.GetLastWin32Error()}");
				return;
			}

			bool granted = AllowSetForegroundWindow(serverProcessId);
			Program.QaLog($"IPC foreground handoff granted={granted} targetPid={serverProcessId} error={(granted ? 0 : Marshal.GetLastWin32Error())}");
		}
		catch (Exception ex)
		{
			Program.QaLog($"IPC foreground handoff failed type={ex.GetType().Name}");
		}
	}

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

	public static bool TrySendUrlToRunningInstance(string? url, string dataRoot, int timeoutMs = 5000)
	{
		string pipeName = GetPipeName(dataRoot);
		int boundedTimeoutMs = Math.Clamp(timeoutMs, 500, 15000);
		long deadline = Environment.TickCount64 + boundedTimeoutMs;
		Exception? lastConnectFailure = null;

		while (Environment.TickCount64 < deadline)
		{
			int remainingMs = (int)Math.Max(1, deadline - Environment.TickCount64);
			using NamedPipeClientStream client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
			try
			{
				client.Connect(Math.Min(250, remainingMs));
			}
			catch (TimeoutException ex)
			{
				lastConnectFailure = ex;
				Thread.Sleep(Math.Min(100, Math.Max(1, remainingMs)));
				continue;
			}
			catch (IOException ex)
			{
				lastConnectFailure = ex;
				Thread.Sleep(Math.Min(100, Math.Max(1, remainingMs)));
				continue;
			}
			catch (Exception ex)
			{
				Program.QaLog($"IPC TrySendUrlToRunningInstance connect failed: {ex.Message}");
				ShowForwardingFailure();
				return false;
			}

			try
			{
				// The shell-launched secondary process owns the foreground grant; pass it to the single instance before it handles the sign-in URL.
				GrantForegroundPermissionToServer(client);
				using StreamWriter writer = new StreamWriter(client, Encoding.UTF8, leaveOpen: true);
				using StreamReader reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);
				writer.WriteLine(url ?? string.Empty);
				writer.Flush();

				int responseTimeoutMs = Math.Max(150, Math.Min(1000, (int)Math.Max(1, deadline - Environment.TickCount64)));
				string? response = reader.ReadLineAsync()
					.WaitAsync(TimeSpan.FromMilliseconds(responseTimeoutMs))
					.GetAwaiter()
					.GetResult();
				if (response == "ACK")
				{
					return true;
				}
				Program.QaLog($"IPC TrySendUrlToRunningInstance received {response ?? "no"} acknowledgement; not replaying a connected request.");
				ShowForwardingFailure();
				return false;
			}
			catch (Exception ex)
			{
				// The request may already have been accepted. Do not replay it and open duplicate tabs.
				Program.QaLog($"IPC TrySendUrlToRunningInstance acknowledgement failed after connect: {ex.Message}");
				ShowForwardingFailure();
				return false;
			}
		}

		Program.QaLog($"IPC TrySendUrlToRunningInstance could not connect within {boundedTimeoutMs}ms: {lastConnectFailure?.Message ?? "no listener"}");
		ShowForwardingFailure();
		return false;
	}

	private static void ShowForwardingFailure()
	{
		if (!Environment.UserInteractive) return;
		string[] arguments = Environment.GetCommandLineArgs();
		if (Array.Exists(arguments, argument => argument.StartsWith("--qa", StringComparison.OrdinalIgnoreCase))) return;
		try
		{
			System.Windows.Forms.MessageBox.Show(
				"3F Browser가 요청을 전달하지 못했어요. 브라우저 창이 열려 있는지 확인한 뒤 다시 시도해 주세요.",
				"3F Browser 연결",
				System.Windows.Forms.MessageBoxButtons.OK,
				System.Windows.Forms.MessageBoxIcon.Information);
		}
		catch
		{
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

