using System;
using BepInEx.Logging;
using BoardGame.Elements;
using Entities;
using Entities.Player;
using HarmonyLib;
using Items;
using Mirror;
using _200_Dev.Database.HouseRule;
using _200_Dev.EndGame;
using _200_Dev.Entities.Interfaces;
using _200_Dev.EnvironmentElements.Shop;
using static Invokyr.Mods.HenrysToybox;
using DamageSource = _200_Dev.Entities.Interfaces.IDamageDealer.EDamgeSource;

namespace Invokyr.Mods
{
    internal static class DifficultyModifiers
    {
        private static System.Reflection.MethodInfo PlayerDamage()
        {
            var player = typeof(PlayerEntity);
            var method = Require(player, nameof(PlayerEntity.SrvRecieveDamage), false, typeof(void),
                typeof(Entity), typeof(int), typeof(IDamageDealer.EDamgeSource));
            if (method.DeclaringType != player) throw new MissingMethodException(player.FullName, method.Name);
            return method;
        }

        internal static void InstallDamage(Harmony harmony, ManualLogSource log)
        {
            harmony.Patch(PlayerDamage(), prefix: new HarmonyMethod(typeof(DifficultyModifiers), nameof(Damage)));
            log.LogInfo("Host health loss multiplier = " + Current.HealthLossMultiplier +
                        ", fall damage multiplier = " + Current.FallDamageMultiplier);
        }

        internal static void InstallStamina(Harmony harmony, ManualLogSource log)
        {
            var player = typeof(PlayerEntity);
            var continuous = Require(player, nameof(PlayerEntity.CliUpdateStaminaContinuous), false, typeof(void), typeof(float));
            var discrete = Require(player, nameof(PlayerEntity.CliUpdateStaminaDiscrete), false, typeof(void), typeof(float));
            var prefix = new HarmonyMethod(typeof(DifficultyModifiers), nameof(Stamina));
            harmony.Patch(continuous, prefix: prefix);
            harmony.Patch(discrete, prefix: prefix);
            log.LogInfo("Local stamina loss multiplier = " + Current.StaminaLossMultiplier);
        }

        // The owning client runs both costs and recovery. Let zero-cost jumps keep their usual recovery delay.
        private static void Stamina(ref float __0)
        {
            if (__0 < 0f) __0 *= Current.StaminaLossMultiplier;
        }

        internal static void InstallDrop(Harmony harmony, ManualLogSource log, int threshold)
        {
            var player = typeof(PlayerEntity);
            Require(player, "get_healthThresholdForDropingADice", false, typeof(float));
            Require(player, "set_healthThresholdForDropingADice", false, typeof(void), typeof(float));
            harmony.Patch(PlayerDamage(), prefix: new HarmonyMethod(typeof(DifficultyModifiers), nameof(EnterHit)),
                finalizer: new HarmonyMethod(typeof(DifficultyModifiers), nameof(ExitHit)));
            log.LogInfo("Host die drop threshold = " + threshold);
        }

        // Keep the normal recovery exemptions, inventory checks and throw mechanics.
        // A cancelled hit can skip this prefix, so only restore a value we changed.
        private static void EnterHit(PlayerEntity __instance, out float? __state)
        {
            __state = null;
            int threshold = Current.DiceDropThreshold;
            if (threshold == DifficultySettings.DefaultDiceDropThreshold || !NetworkServer.active) return;
            __state = __instance.healthThresholdForDropingADice;
            // The game compares integer damage with >= even when the hit is zero.
            __instance.healthThresholdForDropingADice = Math.Max(1, threshold);
        }

        private static void ExitHit(PlayerEntity __instance, float? __state)
        {
            if (__state.HasValue) __instance.healthThresholdForDropingADice = __state.Value;
        }

        // Apply the multiplier once per hit, even when the party shares HP.
        private static bool Damage(ref int __1, DamageSource __2)
        {
            if (!NetworkServer.active || __1 <= 0 || __1 == int.MaxValue ||
                __2 is DamageSource.SHAREDLIFE or DamageSource.NEARDEATH or DamageSource.UPGRADE
                    or DamageSource.NOTINZONE or DamageSource.GIVEUP or DamageSource.RESTART
                    or DamageSource.LOSTVOID or DamageSource.QUICKSAND) return true;

            float multiplier = Current.HealthLossMultiplier;
            if (__2 == DamageSource.FALLDMG) multiplier *= Current.FallDamageMultiplier;
            if (multiplier == 1f) return true;
            __1 = DifficultySettings.ScaleAmount(__1, multiplier);
            return __1 > 0;
        }

        internal static void InstallBudget(Harmony harmony, ManualLogSource log, float multiplier)
        {
            // IL2CPP can inline the manager wrapper into the draw. Intercept the curve read it calls.
            var method = Require(typeof(RoundSettings), "GetHouseRuleTargetSum", false, typeof(int), typeof(int));
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(DifficultyModifiers), nameof(Budget)));
            log.LogInfo("Host random house rule budget multiplier = " + multiplier);
        }

        // Only the random board generator requests this budget. Explicit rule lists
        // and the replicated IDs of rules already chosen pass through unchanged.
        private static void Budget(ref int __result)
        {
            float multiplier = Current.HouseRuleBudgetMultiplier;
            if (multiplier != 1f && NetworkServer.active)
                __result = DifficultySettings.ScaleAmount(__result, multiplier);
        }
    }

    internal static class Economy
    {
        internal static void InstallPrices(Harmony harmony, ManualLogSource log, float multiplier)
        {
            var manager = typeof(ShopItemSlotsManager);
            var slot = typeof(ShopItemSlot);
            Require(manager, "AllSlots", false, typeof(Il2CppSystem.Collections.Generic.IEnumerable<ShopItemSlot>));
            Require(slot, "get_dataUID", false, typeof(int));
            Require(slot, "get__shopItem", false, typeof(ShopItem));
            Require(slot, "get__isDiscounted", false, typeof(bool));
            Require(slot, "get_Network_originalPrice", false, typeof(int));
            Require(slot, "set_Network_originalPrice", false, typeof(void), typeof(int));
            Require(slot, "get_Price", false, typeof(int));
            Require(slot, "set_Price", false, typeof(void), typeof(int));
            var stock = Require(manager, "SrvInstantiateItems", false, typeof(void));
            var refill = Require(typeof(ShopConsumableItemSlot), "SrvOnBought", false, typeof(bool), typeof(PlayerEntity));
            harmony.Patch(stock, postfix: new HarmonyMethod(typeof(Economy), nameof(Stock)));
            harmony.Patch(refill, postfix: new HarmonyMethod(typeof(Economy), nameof(Refill)));
            log.LogInfo("Host shop price multiplier = " + multiplier);
        }

        // The game has already rolled its sales and applied inflation. Use the same
        // SyncVar setters as the game so crossed-out prices and purchase locks agree.
        private static void Stock(ShopItemSlotsManager __instance)
        {
            float multiplier = Current.ShopPriceMultiplier;
            if (multiplier == 1f || !NetworkServer.active) return;
            var slots = __instance.AllSlots().GetEnumerator();
            var iterator = slots.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (iterator.MoveNext()) ApplyPrice(slots.Current, multiplier, initialStock: true);
        }

        // A refill recalculates only Price. The crossed-out price was already scaled at stocking.
        // Destroyed slots have already cleared dataUID and must stay non-interactive.
        private static void Refill(ShopConsumableItemSlot __instance, bool __result)
        {
            float multiplier = Current.ShopPriceMultiplier;
            if (multiplier != 1f && __result && NetworkServer.active) ApplyPrice(__instance, multiplier, initialStock: false);
        }

        private static void ApplyPrice(ShopItemSlot slot, float multiplier, bool initialStock)
        {
            if (slot == null || slot.dataUID == 0 || slot._shopItem == null) return;
            if (initialStock && slot._isDiscounted)
                slot.Network_originalPrice = DifficultySettings.ScaleAmount(slot.Network_originalPrice, multiplier);
            slot.Price = DifficultySettings.ScaleAmount(slot.Price, multiplier);
        }

        internal static void InstallScore(Harmony harmony, ManualLogSource log, float multiplier)
        {
            var board = typeof(BoardGameToolShop);
            var round = typeof(RoundEndManager);
            Require(board, "get_NetworkboardScoreMultiplier", false, typeof(float));
            Require(board, "set_NetworkboardScoreMultiplier", false, typeof(void), typeof(float));
            Require(round, "SrvSetScoreMultiplier", false, typeof(void), typeof(float));
            var start = Require(round, "OnStartClient", false, typeof(void));
            var offer = Require(board, "OnStartServer", false, typeof(void));
            var tier = Require(board, "SrvSetBoardScoreMultiplier", false, typeof(void), typeof(float));
            if (start.DeclaringType != round || offer.DeclaringType != board)
                throw new System.MissingMethodException("Missing board or round initialization override.");
            harmony.Patch(start, postfix: new HarmonyMethod(typeof(Economy), nameof(OpeningBoard)));
            harmony.Patch(offer, postfix: new HarmonyMethod(typeof(Economy), nameof(Offer)));
            harmony.Patch(tier, prefix: new HarmonyMethod(typeof(Economy), nameof(Tier)));
            log.LogInfo("Host round score multiplier = " + multiplier);
        }

        // The opening round has no shop offer. Publish the factor at startup so it
        // reaches every client well before their local score animation starts.
        private static void OpeningBoard(RoundEndManager __instance)
        {
            float multiplier = Current.ScoreMultiplier;
            if (multiplier != 1f && NetworkServer.active && __instance.isServer)
                __instance.SrvSetScoreMultiplier(multiplier);
        }

        // Most boards keep the prefab's 1x. The shop later assigns absolute bonuses
        // to higher tiers. GameTable copies this already scaled value into the round.
        private static void Offer(BoardGameToolShop __instance)
        {
            float multiplier = Current.ScoreMultiplier;
            if (multiplier != 1f && NetworkServer.active && __instance.NetworkboardScoreMultiplier == 1f)
                __instance.NetworkboardScoreMultiplier = multiplier;
        }

        private static void Tier(ref float __0)
        {
            float multiplier = Current.ScoreMultiplier;
            if (multiplier != 1f && NetworkServer.active) __0 *= multiplier;
        }
    }

    internal static class ReviveHealth
    {
        // Both die effects and lethal-hit recovery heal synchronously. A Heal roll can
        // revive several bodies. Save the previous scope across nested calls and errors.
        private struct Scope
        {
            internal int Amount;
            internal IntPtr Player;
            internal bool HealDie;
        }

        [ThreadStatic] private static Scope _active;

        internal static void Reset() => _active = default;

        internal static void Install(Harmony harmony, ManualLogSource log, DifficultySettings settings)
        {
            var player = typeof(PlayerEntity);
            var entity = typeof(Entity);
            HarmonyMethod Hook(string name) => new(typeof(ReviveHealth), name);
            void Scoped(Type type, string method, Type result, string prefix, string finalizer, params Type[] args)
            {
                var target = Require(type, method, false, result, args);
                // Never fall back to a base implementation shared by unrelated effects or monsters.
                if (target.DeclaringType != type) throw new MissingMethodException(type.FullName, method);
                harmony.Patch(target, prefix: Hook(prefix), finalizer: Hook(finalizer));
            }
            void Command(string name, string prefix)
            {
                Require(player, name, false, typeof(void), typeof(int));
                Require(typeof(NetworkReaderExtensions), "ReadVarInt", true, typeof(int), typeof(NetworkReader));
                harmony.Patch(Require(player, "Invoke" + name, true, typeof(void), typeof(NetworkBehaviour),
                    typeof(NetworkReader), typeof(NetworkConnectionToClient)), prefix: Hook(prefix));
            }

            Require(entity, "get_MaxHealthSync", false, typeof(int));
            if (settings.ReviveDice > 0)
                Scoped(typeof(SOFaceResultRevive), "SrvExecuteEffect", typeof(bool), nameof(EnterRevive),
                    nameof(ExitDie), typeof(CheatTool), player);
            if (settings.HealDice > 0 || settings.HealDiceMultiplier != 1f)
                Scoped(typeof(SOFaceResultHeal), "SrvExecuteEffect", typeof(bool), nameof(EnterHeal),
                    nameof(ExitDie), typeof(CheatTool), player);
            if (settings.HealDiceMultiplier != 1f)
            {
                var target = Require(player, nameof(PlayerEntity.SrvRecieveHeal), false, typeof(void),
                    entity, typeof(int), typeof(IDamageDealer.EHealingSource));
                if (target.DeclaringType != player) throw new MissingMethodException(player.FullName, target.Name);
                harmony.Patch(target, prefix: Hook(nameof(LivingHeal)));
            }
            if (settings.Mirror > 0 || settings.AutoReviveDice > 0)
            {
                if (settings.Mirror > 0)
                {
                    Require(player, "get__mirrorResurrectHealAmount", false, typeof(int));
                    Require(player, "set__mirrorResurrectHealAmount", false, typeof(void), typeof(int));
                }
                Scoped(player, nameof(PlayerEntity.SrvHandleProjectedDeath), typeof(void), nameof(EnterDeath),
                    nameof(ExitDeath), entity, typeof(IDamageDealer.EDamgeSource));
            }
            if (settings.ReviveDice > 0 || settings.HealDice > 0 || settings.AutoReviveDice > 0)
                harmony.Patch(Require(entity, nameof(Entity.SrvRecieveHeal), false, typeof(void),
                    entity, typeof(int), typeof(IDamageDealer.EHealingSource)), prefix: Hook(nameof(Heal)));
            if (settings.EndOfRound > 0)
                Command("UserCode_CmdResurrectWithSoul__Int32", nameof(Soul));
            if (settings.PhoenixDown > 0)
                Command("UserCode_CmdResurrect__Int32", nameof(Phoenix));
            log.LogInfo("Host health settings active. Heal die multiplier = " + settings.HealDiceMultiplier);
        }

        private static void EnterRevive(out Scope __state) => EnterDie(Current.ReviveDice, out __state);
        private static void EnterHeal(out Scope __state) =>
            EnterDie(Current.HealDice, out __state, Current.HealDiceMultiplier != 1f);

        // Only the direct Heal die hit uses ITEM in this scope. The native player
        // applies Reduced Heal and Shared Life next. Revivals use RESURRECT instead.
        private static bool LivingHeal(ref int __1, IDamageDealer.EHealingSource __2)
        {
            if (!_active.HealDie || __2 != IDamageDealer.EHealingSource.ITEM || !NetworkServer.active) return true;
            // Leave room for the game's integer addition before it caps HP.
            __1 = Math.Min(DifficultySettings.ScaleAmount(__1, Current.HealDiceMultiplier), int.MaxValue / 2);
            return __1 > 0;
        }

        private static void EnterDie(int amount, out Scope previous, bool healDie = false)
        {
            previous = _active;
            if (amount > 0 || healDie) _active = new Scope { Amount = amount, HealDie = healDie };
        }

        private static void ExitDie(Scope __state) => _active = __state;

        // Let the game roll and consume a carried die first. If it falls back to
        // the mirror, that branch sets health directly from a per-player field.
        private static void EnterDeath(PlayerEntity __instance, out (Scope prior, int? mirror) __state)
        {
            __state = (_active, null);
            if ((Current.Mirror == 0 && Current.AutoReviveDice == 0) || !NetworkServer.active) return;
            _active = new Scope { Amount = Current.AutoReviveDice, Player = __instance.Pointer };
            if (Current.Mirror == 0) return;
            int amount = DifficultySettings.ClampReviveHealth(Current.Mirror, __instance.MaxHealthSync);
            if (amount == 0) return;
            __state.mirror = __instance._mirrorResurrectHealAmount;
            __instance._mirrorResurrectHealAmount = amount;
        }

        private static void ExitDeath(PlayerEntity __instance, (Scope prior, int? mirror) __state)
        {
            _active = __state.prior;
            if (__state.mirror is int original) __instance._mirrorResurrectHealAmount = original;
        }

        // The player calls the base implementation to bypass shared life. Change
        // its input before the original heal event, RPC and replicated HP update.
        private static void Heal(Entity __instance, ref int __1, IDamageDealer.EHealingSource __2)
        {
            if (_active.Amount <= 0 || __2 != IDamageDealer.EHealingSource.RESURRECT || !NetworkServer.active ||
                (_active.Player != IntPtr.Zero && _active.Player != __instance.Pointer) ||
                __instance.TryCast<PlayerEntity>() == null) return;
            int hp = DifficultySettings.ClampReviveHealth(_active.Amount, __instance.MaxHealthSync);
            if (hp > 0) __1 = hp;
        }

        // IL2CPP can inline the command body in Mirror's receiving stub. Read the
        // same single argument here and pass the host value to the original body
        // before it schedules the soul callback. Leave other payloads to Mirror.
        private static bool Soul(NetworkBehaviour __0, NetworkReader __1) => Receive(__0, __1, true);
        private static bool Phoenix(NetworkBehaviour __0, NetworkReader __1) => Receive(__0, __1, false);

        private static bool Receive(NetworkBehaviour target, NetworkReader reader, bool soul)
        {
            int amount = soul ? Current.EndOfRound : Current.PhoenixDown;
            if (amount <= 0 || !NetworkServer.active || reader.Remaining <= 0) return true;
            var player = target.TryCast<PlayerEntity>();
            if (player == null) return true;
            int hp = DifficultySettings.ClampReviveHealth(amount, player.MaxHealthSync);
            if (hp == 0) return true;
            int start = reader.Position;
            try { NetworkReaderExtensions.ReadVarInt(reader); }
            catch (Il2CppInterop.Runtime.Il2CppException)
            {
                reader.Position = start;
                return true;
            }
            if (reader.Remaining != 0)
            {
                reader.Position = start;
                return true;
            }
            if (soul) player.UserCode_CmdResurrectWithSoul__Int32(hp);
            else player.UserCode_CmdResurrect__Int32(hp);
            return false;
        }
    }
}
