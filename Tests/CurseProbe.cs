using System;
using _200_Dev.BoardGameLogic.Curse;
using Il2CppSystem.Collections.Generic;
using Mirror;
using UnityEngine;
using User;
using Info = _200_Dev.BoardGameLogic.Curse.CurseManager.FAlterationTypeInfo;

namespace Invokyr.Mods.Tests
{
    internal static class CurseProbe
    {
        internal static void Run(Action<bool, string> check, EnhancedEditor.Tag soloTag)
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the curse probe only in the isolated batch player.");

            var root = new GameObject("Inactive curse draw probe");
            var oldUsers = UserInstancesManager.Instance;
            var random = UnityEngine.Random.state;
            root.SetActive(false);
            try
            {
                var manager = root.AddComponent<CurseManager>();
                var pool = new List<Info>();
                manager.alterationTypesInfo = pool;
                // The non-generic interface accepts boxed IL2CPP structs.
                var entries = pool.Cast<Il2CppSystem.Collections.IList>();
                void Add(EAlterationType type, bool excluded = false) => entries.Add(new Info
                {
                    alterationType = type,
                    playerPercent = 100,
                    excludeFromDicePool = excluded,
                    _tags = new EnhancedEditor.TagGroup()
                });
                Add(EAlterationType.SHAREDLIFE);
                Add(EAlterationType.NEARDEATH);
                Add(EAlterationType.VANISHING, true);
                Add(EAlterationType.REDUCEDHEAL, true);
                Add(EAlterationType.DARKNESS);

                bool onlyDarkness = true;
                for (int i = 0; i < 32; ++i)
                    onlyDarkness &= manager.TryGetRandomAlterationType(out var type) && type == EAlterationType.DARKNESS;
                check(onlyDarkness, "Only Darkness is drawn when the other eligible curses have zero weight");
                var users = root.AddComponent<UserInstancesManager>();
                UserInstancesManager.Instance = users;
                users._userInstances.Add(1, root.AddComponent<UserInstance>());
                // Put the restriction on the only positive entry so an ignored tag fails deterministically.
                pool[4]._tags.AddTag(soloTag);
                check(users.Count == 1 && !manager.TryGetRandomAlterationType(out _),
                    "A solo host cannot roll a multiplayer-only curse");
                users._userInstances.Clear();
                pool.RemoveAt(4);
                check(!manager.TryGetRandomAlterationType(out _),
                    "All eligible curses disabled returns no draw, even with excluded entries present");
                NetworkServer.active = false;
                check(manager.TryGetRandomAlterationType(out var native) &&
                    native is EAlterationType.SHAREDLIFE or EAlterationType.NEARDEATH,
                    "A non-host rolls eligible entries regardless of configured weights");
            }
            finally
            {
                NetworkServer.active = true;
                UserInstancesManager.Instance = oldUsers;
                UnityEngine.Random.state = random;
                UnityEngine.Object.Destroy(root);
            }
        }
    }
}
