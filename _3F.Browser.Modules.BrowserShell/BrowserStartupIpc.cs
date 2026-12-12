using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace _3F.Browser.Modules.BrowserShell;

/// <summary>
/// Starts the single-instance URL listener immediately after the mutex is acquired,
/// before slow Chromium initialization. Requests are queued until the main form is ready.
/// </summary>
internal sealed class BrowserStartupIpc : IDisposable
{
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new CancellationTokenSource();
    private readonly TaskCompletionSource<bool> _listenerReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _sync = new object();
    private readonly Queue<string> _pending = new Queue<string>();
    private readonly Task _serverTask;
    private Action<string>? _dispatch;
    private bool _disposed;

    private BrowserStartupIpc(string dataRoot)
    {
        _pipeName = BrowserInstanceIpc.GetPipeName(dataRoot);
        _serverTask = Task.Run(ListenLoopAsync);
        try
        {
            if (!_listenerReady.Task.Wait(TimeSpan.FromSeconds(5)))
            {
                Dispose();
                throw new TimeoutException("3F Browser IPC listener did not become ready within five seconds.");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public static BrowserStartupIpc Start(string dataRoot) => new BrowserStartupIpc(dataRoot);

    public void Bind(MainForm mainForm)
    {
        if (mainForm == null) throw new ArgumentNullException(nameof(mainForm));
        string[] queued;
        Action<string> dispatch;
        lock (_sync)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(BrowserStartupIpc));
            dispatch = _dispatch = payload => DispatchToForm(mainForm, payload);
            queued = _pending.ToArray();
            _pending.Clear();
        }

        foreach (string payload in queued)
        {
            dispatch(payload);
        }
    }

    private bool Accept(string payload)
    {
        Action<string>? dispatch;
        lock (_sync)
        {
            if (_disposed) return false;
            dispatch = _dispatch;
            if (dispatch == null)
            {
                _pending.Enqueue(payload);
                return true;
            }
        }

        dispatch(payload);
        return true;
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

                _listenerReady.TrySetResult(true);
                await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);

                using StreamReader reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
                using StreamWriter writer = new StreamWriter(server, Encoding.UTF8, leaveOpen: true);
                string? line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                bool accepted = line != null;
                if (line != null)
                {
                    try
                    {
                        // Empty launch requests still activate the existing browser window.
                        accepted = Accept(line.Trim());
                    }
                    catch (Exception ex)
                    {
                        accepted = false;
                        Program.QaLog($"startup IPC dispatch failed: {ex.Message}");
                    }
                }

                await writer.WriteLineAsync(accepted ? "ACK" : "NACK").ConfigureAwait(false);
                await writer.FlushAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _listenerReady.TrySetException(ex);
                Program.QaLog($"startup IPC server loop error: {ex.Message}");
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

    private static void DispatchToForm(MainForm form, string payload)
    {
        if (form.IsDisposed) return;
        if (!form.IsHandleCreated)
        {
            EventHandler? handleCreated = null;
            handleCreated = (_, _) =>
            {
                form.HandleCreated -= handleCreated;
                DispatchToForm(form, payload);
            };
            form.HandleCreated += handleCreated;
            return;
        }

        if (form.InvokeRequired)
        {
            try
            {
                form.BeginInvoke(new Action(() => DispatchToForm(form, payload)));
            }
            catch (InvalidOperationException ex)
            {
                Program.QaLog($"startup IPC could not post to main form: {ex.Message}");
            }
            return;
        }

        if (payload.StartsWith(BrowserInstanceIpc.AppLaunchPrefix, StringComparison.Ordinal))
        {
            string[] parts = payload.Split('|');
            form.OpenWebAppWindow(
                parts.Length > 1 ? parts[1] : null,
                parts.Length > 2 ? parts[2] : null,
                parts.Length > 3 ? parts[3] : null);
        }
        else
        {
            form.OpenExternalUrl(payload);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }

        _cts.Cancel();
        try
        {
            using NamedPipeClientStream unblock = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut);
            unblock.Connect(50);
        }
        catch
        {
        }

        try
        {
            _serverTask.Wait(TimeSpan.FromMilliseconds(300));
        }
        catch
        {
        }

        _cts.Dispose();
    }
}
