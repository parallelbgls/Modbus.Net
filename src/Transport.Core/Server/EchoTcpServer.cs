using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace Transport.Server
{
    /// <summary>
    /// Shared echo-family TCP server: read one frame, decode via the injected
    /// codec, store the decoded data, echo the request back when decode
    /// succeeded. Servers for individual protocols were byte-for-byte
    /// identical; they derive from this base and only carry
    /// their name + default port.
    /// </summary>
    public abstract class EchoTcpServer : IDisposable
    {
        private readonly ILogger _logger;
        private readonly IProtocolCodec _codec;
        private readonly EchoDataStore _store;
        private TcpListener? _listener;
        private CancellationTokenSource? _cts;

        /// <summary>Display name used in log messages.</summary>
        protected abstract string DisplayName { get; }

        public bool IsRunning { get; private set; }

        public EchoDataStore Store => _store;

        /// <summary>Requested port (0 = OS-assigned).</summary>
        public int Port { get; }

        /// <summary>Actual bound port after StartAsync (useful when Port = 0).</summary>
        public int ActualPort => _listener is not null
            ? ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port
            : Port;

        protected EchoTcpServer(IProtocolCodec codec, EchoDataStore store, ILogger logger, int port)
        {
            _codec = codec;
            _store = store;
            _logger = logger;
            Port = port;
        }

        /// <summary>
        /// Starts the listener and returns immediately; the accept loop runs in
        /// the background (same fire-and-forget shape as ModbusTcpServer).
        /// </summary>
        public void Start()
        {
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Any, Port);
            _listener.Start();
            IsRunning = true;
            _logger.LogInformation("{Server} on {ActualPort}", DisplayName, ActualPort);
            _ = AcceptLoopAsync(_cts.Token);
        }

        public Task StartAsync(CancellationToken ct = default)
        {
            Start();
            return Task.CompletedTask;
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    TcpClient client = await _listener!.AcceptTcpClientAsync(ct);
                    _ = HandleClientAsync(client, ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { } // listener stopped
            catch (SocketException) { } // listener stopped mid-accept
        }

        public void Stop() { IsRunning = false; _cts?.Cancel(); _listener?.Stop(); }

        private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
        {
            using (client)
            {
                NetworkStream stream = client.GetStream();
                byte[] buffer = new byte[4096];
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        int read = await stream.ReadAsync(buffer, ct);
                        if (read == 0) break;
                        byte[] request = new byte[read];
                        Array.Copy(buffer, request, read);
                        byte[]? response = ProcessFrame(request);
                        if (response != null && response.Length > 0)
                            await stream.WriteAsync(response, ct);
                    }
                }
                catch (Exception ex) { _logger.LogDebug(ex, "{Server} handler", DisplayName); }
            }
        }

        private byte[]? ProcessFrame(byte[] frame)
        {
            try
            {
                ProtocolResponse resp = _codec.Decode(frame);
                if (resp.IsSuccess && resp.Data != null)
                    // Data 是 Memory<byte>?（可能切片视图），store 持有 byte[] →
                    // ToArray 物化 owned 副本（EchoDataStore 长期持有，不可存切片）。
                    _store.Write("last", resp.Data.Value.ToArray());
                return resp.IsSuccess ? frame : null;
            }
            catch { return null; }
        }

        public void Dispose() { Stop(); _listener?.Dispose(); _cts?.Dispose(); }
    }
}
