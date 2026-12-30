using _200_Dev.UI.StartMenu.Menus.LobbyMenus;
using _200_Dev.UI.UI_Navigation.NavElements;
using HarmonyLib;

namespace Invokyr.Mods
{
    [HarmonyPatch(typeof(CreateLobbyMenu))]
    internal static class LocalMenu
    {
        private static string _label;
        private static UINavElement _down;
        private static int _transport;

        internal static void Install(Harmony harmony) => harmony.PatchAll(typeof(LocalMenu));

        [HarmonyPostfix, HarmonyPatch(nameof(CreateLobbyMenu.OnToggle))]
        internal static void Open(CreateLobbyMenu __instance)
        {
            var settings = HenrysToybox.Current;
            var selector = __instance.accessTypeSelector;
            _label = settings.Local ? GameLanguage.Code switch
            {
                "de" => "Lokal", "it" => "Locale", "pl" => "Lokalnie",
                "ru" => "Локально", "uk" => "Локально", "ja" => "ローカル",
                "zh-CN" => "本地", "zh-TW" => "本機", "ko" => "로컬",
                _ => "Local"
            } : null;
            if (_label != null) selector.AddParameter(_label);

            // Use the selector callback so the visible controls and the host action agree.
            if (settings.DefaultLobbyType == "local" && _label != null)
                selector.SetCurrentParameter(selector.parameters.Count - 1, false);
            else if (settings.DefaultLobbyType == "private")
            {
                var terms = __instance.accessTypeTerms;
                for (int i = 0; i < terms.Length; ++i)
                    if (CreateLobbyMenu.AccessTypeOf(terms[i]) == "private")
                    {
                        selector.SetCurrentParameter(i, false);
                        break;
                    }
            }
        }

        [HarmonyPrefix, HarmonyPatch(nameof(CreateLobbyMenu.OnAccessTypeChanged))]
        private static bool Select(CreateLobbyMenu __instance, string __0)
        {
            if (_label == null) return true;
            if (__0 != _label)
            {
                if (__instance.currentAccessType == "local") Restore(__instance);
                return true;
            }
            if (__instance.currentAccessType == "local") return false;
            __instance.currentAccessType = "local";
            var selector = __instance.accessTypeSelector;
            _down = selector.Neighbours.DownNeighbour;
            selector.SetDownNeighbour(__instance.lobbyButton, true);
            var network = __instance.transportSelector;
            _transport = network && network.gameObject.activeSelf ? network.currentIndex : -1;
            if (network) network.gameObject.SetActive(false);
            if (__instance.advancedSettingsRow) __instance.advancedSettingsRow.gameObject.SetActive(false);
            if (__instance.advancedSettingsWarning) __instance.advancedSettingsWarning.SetActive(false);
            foreach (var row in __instance._publicRoomElements) row.gameObject.SetActive(false);
            foreach (var row in __instance._privateRoomElements) row.gameObject.SetActive(false);
            __instance._content.ReloadLayoutRecursive();
            return false;
        }

        private static void Restore(CreateLobbyMenu menu)
        {
            menu.accessTypeSelector.SetDownNeighbour(_down, true);
            _down = null;
            if (menu.advancedSettingsRow) menu.advancedSettingsRow.gameObject.SetActive(true);
            if (_transport < 0) return;
            menu.transportSelector.gameObject.SetActive(true);
            menu.transportSelector.SetCurrentParameter(_transport, false);
        }

        [HarmonyPostfix, HarmonyPatch(nameof(CreateLobbyMenu.OnUntoggle))]
        internal static void Close(CreateLobbyMenu __instance)
        {
            if (_label == null) return;
            if (__instance.currentAccessType == "local") Restore(__instance);
            _label = null;
            __instance.accessTypeSelector.SetParameterTermsQuietly(__instance.accessTypeTerms);
            __instance.currentAccessType = CreateLobbyMenu.AccessTypeOf(__instance.accessTypeSelector.GetCurrentParameter());
        }

        [HarmonyPrefix, HarmonyPatch(nameof(CreateLobbyMenu.OnLobbyButtonClicked))]
        private static bool Host(CreateLobbyMenu __instance)
        {
            if (_label == null || __instance.accessTypeSelector.GetCurrentParameter() != _label)
                return __instance.currentAccessType != "local";
            LocalHost.Start(__instance);
            return false;
        }
    }
}
