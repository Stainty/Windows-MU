using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FastFolders.Core.IPC
{
    public class IpcMessage
    {
        public string Command { get; set; } = "";
        public string Payload { get; set; } = "";
    }

    public class ImportIpcPayload
    {
        public string ContainerPath { get; set; } = "";
        public List<string> Files { get; set; } = new();
        public bool CopyOnly { get; set; } = false;
    }

    public static class IpcProtocol
    {
        public static string PipeName => $"FastFolders_Pipe_{Environment.UserName}";
    }

    public class IpcServer : IDisposable
    {
        private CancellationTokenSource? _cts;
        private Task? _listenTask;

        public event Action<IpcMessage>? MessageReceived;

        public void Start()
        {
            _cts = new CancellationTokenSource();
            _listenTask = Task.Run(() => ListenLoop(_cts.Token));
        }

        private async Task ListenLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                NamedPipeServerStream? server = null;
                try
                {
                    server = new NamedPipeServerStream(
                        IpcProtocol.PipeName,
                        PipeDirection.In,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);

                    var accepted = server;
                    server = null; // Ownership transferred to client task
                    _ = Task.Run(() => HandleClientAsync(accepted, token), token);
                }
                catch (OperationCanceledException)
                {
                    server?.Dispose();
                    break;
                }
                catch
                {
                    server?.Dispose();
                    if (token.IsCancellationRequested) break;
                    await Task.Delay(50, token);
                }
            }
        }

        private async Task HandleClientAsync(NamedPipeServerStream server, CancellationToken token)
        {
            using (server)
            {
                if (token.IsCancellationRequested) return;
                CancellationTokenSource? timeoutCts = null;
                try
                {
                    timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeoutCts.CancelAfter(3000);
                    using var reader = new StreamReader(server);
                    string? line = await reader.ReadLineAsync(timeoutCts.Token);
                    if (!string.IsNullOrEmpty(line))
                    {
                        var msg = JsonSerializer.Deserialize<IpcMessage>(line);
                        if (msg != null)
                        {
                            MessageReceived?.Invoke(msg);
                        }
                    }
                }
                catch { }
                finally
                {
                    timeoutCts?.Dispose();
                }
            }
        }

        public void Dispose()
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
    }

    public static class IpcClient
    {
        public static bool Send(IpcMessage message, int timeoutMs = 4000)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", IpcProtocol.PipeName, PipeDirection.Out);
                client.Connect(timeoutMs);

                using var writer = new StreamWriter(client) { AutoFlush = true };
                string json = JsonSerializer.Serialize(message);
                writer.WriteLine(json);
                client.WaitForPipeDrain();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
