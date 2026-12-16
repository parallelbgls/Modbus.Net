using System.Collections.Concurrent;

namespace Transport.Server
{
    /// <summary>
    /// Shared key/value byte store for the echo-family TCP servers. All
    /// protocol-specific stores were byte-for-byte identical
    /// ConcurrentDictionary wrappers, so they derive from this single base.
    /// </summary>
    public class EchoDataStore
    {
        private readonly ConcurrentDictionary<string, byte[]> _store = new();

        public byte[]? Read(string key) { _store.TryGetValue(key, out byte[]? v); return v; }

        public void Write(string key, byte[] data) { _store[key] = data; }
    }
}
