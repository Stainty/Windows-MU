using System;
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
                try
                {
                    using var server = new NamedPipeServerStream(
                        IpcProtocol.PipeName,
                        PipeDirection.In,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);

                    using var reader = new StreamReader(server);
                    string? line = await reader.ReadLineAsync(token);

                    if (!string.IsNullOrEmpty(line))
                    {
                        var msg = JsonSerializer.Deserialize<IpcMessage>(line);
                        if (msg != null)
                        {
                            _ = Task.Run(() =>
                            {
                                try
                                {
                                    MessageReceived?.Invoke(msg);
                                }
                                catch { }
                            });
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    if (token.IsCancellationRequested) break;
                    await Task.Delay(50, token);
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
