using System;
using System.Reflection;
using BepInEx.Logging;

namespace Invokyr.Mods
{
    internal static class LobbyToggle
    {
        internal static void Enable(ManualLogSource log)
        {
            try
            {
                var manager = Type.GetType("_200_Dev.Utility.Runtime.NetworkManager.VhsNetworkManager, vhs");
                var flag = manager?.GetProperty("MidGameJoinEnabled", BindingFlags.Public | BindingFlags.Static);
                if (flag?.PropertyType != typeof(bool) || flag.GetSetMethod() == null || flag.GetGetMethod() == null)
                {
                    log.LogWarning("Lobby Toggle unavailable. This Invokyr build lacks mid-game joining.");
                    return;
                }

                flag.SetValue(null, true);
                if ((bool)flag.GetValue(null)) log.LogInfo("LobbyToggle = True");
                else log.LogWarning("Invokyr did not apply LobbyToggle.");
            }
            catch (Exception ex)
            {
                log.LogWarning("Could not apply LobbyToggle. Other settings will still load. " + ex);
            }
        }
    }
}
