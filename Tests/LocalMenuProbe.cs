using System;
using _200_Dev.UI;
using _200_Dev.UI.StartMenu.Menus.LobbyMenus;
using _200_Dev.UI.UI_Navigation.NavElements;
using _200_Dev.UI.UI_Navigation.NavElements.InputFields;
using _200_Dev.UI.UI_Navigation.NavElements.NavBoxes;
using _200_Dev.UI.UI_Navigation.NavElements.Parameters;
using I2.Loc;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;

namespace Invokyr.Mods.Tests
{
    internal static class LocalMenuProbe
    {
        // Exercise the real carousel and its change callback without a clickable host button.
        internal static void Run(Action<bool, string> check)
        {
            var root = new GameObject("Inactive access selector");
            root.SetActive(false);
            T Add<T>() where T : Component
            {
                var child = new GameObject(typeof(T).Name);
                child.transform.SetParent(root.transform, false);
                return child.AddComponent(Il2CppType.Of<T>()).Cast<T>();
            }

            var menu = Add<CreateLobbyMenu>();
            menu._content = Add<NavBox>();
            menu.lobbyButton = Add<NavButton>();
            menu.advancedSettingsRow = Add<NavBox>();
            menu._roomNameInputField = Add<NavInputField>();
            menu._passwordInputField = Add<NavInputField>();
            var room = menu._roomNameInputField.gameObject;
            var friends = Add<NavBox>().gameObject;
            menu._publicRoomElements = new();
            menu._publicRoomElements.Add(room.transform);
            menu._privateRoomElements = new();
            menu._privateRoomElements.Add(friends.transform);
            var label = Add<SimulatorText>();
            label.text = label.GetComponent(Il2CppType.Of<TextMeshProUGUI>()).Cast<TextMeshProUGUI>();
            label.localize = label.GetComponent(Il2CppType.Of<Localize>()).Cast<Localize>();
            var selector = menu.accessTypeSelector = Add<NavSelectorParameter>();
            selector.parameterText = label;
            selector.SetDownNeighbour(menu._roomNameInputField, true);
            menu.accessTypeTerms = new[] { "QA/public", "QA/private" };
            selector.SetParameterTermsQuietly(menu.accessTypeTerms);
            selector.add_ParameterChangedEvent(new Action<string>(menu.OnAccessTypeChanged));

            var settings = HenrysToybox.Current;
            var initial = settings.DefaultLobbyType;
            int index = initial == "local" ? 2 : initial == "private" ? 1 : 0;
            for (int i = 0; i < 2; i++)
            {
                selector.SetCurrentParameter(0, false);
                LocalMenu.Open(menu);
                check(selector.parameters.Count == (settings.Local ? 3 : 2) &&
                      menu.currentAccessType == initial && selector.currentIndex == index,
                      "opens with " + initial + " selected");
                check(room.activeSelf == (initial == "public") && friends.activeSelf == (initial == "private") &&
                      menu.advancedSettingsRow.gameObject.activeSelf == (initial != "local"), "initial rows match selection");
                if (!settings.Local)
                {
                    selector.SetCurrentParameter(1 - index, false);
                    check(menu.currentAccessType != initial && selector.parameters.Count == 2, "switch between online choices");
                    LocalMenu.Close(menu);
                    continue;
                }
                selector.SetCurrentParameter(2, false);
                check(menu.currentAccessType == "local" &&
                      label.text.text == selector.GetCurrentParameter() && !string.IsNullOrEmpty(label.text.text),
                      "selects the visible Local choice");
                check(!room.activeSelf && !friends.activeSelf && !menu.advancedSettingsRow.gameObject.activeSelf &&
                      selector.Neighbours.DownNeighbour == menu.lobbyButton, "Local hides online controls and navigates to Create");
                selector.SetCurrentParameter(0, false);
                check(menu.currentAccessType == "public" && room.activeSelf && !friends.activeSelf &&
                      menu.advancedSettingsRow.gameObject.activeSelf && selector.Neighbours.DownNeighbour == menu._roomNameInputField,
                      "Public restores native controls and navigation");
                selector.SetCurrentParameter(1, false);
                check(menu.currentAccessType == "private" && !room.activeSelf && friends.activeSelf, "Private shows native rows");
                selector.SetCurrentParameter(2, false);
                check(menu.currentAccessType == "local" && !friends.activeSelf, "return to Local from Private");
                LocalMenu.Close(menu);
                check(selector.parameters.Count == 2 && menu.currentAccessType == "public" &&
                      selector.Neighbours.DownNeighbour == menu._roomNameInputField, "close restores original choices and navigation");
            }
            UnityEngine.Object.DestroyImmediate(root);
        }
    }
}
