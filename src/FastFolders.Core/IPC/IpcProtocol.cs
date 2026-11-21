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
                        PipeDirection.InOut,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);

                    using var reader = new StreamReader(server);
                    using var writer = new StreamWriter(server) { AutoFlush = true };

                    string? line = await reader.ReadLineAsync(token);
                    if (!string.IsNullOrEmpty(line))
                    {
                        var msg = JsonSerializer.Deserialize<IpcMessage>(line);
                        if (msg != null)
                        {
                            MessageReceived?.Invoke(msg);
                            await writer.WriteLineAsync("OK");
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
                    await Task.Delay(200, token);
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
        public static bool Send(IpcMessage message, int timeoutMs = 2000)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", IpcProtocol.PipeName, PipeDirection.InOut);
                client.Connect(timeoutMs);

                using var writer = new StreamWriter(client) { AutoFlush = true };
                using var reader = new StreamReader(client);

                string json = JsonSerializer.Serialize(message);
                writer.WriteLine(json);

                string? response = reader.ReadLine();
                return response == "OK";
            }
            catch
            {
                return false;
            }
        }
    }
}
