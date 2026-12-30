using System;
using BoardGame.Elements;
using Entities.Player;
using Entities.Player.Behaviours;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Items;
using Mirror;
using Mirror.RemoteCalls;
using Settings;
using UnityEngine;
using _200_Dev.Entities.Interfaces;
using _200_Dev.Entities.Player.Behaviours.Inventory;
using _200_Dev.EnvironmentElements;
using Object = UnityEngine.Object;
using Side = Items.SODiceTool.DiceRotationInfo;
using Sides = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Items.SODiceTool.DiceRotationInfo>;

namespace Invokyr.Mods.Tests
{
    internal static class ReviveProbe
    {
        private const string Owner = "invokyr.mods.henrystoybox.revive";
        private static Action _step;
        private static int _amount, _rpc, _beforeReduction, _shared;
        private static bool Step() { _step(); return false; }
        private static bool Observe(int __0) { _amount = __0; return false; }
        private static bool Keep(int __0, ref int __result) { _beforeReduction = __result = __0; return false; }
        private static bool Share(int __0) { _shared = __0; return false; }
        private static bool Capture(string __0, NetworkWriter __2)
        {
            if (__0.Contains("RpcRecieveHeal"))
            {
                var reader = new NetworkReader(__2.ToArraySegment());
                NetworkReaderExtensions.ReadNetworkBehaviour(reader); // null healer
                _rpc = NetworkReaderExtensions.ReadVarInt(reader);
            }
            return false;
        }

        public static void Run(Action<bool, string> check, string mode = "revive")
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the revive probe only on an isolated server.");
            check(Harmony.HasAnyPatches(Owner), "Revive hooks loaded");
            var hooks = new Harmony("local.clockqa.revive");
            var root = new GameObject("Inactive revive fixture");
            root.SetActive(false);
            var heal = ScriptableObject.CreateInstance(Il2CppType.Of<SOFaceResultHeal>()).Cast<SOFaceResultHeal>();
            var revive = ScriptableObject.CreateInstance(Il2CppType.Of<SOFaceResultRevive>()).Cast<SOFaceResultRevive>();
            try
            {
                var player = root.AddComponent(Il2CppType.Of<PlayerEntity>()).Cast<PlayerEntity>();
                player.netIdentity = root.GetComponent<NetworkIdentity>() ?? root.AddComponent<NetworkIdentity>();
                player.netIdentity.netId = 81722;
                player.maxHealthSync = 100;
                player.resurrectHealAmount = 50;
                player._mirrorResurrectHealAmount = 10;
                void Stub(Type type, string name, string prefix) =>
                    hooks.Patch(AccessTools.DeclaredMethod(type, name), prefix: new HarmonyMethod(typeof(ReviveProbe),
                        prefix) { priority = Priority.Last, after = new[] { Owner } });
                Stub(typeof(NetworkBehaviour), "SendRPCInternal", nameof(Capture));
                Stub(typeof(SOFaceResultRevive), "SrvExecuteEffect", nameof(Step));
                Stub(typeof(SOFaceResultHeal), "SrvExecuteEffect", nameof(Step));
                Stub(typeof(PlayerEntity), "SrvHandleProjectedDeath", nameof(Step));
                Stub(typeof(PlayerEntity), "SrvApplyReducedHeal", nameof(Keep));
                Stub(typeof(PlayerEntity), "SrvTryApplySharedHeal", nameof(Share));
                Stub(typeof(PlayerEntity), "UserCode_CmdResurrect__Int32", nameof(Observe));
                Stub(typeof(PlayerEntity), "UserCode_CmdResurrectWithSoul__Int32", nameof(Observe));

                // Stand in for target selection and physics, then run the native player
                // resurrection callback through its base heal, RPC and SyncVar setter.
                int BringBack(int amount)
                {
                    player.currentHealthSync = 0;
                    player.SrvResurrectHealAmountOverride = amount;
                    _rpc = -1;
                    player.SrvOnResurrected(player);
                    return player.CurrentHealthSync;
                }
                check(BringBack(0) == 50 && _rpc == 50, "Unscoped revive stays stock, HP " +
                    player.CurrentHealthSync + " and RPC " + _rpc);
                if (mode != "revive")
                {
                    int amount = mode == "heal-only" ? 100 : mode == "dice-zero" ? 0 : 25;
                    int revived = 0, living = 0, rpc = 0;
                    _step = () =>
                    {
                        player.currentHealthSync = 10;
                        _beforeReduction = _rpc = _shared = 0;
                        player.SrvRecieveHeal(null, 50, IDamageDealer.EHealingSource.ITEM);
                        living = player.CurrentHealthSync;
                        rpc = _rpc;
                        revived = BringBack(0);
                    };
                    heal.SrvExecuteEffect(null, player);
                    check(living == Math.Min(100, 10 + amount) && rpc == amount &&
                        _beforeReduction == amount && _shared == amount,
                        "Living HP, outgoing heal RPC, Reduced Heal and Shared Life " +
                        living + "/" + rpc + "/" + _beforeReduction + "/" + _shared);
                    check(revived == (mode == "heal-only" ? 50 : 31) && _rpc == revived,
                        "Same roll revives independently at " + revived + " HP");
                    player.currentHealthSync = 10;
                    player.SrvRecieveHeal(null, 13, IDamageDealer.EHealingSource.ITEM);
                    check(player.CurrentHealthSync == 23 && _rpc == 13, "Other items keep normal healing");
                    _step = () => player.SrvRecieveHeal(null, 8, IDamageDealer.EHealingSource.SHAREDLIFE);
                    heal.SrvExecuteEffect(null, player);
                    check(player.CurrentHealthSync == 31 && _rpc == 8, "Shared copies avoid double scaling");
                    return;
                }
                _step = () => BringBack(10);
                revive.SrvExecuteEffect(null, player);
                check(player.CurrentHealthSync == 23 && _rpc == 23, "Revive face updates HP and RPC, got " +
                    player.CurrentHealthSync + "/" + _rpc);
                int first = -1;
                _step = () => { first = BringBack(0); BringBack(0); };
                heal.SrvExecuteEffect(null, player);
                check(first == 31 && player.CurrentHealthSync == 31 && _rpc == 31, "Heal face handles multiple corpses");
                _step = () => player.SrvRecieveHeal(null, 12, IDamageDealer.EHealingSource.ITEM);
                heal.SrvExecuteEffect(null, player);
                check(player.CurrentHealthSync == 43 && _rpc == 12, "Heal face keeps living player healing unchanged");
                player.SrvRecieveHeal(null, 50, IDamageDealer.EHealingSource.PHOENIXDOWN);
                check(player.CurrentHealthSync == 93 && _rpc == 50, "Phoenix Down keeps living player healing unchanged");
                check(BringBack(10) == 10 && _rpc == 10, "Die scope cleared after effect");

                int mirror = -1;
                _step = () => { mirror = player._mirrorResurrectHealAmount; BringBack(10); };
                player.SrvHandleProjectedDeath(null, IDamageDealer.EDamgeSource.MONSTER);
                check(player.CurrentHealthSync == 37 && _rpc == 37 && mirror == 41,
                    "Carried die amount and mirror field are independent");
                check(player._mirrorResurrectHealAmount == 10 && BringBack(10) == 10, "Death scope restored");
                player.maxHealthSync = 15;
                player.SrvHandleProjectedDeath(null, IDamageDealer.EDamgeSource.MONSTER);
                check(player.CurrentHealthSync == 15 && _rpc == 15 && mirror == 15 &&
                    player._mirrorResurrectHealAmount == 10, "Mirror and carried heal capped at maximum");
                player.maxHealthSync = 100;

                // Enter via the actual Mirror deserializer, with the original guest's
                // requested HP. Stop after the host prefix, before spawning a body.
                int Receive(bool soul)
                {
                    _amount = -1;
                    var writer = new NetworkWriter();
                    NetworkWriterExtensions.WriteVarInt(writer, soul ? 10 : 50);
                    var reader = new NetworkReader(writer.ToArraySegment());
                    string name = soul ? "CmdResurrectWithSoul" : "CmdResurrect";
                    ushort id = (ushort)Mirror.Extensions.GetStableHashCode(
                        "System.Void Entities.Player.PlayerEntity::" + name + "(System.Int32)");
                    check(RemoteProcedureCalls.Invoke(id, RemoteCallType.Command, reader, player, null) &&
                        reader.Remaining == 0, "Mirror delivered " + name);
                    return _amount;
                }
                check(Receive(true) == 53, "Soul command carries host HP, got " + _amount);
                check(Receive(false) == 67, "Phoenix Down command carries host HP, got " + _amount);
                player.maxHealthSync = 27;
                check(Receive(true) == 27 && Receive(false) == 27, "Both commands capped at maximum");
                NetworkServer.active = false;
                player.UserCode_CmdResurrectWithSoul__Int32(10);
                check(_amount == 10, "Guest leaves soul HP unchanged");
                player.UserCode_CmdResurrect__Int32(50);
                check(_amount == 50, "Guest leaves Phoenix Down HP unchanged");
                mirror = -1;
                _step = () => mirror = player._mirrorResurrectHealAmount;
                player.SrvHandleProjectedDeath(null, IDamageDealer.EDamgeSource.MONSTER);
                check(mirror == 10, "Guest leaves mirror unchanged");
            }
            finally
            {
                NetworkServer.active = true;
                hooks.UnpatchSelf();
                _step = null;
                Object.DestroyImmediate(heal);
                Object.DestroyImmediate(revive);
                Object.DestroyImmediate(root);
            }
            CarriedProbe.Run(check);
        }
    }

    internal static class CarriedProbe
    {
        private static bool Skip() => false;

        public static void Run(Action<bool, string> check)
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the carried die probe only in the isolated batch player.");

            var probe = new Harmony("local.clockqa.carried");
            var holder = new GameObject("Inactive die carrier");
            var item = new GameObject("Inactive carried die");
            holder.SetActive(false);
            item.SetActive(false);
            T Create<T>() where T : ScriptableObject => ScriptableObject.CreateInstance(Il2CppType.Of<T>()).Cast<T>();
            var previous = GameplaySettings.instance;
            var settings = Create<GameplaySettings>();
            var data = Create<SODiceTool>();
            var face = Create<SOFaceResultRevive>();
            const uint dieId = 81723;
            bool registered = false;
            try
            {
                void Stub(Type type, string method) => probe.Patch(AccessTools.DeclaredMethod(type, method),
                    prefix: new HarmonyMethod(typeof(CarriedProbe), nameof(Skip)));
                Stub(typeof(NetworkBehaviour), "SendRPCInternal");
                Stub(typeof(SOFaceResultRevive), "SrvPlayReviveFeedback");
                Stub(typeof(SOFaceResultRevive), "SrvSpawnHealZone");
                Stub(typeof(SOFaceResult), "SrvPlayFaceSfx");
                Stub(typeof(InventoryNew), "SrvDestroyTool");
                settings.reviveDiceCancelsDeath = true;
                GameplaySettings.instance = settings;

                var identity = holder.AddComponent<NetworkIdentity>();
                var player = holder.AddComponent<PlayerEntity>();
                player.netIdentity = identity;
                var runner = holder.AddComponent<EntityStatesRunner>();
                runner.stateMachines = new Il2CppSystem.Collections.Generic.List<EntityStateMachine>();
                var life = holder.AddComponent<LifeCycleEsm>();
                life.netIdentity = identity;
                runner.stateMachines.Add(life);
                player._entityStatesRunner = runner;
                var inventory = holder.AddComponent<InventoryNew>();
                inventory.netIdentity = identity;
                player.inventoryNew = inventory;
                player._mirrorResurrectHealAmount = 10;
                player.maxHealthSync = 100;
                player.currentHealthSync = 0;

                // Let the real NetRef resolve a stowed die without opening a network connection.
                var dieIdentity = item.AddComponent<NetworkIdentity>();
                item.AddComponent<BoxCollider>();
                var die = item.AddComponent<DiceTool>();
                die.netIdentity = dieIdentity;
                dieIdentity.netId = dieId;
                dieIdentity.NetworkBehaviours = new NetworkBehaviour[] { die };
                NetworkServer.spawned.Add(dieId, dieIdentity);
                registered = true;
                face._healAmountOnRevive = 10;
                data.diceRotationInfos = new Sides(6);
                for (int i = 0; i < 6; i++)
                    data.diceRotationInfos[i] = new Side { soFaceResult = face };
                die.diceData = data;
                // Suppress ownership transfer to a nonexistent local user on removal.
                inventory._srvLaunching = die;
                inventory._state = InventoryState.Create(3).WithSlot(1, die);
                check(inventory.Contains(die) && player.EntityStatesRunner.GetLifeCycleEsm() != null,
                    "Native inventory contains the guaranteed Revive die");
                player.SrvHandleProjectedDeath(null, IDamageDealer.EDamgeSource.MONSTER);
                check(!inventory.Contains(die), "Native automatic save consumed the die");
                check(player.CurrentHealthSync == 37, "Automatic save returned " + player.CurrentHealthSync + " HP");
                check(player._srvSpawnProtectionEndTime > Time.time && player._mirrorResurrectHealAmount == 10 &&
                    face.HealAmountOnRevive == 10, "Automatic save kept protection and restored mirror and die values");

                // With the die spent, let the native lethal-hit path select a registered
                // mirror. Suppress the scene effects and outbound movement RPC.
                Stub(typeof(RespawnPointMirror), "SrvBreak");
                Stub(typeof(PlayerEntity), "SrvScheduleTeleportSightGrace");
                Stub(typeof(NetworkBehaviour), "SendTargetRPCInternal");
                player._PlayerMovement_k__BackingField = holder.AddComponent<PlayerMovement>();
                player.PlayerMovement.netIdentity = identity;
                var mirror = holder.AddComponent<RespawnPointMirror>();
                mirror.netIdentity = identity;
                mirror._respawnPoint = holder.transform;
                RespawnPointMirror.SrvRegisterEntityToMirror(player, mirror);
                try
                {
                    player.currentHealthSync = 0;
                    player._srvSpawnProtectionEndTime = 0;
                    player.SrvHandleProjectedDeath(null, IDamageDealer.EDamgeSource.MONSTER);
                    check(player.CurrentHealthSync == 41, "Native mirror returned " + player.CurrentHealthSync + " HP");
                    check(player._srvSpawnProtectionEndTime > Time.time && player._mirrorResurrectHealAmount == 10,
                        "Mirror kept protection and restored its stock value");
                }
                finally { RespawnPointMirror.SrvUnregisterEntityFromMirror(player, mirror); }
            }
            finally
            {
                probe.UnpatchSelf();
                if (registered) NetworkServer.spawned.Remove(dieId);
                GameplaySettings.instance = previous;
                Object.Destroy(holder);
                Object.Destroy(item);
                Object.Destroy(settings);
                Object.Destroy(data);
                Object.Destroy(face);
            }
        }
    }
}
