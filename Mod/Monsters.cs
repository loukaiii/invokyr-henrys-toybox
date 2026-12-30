using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using BoardGame.Elements;
using Entities;
using Entities.Monster;
using Entities.Monster._100_Brain.Mixins;
using Entities.Player;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Mirror;
using UnityEngine;
using _200_Dev.Database.HouseRule;
using _200_Dev.Entities.Interfaces;
using _200_Dev.Entities.Monsters;
using _200_Dev.Entities.Monsters.Behaviours.Sens;
using _200_Dev.Entities.Monsters.Behaviours.States;
using _200_Dev.Entities.Monsters.Behaviours._500_Nodes.Modifier.Sensors;
using Invoked = BoardGame.Elements.SOFaceResultInvoke.EInvokedEntity;
using Status = Unity.Behavior.Node.Status;
using VolumeEvents = Il2CppSystem.Collections.Generic.List<HearingSenseManager.VolumeEvent>;

namespace Invokyr.Mods
{
    internal static class MonsterSpawns
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic |
                                              BindingFlags.Instance | BindingFlags.DeclaredOnly;

        internal static void Install(Harmony harmony, ManualLogSource log)
        {
            var block = new HarmonyMethod(typeof(MonsterSpawns), nameof(AllowSpawn));
            int installed = 0;
            int missed = 0;

            bool Patch(Type type, string name, Type[] args = null, bool isStatic = false,
                string prefix = null, string postfix = null)
            {
                try
                {
                    var flags = isStatic ? (Declared & ~BindingFlags.Instance) | BindingFlags.Static : Declared;
                    var target = name == null ? FindCallback(type) :
                        type.GetMethod(name, flags, null, args ?? Type.EmptyTypes, null);
                    if (target == null || target.IsGenericMethod || target.IsAbstract ||
                        target.ReturnType != (postfix == nameof(DisallowSpawns) ? typeof(bool) : typeof(void)))
                        throw new MissingMethodException(type.FullName, name ?? "event callback");
                    if (postfix != null)
                        harmony.Patch(target, postfix: new HarmonyMethod(typeof(MonsterSpawns), postfix));
                    else
                        harmony.Patch(target, prefix: prefix == null ? block : new HarmonyMethod(typeof(MonsterSpawns), prefix));
                    installed++;
                    return true;
                }
                catch (Exception error)
                {
                    missed++;
                    log.LogWarning("Monster filter skipped " + type.FullName + "." +
                                   (name ?? "event callback") + ": " + error.Message);
                    return false;
                }
            }

            // These events enqueue one spawn-only action during the intro. Leave CliOnBegin,
            // its narration, completion callbacks, objectives and item distribution intact.
            // Both the initial action and the resume path run before any NetworkServer.Spawn.
            foreach (var type in new[]
            {
                typeof(GED_Alpinist), typeof(GED_Crocodile), typeof(GED_CursedPlayer), typeof(GED_Diver),
                typeof(GED_GameRoomPenguin), typeof(GED_GameRoomWeeping), typeof(GED_Horseman),
                typeof(GED_Hunter), typeof(GED_MoneyGuy), typeof(GED_Penguin), typeof(GED_Pharaoh),
                typeof(GED_Plant), typeof(GED_SandWorm), typeof(GED_Snowman), typeof(GED_WeepingAngels),
                typeof(GED_WeepingRoom), typeof(GED_Yeti)
            })
            {
                Patch(type, null);
                Patch(type, "SrvResume");
            }
            Patch(typeof(GED_WeepingRoom), "SrvOnEndCompleted"); // spawns a second group
            Patch(typeof(GED_Joker), null);
            Patch(typeof(GED_Parrot), null);

            // Named producers serve both the initial event and its resume. A zero count
            // would spawn a hive at every valid point because Bee Swarm decrements first.
            // Wandering Dice are invulnerable score pickups. Leave their event alone.
            Patch(typeof(GED_BeeSwarm), "SrvSpawnHives");
            Patch(typeof(GED_DoorMonster), "SrvHandleSpawn");
            Patch(typeof(GED_Kraken), "SrvSpawnKraken");
            Patch(typeof(GED_SkeletonExplorer), "SrvStartWaves");
            Patch(typeof(GED_Spider), "SrvHandleSpawn", new[] { typeof(int) });
            Patch(typeof(GED_TVGhost), "SpawnTvs");

            // The puzzle callers immediately dereference the monster wrapper. Substitute
            // ordinary doors at each caller instead of returning null from the shared factory.
            Patch(typeof(DeadlyQuestionManager), "SrvAskQuestion", prefix: nameof(AskQuestion));
            if (Patch(typeof(BonneteauRoom), null, postfix: nameof(LockDecoys)))
                Patch(typeof(BonneteauRoom), "SrvInitBonneteau", prefix: nameof(SetUpShuffle));

            // Skip registration, not the manager's Update, which also samples leaderboard data.
            Patch(typeof(GameEventManager), "SrvTryRegisterRespawn",
                new[] { typeof(MonsterEntity), typeof(int), typeof(int), typeof(float) });
            Patch(typeof(HouseRuleCursedDeath), "SrvOnPlayerDeath", new[] { typeof(PlayerEntity) }, true);
            Patch(typeof(SOFaceResultInvoke), "SrvSpawnAtPosition",
                new[] { typeof(Vector3), typeof(Invoked), typeof(bool), typeof(bool), typeof(LayerMask) },
                true, nameof(AllowInvoke));
            // Mod callers such as Twitch Mimics poll this flag. Also guard the two stock
            // producers above because a native build can inline the getter or have no event.
            Patch(typeof(GameEventData), "get_DisallowMonsterSpawn", postfix: nameof(DisallowSpawns));

            log.LogInfo("Host monster filter installed " + installed + " hooks. " + missed + " skipped.");
        }

        private static MethodInfo FindCallback(Type type)
        {
            // IL2CPP renumbers callbacks after unrelated source changes. The two capture-free
            // lambdas live on the compiler singleton. Never guess between multiple matches.
            var prefix = type == typeof(BonneteauRoom) ? "_AddUnlockDoorSequence_b__" : "_CliOnBegin_b__";
            if (type == typeof(GED_Joker) || type == typeof(GED_Parrot))
                type = type.GetNestedType("__c", BindingFlags.Public | BindingFlags.NonPublic);
            if (type == null) return null;
            MethodInfo match = null;
            foreach (var method in type.GetMethods(Declared))
            {
                if (!method.Name.StartsWith(prefix, StringComparison.Ordinal) ||
                    method.ReturnType != typeof(void) || method.GetParameters().Length != 0) continue;
                if (match != null) return null;
                match = method;
            }
            return match;
        }

        private static Door SpawnDoor(Door prefab, Transform anchor, bool locked)
        {
            // Both rooms already use this network prefab for their correct answer. Include
            // the lock in Mirror's initial state so guests never see a usable wrong door.
            var door = UnityEngine.Object.Instantiate((UnityEngine.Object)prefab, anchor.position, anchor.rotation).Cast<Door>();
            if (locked) door.SrvLockDoor();
            NetworkServer.Spawn(door.gameObject, null);
            return door;
        }

        private static bool AskQuestion(DeadlyQuestionManager __instance)
        {
            if (AllowSpawn()) return true;
            var manager = __instance;
            if (!manager._doorPrefab || !manager._doorAnchor1 || !manager._doorAnchor2 || !manager._doorAnchor3)
                return true;
            var prefab = manager._doorPrefab.GetComponent(Il2CppType.Of<Door>())?.Cast<Door>();
            if (!prefab) return true;
            if (!manager.TryGetRandomQuestion(out var question, true)) return false;
            var answers = question.SrvGetPropositions();
            if (answers == null || answers.Length < 3) return false;

            // Use the generated Mirror setters, including the host's UI hooks. Register each
            // door in the original teardown list so suspend and resume need no special case.
            manager.Network_question = question.Question;
            manager.Network_proposition1 = answers[0].description;
            manager.Network_proposition2 = answers[1].description;
            manager.Network_proposition3 = answers[2].description;
            manager._srvSpawnedObjects.Add(SpawnDoor(prefab, manager._doorAnchor1, !answers[0].correct).gameObject);
            manager._srvSpawnedObjects.Add(SpawnDoor(prefab, manager._doorAnchor2, !answers[1].correct).gameObject);
            manager._srvSpawnedObjects.Add(SpawnDoor(prefab, manager._doorAnchor3, !answers[2].correct).gameObject);
            manager.Network_isActive = true;
            manager.RegisterToBoardSoldIdolCallback(true);
            return false;
        }

        private static bool SetUpShuffle(BonneteauRoom __instance)
        {
            if (AllowSpawn()) return true;
            var room = __instance;
            var spots = room._spots;
            if (!room._doorPrefab || spots == null || spots.Count == 0) return true;
            for (int i = 0; i < spots.Count; i++)
                if (spots[i] == null || !spots[i].DoorAnchor) return true;
            int prize = UnityEngine.Random.Range(0, spots.Count);
            room.Network_validDoorIndex = prize;
            room.ApplyTrapBackstops(prize);
            for (int i = 0; i < spots.Count; i++)
                room.RegisterDoor(i, SpawnDoor(room._doorPrefab, spots[i].DoorAnchor, true));
            return false;
        }

        private static void LockDecoys(BonneteauRoom __instance)
        {
            // The original shuffle callback unlocks every door. Restore the wrong locks
            // synchronously before Mirror sends the next update. Keep its timing, lights,
            // blocker and correct door event untouched.
            if (AllowSpawn()) return;
            var doors = __instance._doors;
            int prize = __instance.Network_validDoorIndex;
            if (doors == null || prize < 0 || prize >= doors.Count) return;
            for (int i = 0; i < doors.Count; i++)
                if (i != prize && doors[i]) doors[i].SrvLockDoor();
        }

        private static bool AllowSpawn() => !HenrysToybox.Current.DisableMonsterSpawns || !NetworkServer.active;

        private static bool AllowInvoke(Invoked __1) =>
            AllowSpawn() || (__1 != Invoked.MONSTER && __1 != Invoked.CURSED_PLAYER);

        private static void DisallowSpawns(GameEventData __instance, ref bool __result)
        {
            if (__result || AllowSpawn()) return;
            // A release linker can fold identical one-field getters into the same
            // native function. Check the real receiver before overriding its flag.
            if (IL2CPP.il2cpp_class_is_assignable_from(Il2CppClassPointerStore<GameEventData>.NativeClassPtr,
                    IL2CPP.il2cpp_object_get_class(__instance.Pointer)))
                __result = true;
        }
    }

    internal static class MonsterStats
    {
        internal enum Stat { Speed, Health, Damage, SightRange, HearingRange }

        // Use the figurine names for the collection monsters and the entity names for the rest.
        // IL2CPP can hand us a wrapper typed as Entity even for a concrete monster.
        private static readonly (string Key, string Class)[] Types =
        {
            ("Alpinist", "AlpinistMonsterEntity"), ("BeeSwarm", "BeeSwarmMonsterEntity"),
            ("Crocodile", "CrocoMonsterEntity"), ("CursedPlayer", "CursedPlayer"),
            ("DoorMonster", "DoorMonsterEntity"), ("Horseman", "HorsemanMonsterEntity"),
            ("Hunter", "HunterEntity"), ("Mimic", "MimicMonsterEntity"),
            ("MoneyGuy", "MoneyGuyMonsterEntity"), ("Penguin", "PenguinMonsterEntity"),
            ("Pharaoh", "PharaohMonsterEntity"), ("SandWorm", "SandWormMonsterEntity"),
            ("Snowman", "SnowmanMonsterEntity"), ("Spider", "SpiderMonsterEntity"),
            ("WeepingAngel", "WeepingAngelMonsterEntity"), ("Yeti", "YetiEntity"),
            ("TVGhost", "TVGhostMonsterEntity"), ("Kraken", "Kraken"),
            ("Skeleton", "SkeletonExplorerEntity"), ("Diver", "DiverMonsterEntity"),
            ("ClosetMonster", "ClosetMonsterEntity"), ("GhostHead", "GhostHeadEntity"),
            ("Joker", "JokerEntity"), ("Parrot", "ParrotEntity"), ("SkullKid", "SkullKidMonsterEntity"),
            ("Teddy", "TeddyEntity"), ("WanderingDice", "WanderingDiceEntity")
        };

        private static readonly Dictionary<string, float[]> Profiles = new(StringComparer.Ordinal);
        private static readonly Dictionary<IntPtr, float[]> Classes = new();
        private static readonly string[] Names = Enum.GetNames(typeof(Stat));
        private static readonly Slot[] Slots = new Slot[Names.Length];
        private static ManualLogSource _log;
        private static bool _warned;

        // Only discard the bindings after the plugin has removed its Harmony hooks.
        internal static void Reset()
        {
            Profiles.Clear();
            Classes.Clear();
            Array.Clear(Slots, 0, Slots.Length);
            _log = null;
            _warned = false;
        }

        internal static void Install(Harmony harmony, ManualLogSource log, Func<string, string, float> getMultiplier)
        {
            _log = log;
            foreach (var (key, type) in Types)
            {
                var factors = new float[Names.Length];
                bool changed = false;
                for (int i = 0; i < factors.Length; ++i)
                {
                    float value = getMultiplier(key, Names[i]);
                    factors[i] = float.IsFinite(value) && value >= 0f ? value : 1f;
                    if (factors[i] == 1f) continue;
                    changed = true;
                    Slots[i] ??= new Slot();
                }
                if (changed) Profiles.Add(type, factors);
            }
            if (Profiles.Count == 0) return;

            for (int i = 0; i < Slots.Length; ++i)
            {
                if (Slots[i] == null) continue;
                try
                {
                    string name = "SrvMonster" + Names[i] + "Mul";
                    var property = typeof(HouseRuleManager).GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                    if (property?.PropertyType != typeof(float) || property.GetMethod == null || property.SetMethod == null)
                        throw new MissingMemberException(name);
                    Slots[i].Read = (Func<float>)property.GetMethod.CreateDelegate(typeof(Func<float>));
                    Slots[i].Write = (Action<float>)property.SetMethod.CreateDelegate(typeof(Action<float>));
                }
                catch (Exception ex)
                {
                    Slots[i] = null;
                    log.LogWarning("Monster " + Names[i] + " disabled. " + ex.Message);
                }
            }

            // Only install consumers for configured stats. A missing optional hook leaves that
            // path vanilla and must never affect the clock or checkpoint protection.
            void Bind(Type type, string method, Type result, string prefix, params Type[] parameters)
            {
                try
                {
                    var target = AccessTools.DeclaredMethod(type, method, parameters);
                    if (target == null || target.IsStatic || target.ReturnType != result)
                        throw new MissingMethodException(type.FullName, method);
                    string cleanup = prefix == nameof(Activate) ? nameof(EndActivation) : nameof(End);
                    harmony.Patch(target, prefix: new HarmonyMethod(typeof(MonsterStats), prefix),
                        finalizer: new HarmonyMethod(typeof(MonsterStats), cleanup));
                }
                catch (Exception ex)
                {
                    log.LogWarning("Skipped monster scaling for " + type.Name + "." + method + ". " + ex.Message);
                }
            }

            bool Has(Stat stat) => Slots[(int)stat] != null;
            if (Has(Stat.Speed) || Has(Stat.Health))
                Bind(typeof(MonsterEntity), "SrvApplyHouseRuleStats", typeof(void), nameof(Activate));
            if (Has(Stat.Damage))
                Bind(typeof(Entity), "SrvRecieveDamage", typeof(void), nameof(Damage),
                    typeof(Entity), typeof(int), typeof(IDamageDealer.EDamgeSource));
            if (Has(Stat.Speed))
            {
                Bind(typeof(SetSoDataAction), "OnStart", typeof(Status), nameof(SelectSpeed));
                foreach (string method in new[] { "Initialize", "OnUpdate" })
                {
                    Bind(typeof(SafeNavigateToLocationAction), method, typeof(Status), nameof(NavigateLocation));
                    Bind(typeof(SafeNavigateToTargetAction), method, typeof(Status), nameof(NavigateTarget));
                }
                // IL2CPP shares the reference-type specializations of each generic method.
                Bind(typeof(MonsterBaseState<SOMonsterAttackState>), "OnSStateEnter", typeof(void),
                    nameof(EnterState), typeof(Animator), typeof(AnimatorStateInfo), typeof(int));
            }
            if (Has(Stat.SightRange))
                Bind(typeof(SightSense<Entity>), "TryDo", typeof(bool), nameof(Sight),
                    typeof(Entity), typeof(bool).MakeByRefType());
            if (Has(Stat.HearingRange))
            {
                Bind(typeof(HearingSensorModifier), "TryDetect", typeof(bool), nameof(Hear),
                    typeof(bool), typeof(Transform).MakeByRefType());
                foreach (string method in new[] { "GetSourceFiltered", "GetDistantUnreachableSources", "GetCloseUnreachableSources" })
                    Bind(typeof(HearingSensorMixin), method, typeof(VolumeEvents), nameof(HearGoal), typeof(VolumeEvents));
            }
            log.LogInfo("Loaded " + Profiles.Count + " monster stat profile(s).");
        }

        // The game reads these five statics inside synchronous, main-thread server callbacks.
        // Leave the native curve, rule composition, health rounding and sensor exclusions intact.
        // Each nested consumer starts from the original multiplier, even a neutral inner one.
        private sealed class Slot
        {
            public Func<float> Read;
            public Action<float> Write;
            public int Depth;
            public float Baseline;
        }

        internal struct Scope
        {
            internal Stat Stat;
            internal int Depth;
            internal float Previous, Applied;
        }

        internal static Scope Enter(Stat stat, float multiplier)
        {
            var slot = Slots[(int)stat];
            if (slot == null || (slot.Depth == 0 && multiplier == 1f) || !NetworkServer.active) return default;
            float previous = slot.Read();
            if (slot.Depth == 0) slot.Baseline = previous;
            float applied = slot.Baseline * multiplier;
            if (!float.IsFinite(applied) || applied < 0f) applied = slot.Baseline;
            if (applied == previous) return default;
            slot.Write(applied);
            return new Scope { Stat = stat, Depth = ++slot.Depth, Previous = previous, Applied = applied };
        }

        internal static void Restore(Scope scope)
        {
            if (scope.Depth == 0) return;
            var slot = Slots[(int)scope.Stat];
            if (slot == null || slot.Depth != scope.Depth) return;
            try
            {
                // A server stop or board refresh takes precedence over a stale saved value.
                if (slot.Read() == scope.Applied) slot.Write(scope.Previous);
            }
            finally { --slot.Depth; }
        }

        internal static float Factor(Component owner, Stat stat)
        {
            if (owner == null) return 1f;
            var type = IL2CPP.il2cpp_object_get_class(owner.Pointer);
            if (!Classes.TryGetValue(type, out var factors))
            {
                if (IL2CPP.il2cpp_class_is_assignable_from(Il2CppClassPointerStore<MonsterEntity>.NativeClassPtr, type))
                    Profiles.TryGetValue(IL2CPP.il2cpp_class_get_name_(type), out factors);
                Classes.Add(type, factors);
            }
            return factors == null ? 1f : factors[(int)stat];
        }

        private static Scope Begin<T>(T instance, Stat stat, Func<T, Component> owner)
        {
            try
            {
                if (Slots[(int)stat] == null || !NetworkServer.active) return default;
                return Enter(stat, Factor(owner(instance), stat));
            }
            catch (Exception ex)
            {
                if (!_warned) _log.LogWarning("Monster scaling failed. Leaving this operation unchanged. " + ex);
                _warned = true;
                return default;
            }
        }

        // Harmony finalizers run on both normal returns and exceptions, unlike a postfix alone.
        private static void End(Scope __state) => Restore(__state);

        private struct Activation { public Scope Speed, Health; }

        private static void Activate(MonsterEntity __instance, out Activation __state)
        {
            __state.Speed = Begin(__instance, Stat.Speed, static m => m);
            __state.Health = Begin(__instance, Stat.Health, static m => m);
        }

        private static void EndActivation(Activation __state)
        {
            try { Restore(__state.Health); }
            finally { Restore(__state.Speed); }
        }

        private static void Damage(Entity __0, out Scope __state) =>
            __state = Begin(__0, Stat.Damage, static attacker => attacker);

        // A graph can initialize before its owner is active. Include inactive parents as well.
        private static readonly Il2CppSystem.Type MonsterType = Il2CppType.Of<MonsterEntity>();
        private static Component Monster(GameObject go) =>
            go ? go.GetComponentInParent(MonsterType, true) : null;

        private static void SelectSpeed(SetSoDataAction __instance, out Scope __state) =>
            __state = Begin(__instance, Stat.Speed, static node => node._selfEntity ?? Monster(node.GameObject));

        private static void NavigateLocation(SafeNavigateToLocationAction __instance, out Scope __state) =>
            __state = Begin(__instance, Stat.Speed, static node => Monster(node.Agent?.Value));

        private static void NavigateTarget(SafeNavigateToTargetAction __instance, out Scope __state) =>
            __state = Begin(__instance, Stat.Speed, static node => Monster(node.Agent?.Value));

        private static void EnterState(MonsterBaseState<SOMonsterAttackState> __instance, out Scope __state) =>
            __state = Begin(__instance, Stat.Speed, static state => state.monoBehaviour);

        private static void Sight(SightSense<Entity> __instance, out Scope __state) =>
            __state = Begin(__instance, Stat.SightRange, static sensor => sensor.OwnerEntity);

        private static void Hear(HearingSensorModifier __instance, out Scope __state) =>
            __state = Begin(__instance, Stat.HearingRange, static modifier => modifier.Self);

        private static void HearGoal(HearingSensorMixin __instance, out Scope __state) =>
            __state = Begin(__instance, Stat.HearingRange, static mixin => mixin.entity);
    }
}
