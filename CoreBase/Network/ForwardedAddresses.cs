using System.Collections.Concurrent;

namespace DOL.Network
{
    /// <summary>
    /// Real addresses of clients that reach the game port through an in-process bridge (the WebSocket bridge connects
    /// over loopback, so the socket only shows 127.0.0.1). Keyed by the bridge's local port of that loopback connection.
    /// </summary>
    public static class ForwardedAddresses
    {
        private static readonly ConcurrentDictionary<int, string> _byPort = new();

        public static void Register(int loopbackPort, string address) => _byPort[loopbackPort] = address;
        public static void Unregister(int loopbackPort) => _byPort.TryRemove(loopbackPort, out _);
        public static bool TryGet(int loopbackPort, out string address) => _byPort.TryGetValue(loopbackPort, out address);
    }
}
