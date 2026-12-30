using System;
using Entities.Player;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppSystem.Collections.Generic;
using Items;
using Mirror;
using Settings;
using UnityEngine;
using _000_Game.Boards;
using _200_Dev.Database.HouseRule;
using _200_Dev.EndGame;
using _200_Dev.Entities;
using _200_Dev.Entities.Interfaces;
using _200_Dev.Entities.Player.Behaviours.Inventory;
using _200_Dev.EnvironmentElements;
using _200_Dev.EnvironmentElements.Shop;
using HealSource = _200_Dev.Entities.Interfaces.IDamageDealer.EHealingSource;
using Object = UnityEngine.Object;
using Source = _200_Dev.Entities.Interfaces.IDamageDealer.EDamgeSource;

namespace Invokyr.Mods.Tests
{
    // Use real game setters and generated Mirror writers/readers without a transport.
    internal static class BalanceProbe
    {
        private static bool Skip() => false;
        private static bool Bought(ref bool __result) { __result = true; return false; }
        private static int _damage;
        private static bool Capture(string __0, NetworkWriter __2)
        {
            if (__0.Contains("RpcRecieveDamage"))
            {
                var reader = new NetworkReader(__2.ToArraySegment());
                NetworkReaderExtensions.ReadNetworkBehaviour(reader);
                _damage = NetworkReaderExtensions.ReadVarInt(reader);
            }
            return false;
        }

        public static void Run(Action<bool, string> check, string mode)
        {
            bool disabled = mode == "balance-off";
            bool low = mode == "balance-low";
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the balance probe only in the isolated batch player.");
            var probe = new Harmony("local.clockqa.balance");
            var root = new GameObject("Inactive balance probe");
            root.SetActive(false);
            T Add<T>(bool host = true) where T : NetworkBehaviour
            {
                var go = new GameObject(typeof(T).Name);
                go.SetActive(false);
                go.transform.SetParent(root.transform, false);
                var identity = go.AddComponent<NetworkIdentity>();
                if (typeof(T) == typeof(BoardGameToolShop)) go.AddComponent<BoxCollider>();
                var component = go.AddComponent(Il2CppType.Of<T>()).Cast<T>();
                component.netIdentity = identity;
                identity.isServer = host;
                identity.isClient = !host;
                return component;
            }
            void Stub(Type type, string method, string prefix = nameof(Skip)) =>
                probe.Patch(AccessTools.DeclaredMethod(type, method), prefix: new HarmonyMethod(typeof(BalanceProbe), prefix));
            T Create<T>() where T : ScriptableObject => ScriptableObject.CreateInstance(Il2CppType.Of<T>()).Cast<T>();
            var original = GameEventManager._instance;
            var savedSettings = GameplaySettings.instance;
            var settings = Create<GameplaySettings>();
            var rounds = Create<RoundSettings>();
            var board = Create<BoardConfiguration>();
            var rule = Create<HouseRuleNoBlessing>();
            var random = UnityEngine.Random.state;
            try
            {
                GameplaySettings.instance = settings;
                GameEventManager._instance = Add<GameEventManager>();
                var rules = Add<HouseRuleManager>();
                rules.roundSettings = rounds;
                rounds.houseRuleTargetSum = AnimationCurve.Constant(0f, 1f, 2f);
                rounds.houseRuleMaxCount = AnimationCurve.Constant(0f, 1f, 1f);
                rules.houseRules = new List<HouseRule>();
                rule.ruleDifficulty = HouseRule.EHouseRuleDifficulty.Difficulty4;
                rule.excludedBiomes = new List<ShaderBiomeSelector.BiomeChoice>();
                rules.houseRules.Add(rule);
                var drawn = rules.SrvGenerateHouseRulesByBoardConfig(board, null, new Il2CppSystem.Nullable<bool>(false), null);
                check(drawn.Count == (disabled ? 0 : 1) && rules.GetHouseRuleTargetSum(0) == (disabled ? 0 : 4) &&
                    rounds.houseRuleTargetSum.Evaluate(0f) == 2, "Native house rule draw respects scaled budget without asset edits " +
                    drawn.Count + "/" + rules.GetHouseRuleTargetSum(0) + "/" + rounds.houseRuleTargetSum.Evaluate(0f));

                // Isolate other players and capture the payload just before RPC dispatch.
                Stub(typeof(NetworkBehaviour), "SendRPCInternal", nameof(Capture));
                Stub(typeof(PlayerEntity), "SrvTryApplySharedDamage");
                var player = Add<PlayerEntity>();
                player.netIdentity.netId = 81722;
                player.currentHealthSync = player.maxHealthSync = 100;
                player.healthThresholdForDropingADice = 100;
                _damage = -1;
                player.UserCode_CmdRecieveDamage__Entity__Int32__EDamgeSource__NetworkConnectionToClient(
                    null, 21, IDamageDealer.EDamgeSource.FALLDMG, null);
                int hp = disabled ? 100 : 89;
                check(player.CurrentHealthSync == hp && _damage == (disabled ? -1 : 11),
                    "Landing health and outgoing damage RPC " + player.CurrentHealthSync + "/" + _damage);
                player.SrvRecieveDamage(null, 3, IDamageDealer.EDamgeSource.GAMEEVENT);
                check(player.CurrentHealthSync == hp - 3 && _damage == 3, "Event damage remains unchanged");

                // Supply stocked slots instead of creating the room and consuming an item.
                Stub(typeof(ShopItemSlotsManager), "SrvInstantiateItems");
                Stub(typeof(ShopConsumableItemSlot), "SrvOnBought", nameof(Bought));
                var shop = Add<ShopItemSlotsManager>();
                shop._upgradeSlots = new List<ShopUpgradeItemSlot>();
                shop._furnitureSlots = new List<ShopFurnitureItemSlot>();
                shop._gadgetSlots = new List<ShopGadgetItemSlot>();
                shop._consumableSlots = new List<ShopConsumableItemSlot>();
                var slot = Add<ShopGadgetItemSlot>();
                var repeat = Add<ShopConsumableItemSlot>();
                shop._gadgetSlots.Add(slot);
                shop._consumableSlots.Add(repeat);
                slot.dataUID = repeat.dataUID = 1;
                slot._shopItem = Add<ShopItem>();
                var consumable = repeat._shopItem = Add<ShopItem>();
                slot.Network_isDiscounted = true;
                slot._originalPrice = 200;
                slot._price = 150;
                repeat.Network_isDiscounted = true;
                repeat._originalPrice = 100;
                repeat._price = 50;
                shop.SrvInstantiateItems();
                var expected = disabled ? 0 : 75;
                check(slot.Price == expected && slot._originalPrice == (disabled ? 0 : 100) &&
                    repeat.Price == (disabled ? 0 : 25), "Native shop price, sale and original " + slot.Price + "/" + slot._originalPrice);
                var guestRepeat = Add<ShopConsumableItemSlot>(false);
                guestRepeat.dataUID = repeat.dataUID;
                foreach (int price in new[] { 50, 70, 80 })
                {
                    bool initial = price == 50;
                    if (!initial)
                    {
                        repeat.Price = price; // Native refill recomputes only the current price.
                        repeat.SrvOnBought(null);
                    }
                    var writer = new NetworkWriter();
                    repeat._shopItem = null; // No spawned item registry in the offline fixture.
                    repeat.SerializeSyncVars(writer, initial);
                    repeat.ClearAllDirtyBits();
                    repeat._shopItem = consumable;
                    NetworkServer.active = false;
                    guestRepeat.DeserializeSyncVars(new NetworkReader(writer.ToArraySegment()), initial);
                    NetworkServer.active = true;
                    check(repeat.Price == (disabled ? 0 : price / 2) && repeat._originalPrice == (disabled ? 0 : 50) &&
                          guestRepeat._isDiscounted && guestRepeat.Price == repeat.Price &&
                          guestRepeat._originalPrice == repeat._originalPrice,
                        $"Repeat sale host and guest current/original {repeat.Price}/{repeat._originalPrice} " +
                        $"{guestRepeat.Price}/{guestRepeat._originalPrice}");
                }
                repeat.dataUID = 0;
                repeat._price = 70;
                repeat.SrvOnBought(null);
                check(repeat.Price == 70, "Destroyed consumable left alone");

                // Skip scene startup, then let the plugin initialize the opening round
                // and the offer. Use the actual tier setter and GameTable's hand-off.
                Stub(typeof(RoundEndManager), "OnStartClient");
                Stub(typeof(BoardGameToolShop), "OnStartServer");
                var round = Add<RoundEndManager>();
                var offer = Add<BoardGameToolShop>();
                round.OnStartClient();
                offer.OnStartServer();
                float factor = disabled ? 0f : low ? .5f : 2f;
                check(round.CurrentScoreMultiplier == factor && offer.boardScoreMultiplier == factor,
                    "Opening round and regular offer " + round.CurrentScoreMultiplier + "/" + offer.boardScoreMultiplier);
                var room = Add<ShopRoom>();
                room._spawnedShopBoards = new List<GameObject>();
                room._spawnedShopBoards.Add(offer.gameObject);
                room._spawnedRandomShopBoards = new List<GameObject>();
                board.difficulty = BoardConfiguration.EBoardDifficulty.Difficulty2;
                offer.boardConfiguration = board;
                room.SrvGenerateBoardScoreMultipliers(1, 2);
                round.SrvSetScoreMultiplier(offer.boardScoreMultiplier);
                check(round.CurrentScoreMultiplier == factor * 1.25f, "Board tier applied exactly once " + round.CurrentScoreMultiplier);

                slot._shopItem = null; // No spawned item registry in the offline fixture.
                // This plugin owns an isolated, exiting process. No score animation is running.
                BoardAnimation.endAnimationStep = BoardAnimation.EndAnimationStep.Part2;
                BoardAnimation._score = 100;
                BoardAnimation._diceScore = 30;
                BoardAnimation._monsterScore = 20;
                BoardAnimation._penalty = 50;
                int payout = disabled ? 0 : low ? 63 : 250;
                foreach (bool initial in new[] { true, false })
                {
                    var guestSlot = Add<ShopGadgetItemSlot>(false);
                    var guestOffer = Add<BoardGameToolShop>(false);
                    var guestRound = Add<RoundEndManager>(false);
                    guestSlot.dataUID = slot.dataUID;
                    var writer = new NetworkWriter();
                    slot.SerializeSyncVars(writer, initial);
                    offer.SerializeSyncVars(writer, initial);
                    round.SerializeSyncVars(writer, initial);
                    var reader = new NetworkReader(writer.ToArraySegment());
                    NetworkServer.active = false;
                    guestSlot.DeserializeSyncVars(reader, initial);
                    guestOffer.DeserializeSyncVars(reader, initial);
                    guestRound.DeserializeSyncVars(reader, initial);
                    if (initial) guestRound.OnStartClient();
                    string label = initial ? "Guest initial state" : "Guest delta";
                    check(guestSlot.Price == expected && guestSlot._originalPrice == slot._originalPrice && guestSlot._isDiscounted &&
                        guestSlot.IsBuyable(expected) && !guestSlot.IsBuyable(expected - 1),
                        label + " price, original and sale flag " + guestSlot.Price + "/" + guestSlot._originalPrice + "/" + guestSlot._isDiscounted);
                    check(guestOffer.boardScoreMultiplier == factor * 1.25f && guestRound.CurrentScoreMultiplier == factor * 1.25f &&
                        reader.Remaining == 0, label + " reads shop and round multipliers without extra bytes");
                    check(rules.GetHouseRuleTargetSum(0) == 2, "Guest rule budget stays native");
                    BoardAnimation._scoreMultiplier = guestRound.CurrentScoreMultiplier;
                    check(BoardAnimation.PendingRoundScore == payout, label + " post-penalty payout " + BoardAnimation.PendingRoundScore);
                    NetworkServer.active = true;
                }
                var bank = Add<Bank>();
                bank._currentTotalScore = 500;
                var projected = bank.SrvGetProjectedTotalScore();
                bank.SrvSettleRoundScore(BoardAnimation.PendingRoundScore);
                check(projected == 500 + payout && bank.GetCurrentTotalScore() == projected,
                    "Host shop projection matches settlement and leaves earlier earnings intact");
            }
            finally
            {
                NetworkServer.active = true;
                probe.UnpatchSelf();
                GameEventManager._instance = original;
                GameplaySettings.instance = savedSettings;
                UnityEngine.Random.state = random;
                Object.Destroy(root);
                Object.Destroy(settings);
                Object.Destroy(rounds);
                Object.Destroy(board);
                Object.Destroy(rule);
            }
        }
    }

    internal static class DropProbe
    {
        private static bool Skip() => false;
        private static int _throws;
        private static IntPtr _thrown;
        private static DropOrigin _origin;

        // Stop at the real inventory throw request, before launching any physics or RPCs.
        private static bool Capture(Tool __0, DropOrigin __2)
        {
            ++_throws;
            _thrown = __0?.Pointer ?? IntPtr.Zero;
            _origin = __2;
            return false;
        }

        public static void Run(Action<bool, string> check, int threshold, bool falls,
            float health = 1f, float? stamina = null)
        {
            if (!Application.isBatchMode || !NetworkServer.active || NetworkClient.active ||
                (NetworkServer.connections?.Count ?? 0) != 0)
                throw new InvalidOperationException("Run the die drop probe only in the isolated batch player.");

            var probe = new Harmony("local.clockqa.drop");
            var holder = new GameObject("Inactive die holder");
            var item = new GameObject("Inactive focused die");
            holder.SetActive(false);
            item.SetActive(false);
            var original = GameEventManager._instance;
            var previous = GameplaySettings.instance;
            var settings = ScriptableObject.CreateInstance<GameplaySettings>();
            var random = UnityEngine.Random.state;
            const uint dieId = 81735;
            bool registered = false;
            try
            {
                void Stub(Type type, string name, string prefix = nameof(Skip)) =>
                    probe.Patch(AccessTools.DeclaredMethod(type, name), prefix: new HarmonyMethod(typeof(DropProbe), prefix));
                Stub(typeof(NetworkBehaviour), "SendRPCInternal");
                Stub(typeof(PlayerEntity), "SrvTryApplySharedDamage");
                Stub(typeof(InventoryNew), "SrvTryThrow", nameof(Capture));
                GameplaySettings.instance = settings;
                var identity = holder.AddComponent<NetworkIdentity>();
                identity.isServer = true;
                GameEventManager._instance = holder.AddComponent<GameEventManager>();
                GameEventManager._instance.netIdentity = identity;
                var player = holder.AddComponent<PlayerEntity>();
                player.netIdentity = identity;
                player.healthThresholdForDropingADice = 10f;
                player.activeDiceWhenItemDroppedProbability = 1f;
                player.dropItemWhenDamageProbability = 1f;
                var inventory = holder.AddComponent<InventoryNew>();
                inventory.netIdentity = identity;
                player.inventoryNew = inventory;
                var dieIdentity = item.AddComponent<NetworkIdentity>();
                item.AddComponent<BoxCollider>();
                var die = item.AddComponent<DiceTool>();
                die.netIdentity = dieIdentity;
                dieIdentity.netId = dieId;
                dieIdentity.NetworkBehaviours = new NetworkBehaviour[] { die };
                NetworkServer.spawned.Add(dieId, dieIdentity);
                registered = true;
                inventory._state = InventoryState.Create(3).WithSlot(0, die);
                check(inventory.InHand == die, "Native inventory resolves the focused die");

                void Hit(int amount, Source source, bool shouldThrow, int? expectedDamage = null)
                {
                    player.currentHealthSync = player.maxHealthSync = 100;
                    _throws = 0;
                    player.UserCode_CmdRecieveDamage__Entity__Int32__EDamgeSource__NetworkConnectionToClient(
                        null, amount, source, null);
                    check(player.CurrentHealthSync == 100 - (expectedDamage ?? amount) &&
                        (_throws == 0 && !shouldThrow || _throws == 1 && shouldThrow &&
                            _thrown == die.Pointer && _origin == DropOrigin.PlayerDamage),
                        source + " hit " + amount + " at threshold " + threshold + " left " +
                        player.CurrentHealthSync + " HP and requested " + _throws + " throws");
                    check(player.healthThresholdForDropingADice == 10f, "Restored player threshold after hit");
                }

                int first = Math.Max(1, threshold);
                if (health == 0f)
                {
                    Hit(first + 1, Source.GAMEEVENT, false, 0);
                    Hit(first + 1, Source.FALLDMG, false, 0);
                }
                else if (health == 0.5f)
                {
                    Hit(48, Source.GAMEEVENT, false, 24);
                    Hit(50, Source.GAMEEVENT, true, 25);
                    // Two separate half-up rounds would turn 49 into 13.
                    Hit(49, Source.FALLDMG, false, 12);
                    Hit(99, Source.FALLDMG, true, 25);
                }
                else
                {
                    Hit(first - 1, Source.GAMEEVENT, false);
                    Hit(first, Source.GAMEEVENT, true);
                    if (falls)
                    {
                        Hit(48, Source.FALLDMG, false, threshold == 0 ? 0 : 24);
                        Hit(50, Source.FALLDMG, threshold != 0, threshold == 0 ? 0 : 25);
                    }
                }
                Hit(first + 1, Source.NEARDEATH, false);
                inventory._state = inventory._state.WithFocus(1);
                Hit(health == 0.5f ? 2 * (first + 1) : first + 1, Source.GAMEEVENT, false,
                    health == 0f ? 0 : first + 1);
                if (stamina.HasValue)
                {
                    check(HenrysToybox.Current.HealthLossMultiplier == health &&
                        HenrysToybox.Current.StaminaLossMultiplier == stamina.Value, "Loaded both loss multipliers");
                    Hit(12, Source.SHAREDLIFE, false);
                    player.SrvRecieveHeal(null, 7, HealSource.SHAREDLIFE);
                    check(player.CurrentHealthSync == 95, "Shared healing adds its full amount");

                    // Simulate the owning client without starting a transport. The inactive
                    // fixture cannot run a recovery coroutine, so supply positive deltas directly.
                    Stub(typeof(PlayerEntity), nameof(PlayerEntity.CliStartStaminaRecovery));
                    var state = NetworkClient.connectState;
                    try
                    {
                        NetworkServer.active = identity.isServer = false;
                        NetworkClient.connectState = ConnectState.Connected;
                        identity.isClient = identity.isOwned = true;
                        player.maxStamina = 100f;
                        player.currentStamina = 60f;
                        player.CliUpdateStaminaContinuous(-1.25f);
                        check(player.CurrentStamina == 60f - 1.25f * stamina.Value, "Client sprint scales fractional loss");
                        player.CliUpdateStaminaDiscrete(-10f);
                        float remaining = 60f - 11.25f * stamina.Value;
                        check(player.CurrentStamina == remaining, "Client jump scales discrete loss");
                        player.CliUpdateStaminaContinuous(2f);
                        player.CliUpdateStaminaDiscrete(3f);
                        check(player.CurrentStamina == remaining + 5f, "Both forms of stamina recovery stay unchanged");
                    }
                    finally
                    {
                        identity.isClient = identity.isOwned = false;
                        NetworkClient.connectState = state;
                        NetworkServer.active = identity.isServer = true;
                    }
                }
            }
            finally
            {
                probe.UnpatchSelf();
                if (registered) NetworkServer.spawned.Remove(dieId);
                GameEventManager._instance = original;
                GameplaySettings.instance = previous;
                UnityEngine.Random.state = random;
                Object.Destroy(holder);
                Object.Destroy(item);
                Object.Destroy(settings);
            }
        }
    }
}
