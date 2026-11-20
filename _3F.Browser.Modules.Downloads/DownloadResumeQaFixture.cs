using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace _3F.Browser.Modules.Downloads;

internal sealed class DownloadResumeQaFixture : IDisposable
{
	internal const string Host = "3f-resume.qa.invalid";

	private const int PayloadLength = 10485760;

	private const int ChunkLength = 8192;

	private static readonly byte[] Payload = CreatePayload();

	private readonly TcpListener _listener;

	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	private readonly ConcurrentDictionary<int, TcpClient> _clients = new ConcurrentDictionary<int, TcpClient>();

	private readonly ConcurrentBag<Task> _workers = new ConcurrentBag<Task>();

	private readonly ConcurrentQueue<long> _rangeStarts = new ConcurrentQueue<long>();

	private readonly bool _dropFirstResponse;

	private readonly bool _failFirstRangeAfterDrop;

	private int _droppedFirstResponse;

	private int _failedFirstRange;

	private Task? _acceptLoop;

	private int _nextClientId;

	private int _disposed;

	internal int Port { get; }

	internal int RequestCount => _rangeStarts.Count;

	internal IReadOnlyList<long> RangeStarts => _rangeStarts.ToArray();

	internal string ExpectedSha256 => Convert.ToHexString(SHA256.HashData(Payload)).ToLowerInvariant();

	internal long Length => Payload.LongLength;

	internal Uri DownloadUri => new Uri($"http://{"3f-resume.qa.invalid"}:{Port}/10MB.bin");

	internal DownloadResumeQaFixture(bool dropFirstResponse = false, bool failFirstRangeAfterDrop = false)
	{
		_dropFirstResponse = dropFirstResponse;
		_failFirstRangeAfterDrop = failFirstRangeAfterDrop;
		_listener = new TcpListener(IPAddress.Loopback, 0);
		_listener.Start(8);
		Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
		_acceptLoop = AcceptLoopAsync(_stop.Token);
	}

	private async Task AcceptLoopAsync(CancellationToken token)
	{
		try
		{
			while (!token.IsCancellationRequested)
			{
				TcpClient tcpClient = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(continueOnCapturedContext: false);
				tcpClient.NoDelay = true;
				int num = Interlocked.Increment(ref _nextClientId);
				_clients[num] = tcpClient;
				_workers.Add(HandleClientAsync(num, tcpClient, token));
			}
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
		}
		catch (ObjectDisposedException) when (token.IsCancellationRequested)
		{
		}
		catch (SocketException) when (token.IsCancellationRequested)
		{
		}
	}

	private async Task HandleClientAsync(int id, TcpClient client, CancellationToken token)
	{
		using (client)
		{
			_ = 8;
			try
			{
				NetworkStream stream = client.GetStream();
				try
				{
					using (StreamReader reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, 2048, leaveOpen: true))
					{
						string requestLine = await reader.ReadLineAsync(token).ConfigureAwait(continueOnCapturedContext: false);
						if (string.IsNullOrWhiteSpace(requestLine))
						{
							goto end_IL_0097;
						}
						Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
						string text;
						while (!string.IsNullOrEmpty(text = await reader.ReadLineAsync(token).ConfigureAwait(continueOnCapturedContext: false)))
						{
							int num = text.IndexOf(':');
							if (num > 0)
							{
								string key = text.Substring(0, num).Trim();
								string text2 = text;
								int num2 = num + 1;
								headers[key] = text2.Substring(num2, text2.Length - num2).Trim();
							}
						}
						if (!requestLine.StartsWith("GET /10MB.bin ", StringComparison.OrdinalIgnoreCase))
						{
							await WriteResponseAsync(stream, "404 Not Found", "Content-Length: 0\r\n", ReadOnlyMemory<byte>.Empty, token).ConfigureAwait(continueOnCapturedContext: false);
							goto end_IL_0097;
						}
						long start = ParseRangeStart(headers);
						if (start < 0 || start >= Payload.LongLength)
						{
							await WriteResponseAsync(stream, "416 Range Not Satisfiable", $"Content-Range: bytes */{Payload.Length}\r\nContent-Length: 0\r\nAccept-Ranges: bytes\r\n", ReadOnlyMemory<byte>.Empty, token).ConfigureAwait(continueOnCapturedContext: false);
							goto end_IL_0097;
						}
						_rangeStarts.Enqueue(start);
						if (_failFirstRangeAfterDrop && start > 0 && Interlocked.CompareExchange(ref _failedFirstRange, 1, 0) == 0)
						{
							await WriteResponseAsync(stream, "503 Service Unavailable", "Content-Length: 0\r\nConnection: close\r\n", ReadOnlyMemory<byte>.Empty, token).ConfigureAwait(continueOnCapturedContext: false);
							goto end_IL_0097;
						}
						string status = ((start == 0L) ? "200 OK" : "206 Partial Content");
						long value = Payload.LongLength - start;
						string value2 = ((start == 0L) ? string.Empty : $"Content-Range: bytes {start}-{Payload.Length - 1}/{Payload.Length}\r\n");
						string headers2 = $"Content-Type: application/octet-stream\r\nContent-Disposition: attachment; filename=\"3f-resume-qa.bin\"\r\nContent-Length: {value}\r\nAccept-Ranges: bytes\r\nETag: \"3f-resume-qa-v1\"\r\n{value2}Connection: close\r\n";
						await WriteResponseAsync(stream, status, headers2, ReadOnlyMemory<byte>.Empty, token).ConfigureAwait(continueOnCapturedContext: false);
						bool dropThisResponse = _dropFirstResponse && start == 0L && Interlocked.CompareExchange(ref _droppedFirstResponse, 1, 0) == 0;
						int num3 = (dropThisResponse ? 262144 : Payload.Length);
						int responseEnd = Math.Min(Payload.Length, checked((int)start + num3));
						for (int offset = checked((int)start); offset < responseEnd; offset += 8192)
						{
							if (token.IsCancellationRequested)
							{
								break;
							}
							int length = Math.Min(8192, responseEnd - offset);
							await stream.WriteAsync(Payload.AsMemory(offset, length), token).ConfigureAwait(continueOnCapturedContext: false);
							await Task.Delay(2, token).ConfigureAwait(continueOnCapturedContext: false);
						}
						if (dropThisResponse)
						{
							try
							{
								client.Client.LingerState = new LingerOption(enable: true, 0);
							}
							catch (SocketException)
							{
							}
						}
						goto end_IL_0053;
						end_IL_0097:;
					}
					return;
					end_IL_0053:;
				}
				finally
				{
					if (stream != null)
					{
						await stream.DisposeAsync();
					}
				}
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
			}
			catch (Exception ex3) when (((ex3 is IOException || ex3 is SocketException || ex3 is ObjectDisposedException || ex3 is OperationCanceledException) ? 1 : 0) != 0)
			{
			}
			finally
			{
				_clients.TryRemove(id, out TcpClient _);
			}
		}
	}

	private static long ParseRangeStart(IReadOnlyDictionary<string, string> headers)
	{
		if (!headers.TryGetValue("Range", out string value))
		{
			return 0L;
		}
		if (!value.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
		{
			return -1L;
		}
		int num = value.IndexOf('-', 6);
		if (num >= 0 || !long.TryParse(value.AsSpan(6), out var result))
		{
			if (num < 0 || !long.TryParse(value.AsSpan(6, num - 6), out var result2))
			{
				return -1L;
			}
			return result2;
		}
		return Math.Max(0L, Payload.LongLength - result);
	}

	private static async Task WriteResponseAsync(NetworkStream stream, string status, string headers, ReadOnlyMemory<byte> body, CancellationToken token)
	{
		byte[] bytes = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n{headers}\r\n");
		await stream.WriteAsync(bytes, token).ConfigureAwait(continueOnCapturedContext: false);
		if (!body.IsEmpty)
		{
			await stream.WriteAsync(body, token).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	private static byte[] CreatePayload()
	{
		byte[] array = new byte[10485760];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = (byte)((uint)(i * 31 + 7) & 0xFFu);
		}
		return array;
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}
		_stop.Cancel();
		_listener.Stop();
		foreach (TcpClient value in _clients.Values)
		{
			try
			{
				value.Dispose();
			}
			catch (ObjectDisposedException)
			{
			}
		}
		try
		{
			_acceptLoop?.Wait(TimeSpan.FromSeconds(3.0));
		}
		catch (AggregateException)
		{
		}
		try
		{
			Task.WhenAll(_workers.ToArray()).Wait(TimeSpan.FromSeconds(3.0));
		}
		catch (AggregateException)
		{
		}
		_stop.Dispose();
	}
}
