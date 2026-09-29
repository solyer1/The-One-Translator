using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TheOneTranslator.Services
{
    public static class SingleInstanceIpcService
    {
        private const string PipeName = "TheOneTranslator_IPC_Pipe";

        /// <summary>
        /// Sends file paths to an already-running instance of the app via named pipe.
        /// Returns true if the existing instance acknowledged the message.
        /// </summary>
        public static bool TrySendToExistingInstance(string[] args, int timeoutMs = 2000)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
                client.Connect(timeoutMs);

                string json = JsonSerializer.Serialize(args ?? Array.Empty<string>());
                byte[] data = Encoding.UTF8.GetBytes(json + "\n");
                client.Write(data, 0, data.Length);
                client.Flush();

                // Wait for acknowledgment
                byte[] buf = new byte[64];
                int bytesRead = client.Read(buf, 0, buf.Length);
                string ack = Encoding.UTF8.GetString(buf, 0, bytesRead).Trim();
                return ack == "OK";
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Starts a background named-pipe server that listens for incoming file paths
        /// from new "Open with" invocations and dispatches them to the callback.
        /// </summary>
        public static void StartServer(Action<string[]> onArgsReceived, CancellationToken cancellationToken)
        {
            Task.Run(async () =>
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    NamedPipeServerStream? server = null;
                    try
                    {
                        server = new NamedPipeServerStream(
                            PipeName,
                            PipeDirection.InOut,
                            NamedPipeServerStream.MaxAllowedServerInstances,
                            PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous);

                        await server.WaitForConnectionAsync(cancellationToken);

                        // Read message
                        using var ms = new MemoryStream();
                        byte[] readBuf = new byte[4096];
                        int bytesRead;

                        do
                        {
                            bytesRead = await server.ReadAsync(readBuf, 0, readBuf.Length, cancellationToken);
                            if (bytesRead > 0)
                                ms.Write(readBuf, 0, bytesRead);
                        } while (bytesRead == readBuf.Length);

                        string line = Encoding.UTF8.GetString(ms.ToArray()).Trim();

                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            try
                            {
                                var args = JsonSerializer.Deserialize<string[]>(line);
                                if (args != null && args.Length > 0)
                                {
                                    onArgsReceived(args);
                                }
                            }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine($"Failed to parse IPC message: {ex.Message}");
                            }
                        }

                        // Send acknowledgment
                        byte[] ackBytes = Encoding.UTF8.GetBytes("OK\n");
                        await server.WriteAsync(ackBytes, 0, ackBytes.Length, cancellationToken);
                        await server.FlushAsync(cancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"IPC Server Error: {ex.Message}");
                        try { await Task.Delay(250, cancellationToken); } catch { break; }
                    }
                    finally
                    {
                        try { server?.Dispose(); } catch { }
                    }
                }
            }, cancellationToken);
        }
    }
}
