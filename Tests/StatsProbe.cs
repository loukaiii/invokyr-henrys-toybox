using System;
using System.Linq;
using _200_Dev.Database.HouseRule;
using _200_Dev.Entities.Interfaces;
using _200_Dev.Entities.Monsters.Behaviours.Sens;
using _200_Dev.Entities.Monsters.Penguin;
using Entities;
using Entities.Monster._100_Brain.Mixins;
using Entities.Monster._200_Sensor.Local;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Mirror;
using UnityEngine;
using UnityEngine.AI;
using GameObjectVariable = Unity.Behavior.BlackboardVariable<UnityEngine.GameObject>;
using Object = UnityEngine.Object;
using Stat = Invokyr.Mods.MonsterStats.Stat;
using VolumeEvents = Il2CppSystem.Collections.Generic.List<HearingSenseManager.VolumeEvent>;

namespace Invokyr.Mods.Tests
{
    // Offline player only. The runner enables NetworkServer.active without opening a transport.
    // Penguin profile: Speed .5, Health 2, Damage .25, SightRange .33, HearingRange .75.
    internal static class StatsProbe
    {
        private const string Owner = "invokyr.mods.henrystoybox.stats";
        private static Func<float> _read;
        private static float _observed;
        private static int _calls;

        // Runs after the real plugin prefix and before its finalizer. Skip gameplay itself.
        private static bool Observe()
        {
            ++_calls;
            _observed = _read();
            return false;
        }

        private static void CheckConsumers(GameObject go, PenguinMonsterEntity penguin, Action<bool, string> check)
        {
            var hooks = new Harmony("local.clockqa.statconsumers");
            void Exercise(Type type, string name, Action invoke, Func<float> read, float expected)
            {
                var method = AccessTools.DeclaredMethod(type, name);
                var prefix = new HarmonyMethod(typeof(StatsProbe), nameof(Observe))
                    { priority = Priority.Last, after = new[] { Owner } };
                hooks.Patch(method, prefix: prefix);
                _read = read;
                _calls = 0;
                _observed = float.NaN;
                float original = read();
                invoke();
                string label = type.Name + "." + name;
                check(_calls == 1 && Mathf.Abs(_observed - expected) < .00001f,
                    label + " observed " + _observed + " inside the native call");
                check(read() == original, label + " restored the stock multiplier");
            }

            try
            {
                // All inputs also make the unpatched methods return before doing any work.
                var dummy = new GameObject("Unspawned stat probe target");
                dummy.SetActive(false);
                dummy.transform.SetParent(go.transform, false);
                var target = dummy.AddComponent(Il2CppType.Of<Entity>()).Cast<Entity>();
                Exercise(typeof(Entity), "SrvRecieveDamage",
                    () => target.SrvRecieveDamage(penguin, 0, IDamageDealer.EDamgeSource.MONSTER),
                    () => HouseRuleManager.SrvMonsterDamageMul, .5f);

                var hearing = go.AddComponent(Il2CppType.Of<HearingSensorMixin>()).Cast<HearingSensorMixin>();
                hearing.entity = penguin;
                Exercise(typeof(HearingSensorMixin), "GetSourceFiltered",
                    () => hearing.GetSourceFiltered(new VolumeEvents()),
                    () => HouseRuleManager.SrvMonsterHearingRangeMul, .9375f);

                var sight = go.AddComponent(Il2CppType.Of<EntitySightSensor>()).Cast<EntitySightSensor>();
                sight.OwnerEntity = penguin;
                sight.root = go.transform;
                bool outside = false;
                Exercise(typeof(SightSense<Entity>), "TryDo", () => sight.TryDo(target, ref outside),
                    () => HouseRuleManager.SrvMonsterSightRangeMul, .495f);

                var move = new SafeNavigateToTargetAction
                {
                    Agent = new GameObjectVariable { Value = go },
                    Target = new GameObjectVariable()
                };
                Exercise(typeof(SafeNavigateToTargetAction), "OnUpdate", () => move.OnUpdate(),
                    () => HouseRuleManager.SrvMonsterSpeedMul, .75f);
            }
            finally
            {
                hooks.UnpatchSelf();
                _read = null;
            }
        }

        public static void Run(Action<bool, string> check)
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the monster probe only on an isolated server.");

            int hooks = 0;
            foreach (var method in Harmony.GetAllPatchedMethods())
            {
                var patches = Harmony.GetPatchInfo(method);
                if (patches == null || !patches.Owners.Contains(Owner)) continue;
                check(patches.Prefixes.Any(p => p.owner == Owner) && patches.Finalizers.Any(p => p.owner == Owner),
                    "Scoped hook " + method.DeclaringType.Name + "." + method.Name);
                ++hooks;
            }
            check(hooks == 13, "All native monster stat hooks installed, count " + hooks);

            var speed = HouseRuleManager.SrvMonsterSpeedMul;
            var health = HouseRuleManager.SrvMonsterHealthMul;
            var damage = HouseRuleManager.SrvMonsterDamageMul;
            var sight = HouseRuleManager.SrvMonsterSightRangeMul;
            var hearing = HouseRuleManager.SrvMonsterHearingRangeMul;
            var go = new GameObject("invokyr-henrys-toybox offline monster test");
            try
            {
                go.SetActive(false);
                var identity = go.AddComponent(Il2CppType.Of<NetworkIdentity>()).Cast<NetworkIdentity>();
                var agent = go.AddComponent(Il2CppType.Of<NavMeshAgent>()).Cast<NavMeshAgent>();
                var penguin = go.AddComponent(Il2CppType.Of<PenguinMonsterEntity>()).Cast<PenguinMonsterEntity>();
                penguin.netIdentity = identity;
                penguin.agent = agent;
                penguin.maxHealthSync = penguin.currentHealthSync = 80;
                agent.acceleration = 8f;
                check(!go.activeInHierarchy && identity.netId == 0, "Test monster is inactive and unspawned");

                // Invoke the game's real patched method. No SrvActivate, AI, player or spawn calls.
                HouseRuleManager.SrvMonsterSpeedMul = 1.5f;
                HouseRuleManager.SrvMonsterHealthMul = 1.25f;
                penguin.SrvApplyHouseRuleStats();
                check(penguin.MaxHealthSync == 200 && penguin.CurrentHealthSync == 200, "Native health composition");
                check(agent.acceleration == 6f, "Native speed scales acceleration");
                check(HouseRuleManager.SrvMonsterSpeedMul == 1.5f && HouseRuleManager.SrvMonsterHealthMul == 1.25f,
                    "Activation restores both native multipliers");
                penguin.currentHealthSync = 73;
                HouseRuleManager.SrvMonsterHealthMul = .75f;
                penguin.SrvApplyHouseRuleStats();
                check(penguin.MaxHealthSync == 120 && penguin.CurrentHealthSync == 73 && agent.acceleration == 6f,
                    "Reactivation preserves damage and uses original health and acceleration");
                HouseRuleManager.SrvMonsterHealthMul = 0f;
                HouseRuleManager.SrvMonsterSpeedMul = 0f;
                penguin.SrvApplyHouseRuleStats();
                check(penguin.MaxHealthSync == 1 && penguin.CurrentHealthSync == 1 && agent.acceleration == 0f,
                    "Zero respects the native health floor and speed rule");

                // Keep damage and perception tests independent of real players, noise lists and map state.
                HouseRuleManager.SrvMonsterSpeedMul = 1.5f;
                HouseRuleManager.SrvMonsterDamageMul = 2f;
                HouseRuleManager.SrvMonsterSightRangeMul = 1.5f;
                HouseRuleManager.SrvMonsterHearingRangeMul = 1.25f;
                CheckConsumers(go, penguin, check);
                MonsterStats.Scope Begin(Stat stat) => MonsterStats.Enter(stat, MonsterStats.Factor(penguin, stat));
                var hit = Begin(Stat.Damage);
                try
                {
                    check(HouseRuleManager.SrvMonsterDamageMul == .5f, "Damage uses attacker profile");
                    var neutral = MonsterStats.Enter(Stat.Damage, MonsterStats.Factor(agent, Stat.Damage));
                    try { check(HouseRuleManager.SrvMonsterDamageMul == 2f, "Neutral nested damage sees stock value"); }
                    finally { MonsterStats.Restore(neutral); }
                    var nested = MonsterStats.Enter(Stat.Damage, 3f);
                    try { check(HouseRuleManager.SrvMonsterDamageMul == 6f, "Nested damage uses the original baseline"); }
                    finally { MonsterStats.Restore(nested); }
                    check(HouseRuleManager.SrvMonsterDamageMul == .5f, "Restores outer damage");
                }
                finally { MonsterStats.Restore(hit); }

                var view = Begin(Stat.SightRange);
                try
                {
                    check(Mathf.Abs(HouseRuleManager.SrvMonsterSightRangeMul - .495f) < .00001f, "Sight composition");
                    var listen = Begin(Stat.HearingRange);
                    try
                    {
                        bool Heard(float x) => HearingSenseManager.TwoSphereCollide(
                            Vector3.zero, 3f, new Vector3(x, 0f, 0f), 1f, 1f);
                        check(Heard(3.7f) && !Heard(3.8f), "Native hearing uses both noise and sensor radii");
                    }
                    finally { MonsterStats.Restore(listen); }
                }
                finally { MonsterStats.Restore(view); }
                check(HouseRuleManager.SrvMonsterDamageMul == 2f && HouseRuleManager.SrvMonsterSightRangeMul == 1.5f &&
                      HouseRuleManager.SrvMonsterHearingRangeMul == 1.25f, "Restores damage and perception multipliers");
                NetworkServer.active = false;
                var guest = Begin(Stat.Damage);
                try { check(HouseRuleManager.SrvMonsterDamageMul == 2f, "Guests leave native stat values alone"); }
                finally { MonsterStats.Restore(guest); }
            }
            finally
            {
                NetworkServer.active = true;
                HouseRuleManager.SrvMonsterSpeedMul = speed;
                HouseRuleManager.SrvMonsterHealthMul = health;
                HouseRuleManager.SrvMonsterDamageMul = damage;
                HouseRuleManager.SrvMonsterSightRangeMul = sight;
                HouseRuleManager.SrvMonsterHearingRangeMul = hearing;
                Object.Destroy(go);
            }
        }
    }
}
