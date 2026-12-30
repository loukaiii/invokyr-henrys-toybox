using System;
using System.Linq;
using _200_Dev.Settings;
using _200_Dev.UI.StartMenu.Menus.LobbyMenus;
using _200_Dev.Utility.Runtime.NetworkManager;
using HarmonyLib;
using Il2CppInterop.Runtime;
using kcp2k;
using Mirror;
using UnityEngine;

namespace Invokyr.Mods.Tests
{
    internal static class LocalProbe
    {
        private static bool NoLoadingScreen() => false;

        private static bool ListenOnly()
        {
            if (NetworkServer.listen || !VhsNetworkManager.Singleton.IsUsingKcpTransport)
                return false;
            NetworkServer.Listen(2);
            return false;
        }

        internal static void Run(Action<bool, string> check)
        {
            check(HenrysToybox.Current.Local && !NetworkServer.active && !NetworkClient.active, "local test setup");
            foreach (var name in new[] { "OnToggle", "OnUntoggle", "OnAccessTypeChanged", "OnLobbyButtonClicked" })
            {
                var target = AccessTools.DeclaredMethod(typeof(CreateLobbyMenu), name);
                check(Harmony.GetPatchInfo(target)?.Owners.Contains("invokyr.mods.henrystoybox.local") == true, name);
            }
            var before = Transport.active;
            var manager = NetworkManager.singleton;
            var previous = NetworkSettings.I;
            bool listen = NetworkServer.listen;
            var patches = new Harmony("local.clockqa.isolatedhost");
            var gameObject = new GameObject("Local transport test");
            gameObject.SetActive(false);
            try
            {
                var kcp = gameObject.AddComponent<KcpTransport>();
                kcp.Awake();
                var wrapper = gameObject.AddComponent<LatencySimulation>();
                wrapper.wrap = kcp;
                var host = gameObject.AddComponent<VhsNetworkManager>();
                host.kcpTransportPrefab = gameObject;
                host.transport = wrapper;
                NetworkManager.singleton = host;
                NetworkSettings.I = ScriptableObject.CreateInstance(Il2CppType.Of<NetworkSettings>()).Cast<NetworkSettings>();
                NetworkSettings.I.port = "27777";
                var menu = gameObject.AddComponent<CreateLobbyMenu>();
                // Exercise the shipped KCP host path up to Mirror's listener, without loading a scene.
                patches.Patch(AccessTools.DeclaredMethod(typeof(LobbyMenu), nameof(LobbyMenu.PrepareConnectionAttempt)),
                    prefix: new HarmonyMethod(typeof(LocalProbe), nameof(NoLoadingScreen)));
                patches.Patch(AccessTools.DeclaredMethod(typeof(NetworkManager), nameof(NetworkManager.StartHost)),
                    prefix: new HarmonyMethod(typeof(LocalProbe), nameof(ListenOnly)));
                NetworkServer.listen = true;
                LocalHost.Start(menu);
                check(NetworkServer.active && NetworkServer.listen && host.IsUsingKcpTransport &&
                    host.networkAddress == "127.0.0.1" && kcp.Port == 27777, "local host startup restored the Mirror listen flag");
                var socket = kcp.server.socket;
                bool refused = false;
                try { LocalHost.Bind(kcp.Port).Close(); }
                catch (Exception) { refused = true; }
                check(refused, "occupied loopback port refused");
                check(wrapper.ServerActive() &&
                    socket.LocalEndPoint.ToString() == "127.0.0.1:" + kcp.Port,
                    "KCP loopback only " + socket.LocalEndPoint.ToString());
                check(kcp.OnServerConnectedWithAddress != null && kcp.OnServerDataReceived != null,
                    "wrapper connected KCP callbacks");
                bool connected = false;
                kcp.OnClientConnected = new Action(() => connected = true);
                kcp.ClientConnect("127.0.0.1");
                var deadline = Environment.TickCount64 + 3000;
                while ((!connected || NetworkServer.connections.Count == 0) && Environment.TickCount64 < deadline)
                {
                    kcp.ClientEarlyUpdate();
                    kcp.ClientLateUpdate();
                    wrapper.ServerEarlyUpdate();
                    wrapper.ServerLateUpdate();
                    System.Threading.Thread.Sleep(5);
                }
                check(connected && NetworkServer.connections.Count == 1, "same-machine KCP handshake reached Mirror");
                kcp.ClientDisconnect();
                wrapper.ServerEarlyUpdate();
                NetworkServer.Shutdown();
                check(!kcp.ServerActive(), "KCP stopped");
                LocalHost.Bind(kcp.Port).Close();
                check(!NetworkServer.active && !NetworkClient.active, "loopback port released");
            }
            finally
            {
                if (NetworkServer.active) NetworkServer.Shutdown();
                patches.UnpatchSelf();
                NetworkSettings.I = previous;
                NetworkManager.singleton = manager;
                NetworkServer.listen = listen;
                Transport.active = before;
                UnityEngine.Object.Destroy(gameObject);
            }
            LocalMenuProbe.Run(check);
        }
    }
}
