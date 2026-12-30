using System;
using Mirror;
using UnityEngine;
using _200_Dev.Utility.Runtime.NetworkManager;
using Object = UnityEngine.Object;

namespace Invokyr.Mods.Tests
{
    internal static class LobbyProbe
    {
        internal static void Run(Action<bool, string> check, bool enabled)
        {
            if (!Application.isBatchMode || NetworkServer.active || NetworkClient.active ||
                NetworkClient.connection != null || NetworkServer.connections.Count != 0)
                throw new InvalidOperationException("Run the lobby probe only in the disconnected batch player.");

            check(VhsNetworkManager.MidGameJoinEnabled == enabled, "Startup lobby flag = " + enabled);
            check(!VhsNetworkManager.SessionSupportsMidGameJoin, "A disconnected guest has no host session");
            var loading = NetworkServer.isLoadingScene;
            var root = new GameObject("Inactive lobby test");
            root.SetActive(false);
            try
            {
                // Simulate the host role without starting a transport, registering handlers
                // or publishing an open/closed state to Steam.
                var auth = root.AddComponent<VHS_Authenticator>();
                NetworkServer.active = true;
                check(VhsNetworkManager.SessionSupportsMidGameJoin == enabled, "Host uses the startup lobby flag");
                NetworkServer.isLoadingScene = true;
                check(VhsNetworkManager.SrvJoinAdmissionClosed == enabled, "Late joins wait for scene loading");
                NetworkServer.isLoadingScene = false;
                check(!VhsNetworkManager.SrvJoinAdmissionClosed, "Idle server has no scene admission barrier");

                auth.CanJoin = true;
                auth.SrvRestrictJoin();
                check(auth.HasStartedSession && auth.SrvRunStarted, "Native board-open boundary reached");
                check(auth.CanJoin == enabled, "Native lobby availability after board opens = " + enabled);
            }
            finally
            {
                NetworkServer.isLoadingScene = loading;
                NetworkServer.active = false;
                Object.Destroy(root);
            }
        }
    }
}
