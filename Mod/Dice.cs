using System;
using BepInEx.Logging;
using BoardGame.Elements;
using Entities.Player;
using HarmonyLib;
using Items;
using Mirror;
using UnityEngine;
using _200_Dev.Items;
using Pool = Il2CppSystem.Collections.Generic.IList<Items.SODiceTool>;
using Sides = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Items.SODiceTool.DiceRotationInfo>;

namespace Invokyr.Mods
{
    internal static class DiceFaces
    {
        // Server resolution and its face lookup run synchronously on the Unity thread.
        private static IntPtr _resolving;

        internal static void Install(Harmony harmony, ManualLogSource log)
        {
            var execute = AccessTools.DeclaredMethod(typeof(DiceTool), nameof(DiceTool.SrvExecuteDicePostThrowEffect),
                new[] { typeof(PlayerEntity), typeof(int) });
            var lookup = AccessTools.DeclaredMethod(typeof(DiceTool), nameof(DiceTool.CliGetFaceResultByDiceRotationIndex),
                new[] { typeof(int) });
            var hit = AccessTools.DeclaredMethod(typeof(DiceTool), "UserCode_CmdHandleMonsterEntityCollision__Vector3",
                new[] { typeof(Vector3) });
            if (execute?.ReturnType != typeof(bool) || lookup?.ReturnType != typeof(SOFaceResult) || hit?.ReturnType != typeof(void) ||
                AccessTools.DeclaredMethod(typeof(SODiceTool), nameof(SODiceTool.IsOddFace),
                    new[] { typeof(SOFaceResult) })?.ReturnType != typeof(bool))
                throw new MissingMethodException("Player die result bindings changed.");
            harmony.Patch(lookup, prefix: new HarmonyMethod(typeof(DiceFaces), nameof(Restore)));
            harmony.Patch(execute, prefix: new HarmonyMethod(typeof(DiceFaces), nameof(Resolve)),
                finalizer: new HarmonyMethod(typeof(DiceFaces), nameof(Restore)));
            harmony.Patch(hit, prefix: new HarmonyMethod(typeof(DiceFaces), nameof(OnHit)));
            log.LogInfo("Host player dice odd-face protection active.");
        }

        private static void Resolve(DiceTool __instance, ref int __1)
        {
            // Only player inventory throws set pending. Some special dice invert the
            // pattern (e.g. five explosions and one Light). Also verify the actual split.
            if (!HenrysToybox.Current.RemoveNegativeFaces || !NetworkServer.active ||
                !__instance || !__instance.SrvThrowPending) return;
            var data = __instance.DiceData;
            if (data?.itemAlias is not (
                "dice_antigravity" or "dice_boom" or "dice_cocoon" or "dice_fire" or "dice_fireworks" or
                "dice_freeze" or "dice_gather" or "dice_heal" or "dice_idol" or "dice_light" or
                "dice_lightning" or "dice_pelote" or "dice_playcube" or "dice_push" or "dice_revive" or
                "dice_scanner" or "dice_smoke" or "dice_tp")) return;
            var sides = data.diceRotationInfos;
            if (sides == null || sides.Length != 6) return;
            bool hit = __instance.SrvExecuteOnHit;
            int index = hit ? __1 : Top(sides, __instance.transform);
            if ((uint)index >= 6 || !data.IsOddFace(sides[index]?.soFaceResult)) return;

            // Hand the original resolver a real majority index so its effect, RPC and
            // leaderboard agree. Its explicit-index path skips the second physical read.
            __1 = index == 0 ? 1 : 0;
            if (hit) return;
            _resolving = __instance.Pointer;
            __instance.SrvExecuteOnHit = true;
        }

        // Clear the explicit-index flag at lookup, before telemetry, effects or callbacks.
        // The finalizer also covers cancellation, early returns and exceptions.
        private static void Restore(DiceTool __instance)
        {
            if (_resolving == IntPtr.Zero || _resolving != __instance.Pointer) return;
            _resolving = IntPtr.Zero;
            __instance.SrvExecuteOnHit = false;
        }

        // Match GetUpFace at execution time. The die can be nudged during the feedback delay.
        // Its generic tuple return cannot be read reliably through IL2CPP interop.
        private static int Top(Sides sides, Transform transform)
        {
            int best = -1;
            float dot = -1f;
            for (int i = 0; i < 6; ++i)
            {
                var side = sides[i];
                if (side == null) return -1;
                var normal = Quaternion.Inverse(Quaternion.Euler(side.eulerAngles)) * Vector3.up;
                float y = transform.TransformDirection(normal).y;
                if (y <= dot) continue;
                best = i;
                dot = y;
            }
            return dot >= .5f ? best : -1;
        }

        // An Idol cannot spawn mid-air. Teleport cannot hit a Weeping Angel, and
        // the stock command has no target ID. Defer only these corrected impacts.
        private static bool OnHit(DiceTool __instance, Vector3 __0)
        {
            if (!HenrysToybox.Current.RemoveNegativeFaces || !NetworkServer.active || !__instance.SrvThrowPending) return true;
            var data = __instance.DiceData;
            if (data?.itemAlias is not ("dice_idol" or "dice_tp")) return true;
            var sides = data.diceRotationInfos;
            if (sides == null || sides.Length != 6) return true;
            for (int i = 0; i < 6; ++i)
            {
                var side = sides[i];
                if (side == null || side.eulerAngles != __0) continue;
                if (!data.IsOddFace(side.soFaceResult)) return true;
                __instance.hitCollider = true;
                return false;
            }
            return true;
        }
    }

    internal static class TableDice
    {
        private static ManualLogSource _log;
        private static bool _failed;
        private static SOItemLookup _lookup;
        private static GameObject _prefab;
        private static SODiceTool[] _dice;
        private static TableLayout[] _layouts;
        private static readonly System.Random Draw = new();
        [ThreadStatic] private static bool _pending;

        internal static void Install(Harmony harmony, ManualLogSource log, DifficultySettings settings)
        {
            var spawn = HenrysToybox.Require(typeof(DangerToolStorage), "SrvSpawnToolAtAnchor", false,
                typeof(void), typeof(Transform), typeof(DiceSetEntry));
            var roll = HenrysToybox.Require(typeof(SODiceTool), "RollFromSpawnPool", true,
                typeof(SODiceTool), typeof(Pool));
            HenrysToybox.Require(typeof(SOItemLookup), "get_diceTools", false,
                typeof(Il2CppSystem.Collections.Generic.List<SODiceTool>));
            HenrysToybox.Require(typeof(SOItemLookup), "TryGetDiceTool", true,
                typeof(bool), typeof(ulong), typeof(SODiceTool).MakeByRefType());
            _log = log;
            _failed = false;
            _lookup = null;
            harmony.Patch(roll, postfix: new HarmonyMethod(typeof(TableDice), nameof(Choose)));
            harmony.Patch(spawn, prefix: new HarmonyMethod(typeof(TableDice), nameof(Enter)),
                finalizer: new HarmonyMethod(typeof(TableDice), nameof(Exit)));
            log.LogInfo("Host table dice adjustments enabled. Blessed " + settings.BlessedFaceAdjustment +
                ", cursed " + settings.CursedFaceAdjustment + ".");
        }

        // Other callers include bees and mimics. Only intercept the first pool draw
        // inside the host's table offer, before the stock prefab and network spawn.
        private static void Enter(out bool __state)
        {
            __state = _pending;
            _pending = !_failed && HenrysToybox.Current.HasTableDice && NetworkServer.active;
        }

        private static void Exit(bool __state) => _pending = __state;

        private static void Choose(ref SODiceTool __result)
        {
            if (!_pending) return;
            _pending = false;
            try
            {
                var settings = HenrysToybox.Current;
                if (!settings.HasTableDice || __result == null || !NetworkServer.active) return;
                var lookup = SOItemLookup.Instance;
                var prefab = __result.prefab;
                if (lookup == null || prefab == null) return;
                if (lookup != _lookup || prefab != _prefab) Cache(lookup, prefab);
                for (int i = 0; i < _dice.Length; ++i)
                {
                    if (_dice[i].Pointer != __result.Pointer) continue;
                    int pick = TableDraw.Pick(_layouts, i, settings.BlessedFaceAdjustment,
                        settings.CursedFaceAdjustment, Draw.NextDouble());
                    var replacement = _dice[pick];
                    if (pick != i && replacement != null && replacement.IsAllowedInSpawnPool &&
                        SOItemLookup.TryGetDiceTool(replacement.Id, out var resolved) && resolved == replacement)
                        __result = replacement;
                    return;
                }
            }
            catch (Exception ex)
            {
                // A missing reward can stall the board. Leave the game's draw intact.
                _failed = true;
                _log.LogWarning("Table dice adjustment disabled for this session. " + ex);
            }
        }

        // Read the authored faces. The game's No Blessing rule applies later when
        // the die is displayed and rolled, even if this selection added blessings.
        private static void Cache(SOItemLookup lookup, GameObject prefab)
        {
            var tools = lookup.diceTools;
            var dice = new SODiceTool[tools.Count];
            var layouts = new TableLayout[tools.Count];
            int count = 0;
            for (int i = 0; i < tools.Count; ++i)
            {
                var die = tools[i];
                if (die == null || die.prefab != prefab || !die.useRequireBoard || !die.useRequireHitBoard ||
                    die.ShrinkOnBoardAnimationEnd || die.useCustomScore || !die.IsAllowedInSpawnPool ||
                    die.itemAlias is "blessedtestonly" or "normaldice13_1" or "normaldice46" ||
                    !TryLayout(die, out var layout)) continue;
                dice[count] = die;
                layouts[count++] = layout;
            }
            Array.Resize(ref dice, count);
            Array.Resize(ref layouts, count);
            _dice = dice;
            _layouts = layouts;
            _lookup = lookup;
            _prefab = prefab;
        }

        private static bool TryLayout(SODiceTool die, out TableLayout layout)
        {
            layout = default;
            var sides = die.diceRotationInfos;
            if (sides == null || sides.Length != 6) return false;
            Span<int> numbers = stackalloc int[6];
            int blessed = 0, cursed = 0;
            for (int i = 0; i < sides.Length; ++i)
            {
                var face = sides[i]?.soFaceResult;
                if (face == null) return false;
                var special = face.TryCast<SOFaceResultCellEffect>();
                if (special != null)
                {
                    if (special.IsBlessing) ++blessed;
                    else if (special.IsCurse) ++cursed;
                    else return false;
                    numbers[i] = special.DigitResult;
                }
                else numbers[i] = face.TryCast<SOFaceResultNumbered>()?.DigitResult ?? 0;
                if (numbers[i] < 1 || numbers[i] > 6) return false;
            }
            numbers.Sort();
            int digits = 0;
            foreach (int number in numbers) digits = digits * 10 + number;
            layout = new TableLayout(digits, blessed, cursed);
            return true;
        }
    }
}
