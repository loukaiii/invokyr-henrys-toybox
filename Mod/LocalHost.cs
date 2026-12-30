using System;
using _200_Dev.Settings;
using _200_Dev.UI.StartMenu;
using _200_Dev.UI.StartMenu.Menus.LobbyMenus;
using _200_Dev.Utility.Runtime.NetworkManager;
using Il2CppSystem.Net;
using Il2CppSystem.Net.Sockets;
using kcp2k;
using Mirror;

namespace Invokyr.Mods
{
    internal static class LocalHost
    {
        internal static void Start(CreateLobbyMenu menu)
        {
            if (NetworkServer.active || NetworkClient.active) return;
            var manager = VhsNetworkManager.Singleton;
            try
            {
                if (!manager || !manager.kcpTransportPrefab)
                    throw new InvalidOperationException("KCP unavailable.");
                var port = NetworkSettings.I?.port;
                var socket = Bind(string.IsNullOrEmpty(port) ? 7777 : int.Parse(port));
                bool listen = NetworkServer.listen;
                try
                {
                    // Skip Mirror's automatic listener. Only hand KCP an already bound socket.
                    NetworkServer.listen = false;
                    menu.PrepareConnectionAttempt();
                    manager.HostKcp(VhsNetworkManager.AutoKcpRoomCode, "");
                    if (!NetworkServer.active) throw new InvalidOperationException("KCP host did not start.");
                    Attach(Transport.active, socket);
                    socket = null;
                    manager.networkAddress = "127.0.0.1";
                    VhsNetworkManager.LastRoomCodeFormatted = "";
                }
                finally
                {
                    NetworkServer.listen = listen;
                    socket?.Close();
                }
            }
            catch (Exception error)
            {
                if (manager && NetworkServer.active) manager.StopHost();
                UnityEngine.Debug.LogWarning("Henry's Toybox could not start a local game. " + error);
                if (MenuManager.Instance)
                    MenuManager.Instance.ShowErrorOnCurrentSubmenu("Could not host on 127.0.0.1. Check the KCP port and try again.");
            }
        }

        internal static Socket Bind(int port)
        {
            var endpoint = new IPEndPoint(IPAddress.Loopback, port);
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(endpoint);
                socket.Blocking = false;
                return socket;
            }
            catch
            {
                socket.Close();
                throw;
            }
        }

        internal static void Attach(Transport transport, Socket socket)
        {
            var kcp = VhsNetworkManager.RealTransport(transport)?.TryCast<KcpTransport>();
            var server = kcp?.server;
            var address = socket.LocalEndPoint.Cast<IPEndPoint>();
            if (server == null || server.IsActive() || !address.Address.Equals(IPAddress.Loopback) ||
                address._port != kcp.Port)
                throw new InvalidOperationException("Unexpected local KCP endpoint.");

            // Mirror registered handlers on the outer transport. Forward the KCP events
            // without calling ServerStart, which can create a wildcard listener.
            if (transport.Pointer != kcp.Pointer)
            {
                var wrapper = transport.Cast<LatencySimulation>();
                if (wrapper.wrap?.Pointer != kcp.Pointer) throw new InvalidOperationException("Unexpected KCP wrapper.");
                kcp.OnServerConnectedWithAddress = wrapper.OnServerConnectedWithAddress;
                kcp.OnServerDisconnected = new Action<int>(wrapper.HandleServerDisconnected);
                kcp.OnServerDataReceived = wrapper.OnServerDataReceived;
                kcp.OnServerDataSent = wrapper.OnServerDataSent;
                kcp.OnServerError = wrapper.OnServerError;
                kcp.OnServerTransportException = wrapper.OnServerTransportException;
            }
            Common.ConfigureSocketBuffers(socket, server.config.RecvBufferSize, server.config.SendBufferSize);
            server.newClientEP = new IPEndPoint(IPAddress.Loopback, 0);
            server.socket = socket;
            if (server.socket?.Pointer != socket.Pointer || !transport.ServerActive())
                throw new InvalidOperationException("KCP did not retain the loopback socket.");
        }
    }
}
