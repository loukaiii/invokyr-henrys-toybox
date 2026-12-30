using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using BoardGame.Systems;
using Mirror;
using _200_Dev.Utility;
using _200_Dev.UI.Networking;
using _200_Dev.EnvironmentElements.Furnitures;
using _200_Dev.EnvironmentElements.Shop;
using EnvironmentElements;

namespace Invokyr.Mods.Tests
{
    // Isolated IL2CPP test only. Never install this DLL in the playable game.
    // The marker and batch profile must both match before the probe owns the process.
    [BepInPlugin("local.clockqa.probe", "Henry's Toybox QA", HenrysToybox.Version)]
    [BepInDependency("invokyr.mods.henrystoybox", BepInDependency.DependencyFlags.SoftDependency)]
    public class ToyboxProbe : BasePlugin
    {
        static string file;
        static int checks, normal, fake;
        static bool dead;
        static bool? wouldRetry;
        static bool BlockReload(bool __runOriginal)
        {
            wouldRetry = __runOriginal;
            return false;
        }

        static void CheckRetry(UIManager ui, bool expected, string label)
        {
            ui.SrvCanRetry = true;
            wouldRetry = null;
            ui.SrvRetryRun("game_over");
            Check(wouldRetry == expected, label + " value=" + wouldRetry);
        }

        static void Msg(string m)
        {
            File.AppendAllText(file, m + "\n");
        }

        static void Check(bool value, string label)
        {
            if (!value)
                throw new Exception("FAILED: " + label);
            checks++;
            Msg("pass " + label);
        }

        static bool Fake(string __0)
        {
            Msg("fake screen: " + __0);
            fake++;
            UIManager.IsGameOver = true;
            return false;
        }

        static bool Normal(string __0)
        {
            Msg("normal screen: " + __0);
            normal++;
            UIManager.IsGameOver = true;
            return false;
        }

        static bool AllDead(ref bool __result)
        {
            __result = dead;
            return false;
        }

        public override void Load()
        {
            if (!Application.isBatchMode || Path.GetFileName(Application.persistentDataPath) != "CamQA01" ||
                !File.Exists(Path.Combine(Paths.GameRootPath, "clock-qa-mode.txt")) || NetworkServer.active || NetworkClient.active)
                return;
            file = Path.Combine(Paths.GameRootPath, "camera-check.txt");
            File.WriteAllText(file, DateTime.Now.ToString("O") + "\n");
            int code = 1;
            try
            {
                Run();
                Msg("PASS " + checks);
                code = 0;
            }
            catch (Exception ex)
            {
                Msg(ex.ToString());
            }

            Log.LogInfo("Finished isolated clock QA, exit code " + code);
            System.Threading.Thread.Sleep(500);
            Environment.Exit(code);
        }

        private static void Run()
        {
            Msg("persistentDataPath=" + Application.persistentDataPath);
            Check(Path.GetFileName(Application.persistentDataPath) == "CamQA01", "test profile");
            var mode = File.ReadAllText(Path.Combine(Paths.GameRootPath, "clock-qa-mode.txt")).Trim();
            Msg("Mode " + mode + " / Invokyr " + Application.version);
            const string id = "invokyr.mods.henrystoybox";
            Check(IL2CPPChainloader.Instance.Plugins.TryGetValue(id, out var plugin) && plugin.Instance != null,
                "Henry's Toybox plugin loaded");
            Check(plugin.Metadata.Name == "Henry's Toybox" &&
                  plugin.Metadata.Version.ToString() == HenrysToybox.Version &&
                  Path.GetFileName(plugin.Location) == "invokyr-henrys-toybox.dll",
                "Expected plugin name, version and DLL");
            LobbyProbe.Run(Check, mode is "lobby" or "stats");
            if (mode is "default" or "fresh")
                foreach (var method in Harmony.GetAllPatchedMethods())
                    foreach (string owner in Harmony.GetPatchInfo(method).Owners)
                        if (owner.StartsWith(id, StringComparison.Ordinal))
                            Check(owner == id + ".local", "Unexpected default hook " + owner);
            bool menuHooks = HenrysToybox.Current.Local || HenrysToybox.Current.DefaultLobbyType == "private";
            if (mode == "menu")
            {
                Check(Harmony.HasAnyPatches(id + ".local") == menuHooks, "Menu hooks follow the available choices");
                LocalMenuProbe.Run(Check);
                return;
            }
            if (mode == "local")
            {
                LocalProbe.Run(Check);
                return;
            }
            if (mode == "intro")
            {
                EventProbe.CheckIntro(Check);
                return;
            }
            if (mode == "fresh")
            {
                string[] ini = File.ReadAllLines(Path.Combine(Paths.ConfigPath, "invokyr-henrys-toybox.ini"));
                Check(ini.Where(line => line.StartsWith("[")).SequenceEqual(new[] { "[Difficulty]", "[Events]", "[Lobby]", "[Items]" }) &&
                    ini.Contains("AlwaysOldClock = false") && ini.Contains("RewindCost = 0") && ini.Contains("LobbyToggle = false") &&
                    ini.Contains("Local = true") && ini.Contains("DefaultLobbyType = Public") &&
                    ini.Contains("HealDiceMultiplier = 1") && ini.Contains("DiceDropThreshold = 10") &&
                    ini.Contains("HealthLossMultiplier = 1") && ini.Contains("StaminaLossMultiplier = 1") &&
                    ini.Contains("SaveBeforeEventDraw = false") && ini.Contains("SkipEventIntro = false") &&
                    ini.Count(line => line.StartsWith("HouseRuleWeight.")) == 19 &&
                    ini.Count(line => line.StartsWith("CurseWeight.")) == 3 &&
                    ini.Count(line => line.StartsWith("ItemWeight.")) == 28 && ini.Count(line => line.StartsWith("IdolWeight.")) == 19 &&
                    ini.Count(line => line.StartsWith("Monster.")) == 27 && ini.Count(line => line.StartsWith("Weight.")) == 43,
                    "Plugin created the complete four-section INI");
            }
            bool pacing = mode is "pacing" or "pacing-off" or "no-rolls";
            bool balance = mode is "balance" or "balance-off" or "balance-low";
            bool losses = mode is "losses" or "losses-off";
            bool combined = mode is "dice-tuning" or "dice-zero";
            bool heal = combined || mode == "heal-only";
            bool drop = combined || losses || mode == "drop-only";
            if (heal || drop || pacing || balance || mode is "weights" or "default" or "fresh" or "lobby" or "difficulty" or "events" or "items" or "items-off")
            {
                Check(!Harmony.HasAnyPatches(id) && !Harmony.HasAnyPatches(id + ".protection"),
                    "Clock and checkpoint protection disabled");
                foreach (string feature in new[] { "spawns", "events", "stats", "resume", "respawn", "dice", "revive", "table", "items",
                    "spawnDelay", "fall", "stamina", "rules", "curseweights", "prices", "score", "drop", "eventsave", "local" })
                {
                    bool expected = (feature == "local" && menuHooks) || (mode == "difficulty" && feature == "dice") ||
                        (heal && feature == "revive") || (drop && feature == "drop") || ((combined || losses) && feature == "fall") ||
                        (losses && feature == "stamina") ||
                        (pacing && (feature == "resume" || (mode != "no-rolls" && feature == "spawnDelay"))) ||
                        (balance && feature is "fall" or "rules" or "prices" or "score") ||
                        (mode == "weights" && feature is "rules" or "curseweights") ||
                        (mode == "items-off" && feature == "items") || mode == feature;
                    Check(Harmony.HasAnyPatches(id + "." + feature) == expected, feature + " hooks enabled = " + expected);
                }
                Check(BoardWeights.RulesInstalled == (mode == "weights"), "House rule draw hook follows settings");
                if (heal || drop || pacing || balance || mode is "weights" or "events" or "items" or "items-off")
                {
                    NetworkServer.active = true;
                    try
                    {
                        if (heal || drop)
                        {
                            if (heal) ReviveProbe.Run(Check, mode);
                            if (mode == "losses") DropProbe.Run(Check, 25, true, health: 0.5f, stamina: 2f);
                            else if (mode == "losses-off") DropProbe.Run(Check, 15, false, health: 0f, stamina: 0f);
                            else if (drop) DropProbe.Run(Check, mode == "dice-zero" ? 0 : 25, combined);
                        }
                        else if (mode == "weights") HouseRuleProbe.Run(Check);
                        else if (mode == "events") EventProbe.Run(Check);
                        else if (pacing) TimerProbe.Run(Check, mode);
                        else if (balance) BalanceProbe.Run(Check, mode);
                        else ItemProbe.Run(Check, mode == "items-off");
                    }
                    finally { NetworkServer.active = false; }
                }
                return;
            }
            foreach (var method in new[]
            {
                typeof(BoardGameRulesEngine).GetMethod("SrvGameOverIfAllPlayersDead"),
                typeof(BoardGameRulesEngine).GetMethod("SrvGameOver"),
                typeof(GameRoomFurnituresManager).GetMethod("IsFurnitureActive")
            })
                Check(Harmony.GetPatchInfo(method)?.Owners.Contains("invokyr.mods.henrystoybox") == true, "hook " + method.Name);
            var go = new GameObject("QA");
            go.SetActive(false);
            var furn = go.AddComponent<GameRoomFurnituresManager>();
            GameRoomFurnituresManager.Instance = furn;
            var slot = go.AddComponent<ShopFurnitureItemSlot>();
            var item = ScriptableObject.CreateInstance<ShopFurnitureItemData>();
            slot._data = item;
            slot._price = 99;
            item._furniture = EGameRoomFurniture.OLD_CLOCK;
            Check(!NetworkServer.active && !furn.IsFurnitureActive(EGameRoomFurniture.OLD_CLOCK), "client sees vanilla clock");
            NetworkServer.active = true;
            if (mode == "dice")
                DiceProbe.Run(Check);
            if (mode == "revive")
                ReviveProbe.Run(Check);
            if (mode == "table")
                TableProbe.Run(Check);
            if (mode == "spawns" || mode == "stats")
                EventProbe.Run(Check);
            if (mode == "spawns")
                EventProbe.CheckSpawns(Check);
            if (mode == "stats")
                StatsProbe.Run(Check);
            if (mode is "timers" or "off" or "stats")
                TimerProbe.Run(Check, mode);

            Check(furn.IsFurnitureActive(EGameRoomFurniture.OLD_CLOCK), "host sees virtual clock");
            Check(!slot.IsBuyable(999), "clock purchase rejected");
            item._furniture = EGameRoomFurniture.MAP;
            Check(slot.IsBuyable(999) && !slot.IsBuyable(0), "other furniture obeys budget");
            Check(!furn.IsFurnitureActive(EGameRoomFurniture.MAP) && !furn._activeFurnitures.Contains(EGameRoomFurniture.OLD_CLOCK), "real set untouched");
            var filter = new ShopItemSlotsManager.__c__DisplayClass21_0<ShopFurnitureItemData>();
            filter.furnituresManager = furn;
            foreach (var value in Enum.GetValues<EGameRoomFurniture>())
            {
                item._furniture = value;
                bool clock = value == EGameRoomFurniture.OLD_CLOCK;
                Check(filter._SrvInstantiateUniqueFurnitures_b__1(item) == clock && filter._SrvInstantiateUniqueFurnitures_b__3(item) != clock, "native random and guaranteed stock " + value);
            }

            var rules = go.AddComponent<BoardGameRulesEngine>();
            var ui = go.AddComponent<UIManager>();
            var zone = go.AddComponent<ZoneManager>();
            ZoneManager.Instance = zone;
            Check(UIManager.Instance == ui, "UI instance");
            var h = new Harmony("local.clockqa.stubs");
            h.Patch(typeof(UIManager).GetMethod("SrvDisplayFakeGameOverScreen"), prefix: new HarmonyMethod(typeof(ToyboxProbe), nameof(Fake)));
            h.Patch(typeof(UIManager).GetMethod("SrvDisplayGameOverScreen"), prefix: new HarmonyMethod(typeof(ToyboxProbe), nameof(Normal)));
            h.Patch(typeof(BoardGameRulesEngine).GetMethod("SrvAllPlayersDead"), prefix: new HarmonyMethod(typeof(ToyboxProbe), nameof(AllDead)));
            var retryMethod = typeof(UIManager).GetMethod("SrvRetryRun");
            foreach (var method in new[]
            {
                typeof(Save).GetMethod("SrvOnRunEnded"),
                retryMethod
            })
                Check(Harmony.GetPatchInfo(method)?.Owners.Contains("invokyr.mods.henrystoybox.protection") == true, "guard " + method.Name);
            h.Patch(retryMethod, prefix: new HarmonyMethod(typeof(ToyboxProbe), nameof(BlockReload)) { priority = Priority.Last });
            var name = "QA" + Guid.NewGuid().ToString("N");
            Save.CurrentSaveSlot = name;
            Check(Save.TryGetSaveFilePath(name, out var parsed, out var path) && parsed == name && path.Contains("CamQA01") && !File.Exists(path), "isolated temp slot " + path);
            string root = Path.GetFullPath(Path.Combine(Application.persistentDataPath, "saves"));
            Check(Path.GetFullPath(Path.GetDirectoryName(path)) == root, "save directory");
            try
            {
                var expected = (mode == "stats" ? "926,695,1875" : mode == "spawns" ? "734,234,2000" : "1234,1234,2500").Split(',');
                int first = int.Parse(expected[0]), second = int.Parse(expected[1]), afterEndless = int.Parse(expected[2]);
                Check(File.Exists(Path.Combine(Paths.ConfigPath, "invokyr-henrys-toybox.ini")), "config exists");
                var data = new SaveData
                {
                    version = 22
                };
                data.shop.visitCount = 4;
                data.bank.currentTotalScore = 1234;
                var collection = new CollectionSaveData();
                Check(Save.WriteSaveToFile(name, path, data, null, new SaveMetadata(), collection), "write Classic");
                var before = File.ReadAllBytes(path);
                Save.SrvOnRunEnded();
                Check(File.ReadAllBytes(path).SequenceEqual(before), "Classic protected if clock missed");
                CheckRetry(ui, true, "victory retry untouched");
                Check(!Save.HasPendingSave, "no forced load on victory");
                UIManager.IsGameOver = true;
                CheckRetry(ui, true, "manual retry allowed");
                Check(Save.SaveToLoad == name && Save.PendingLoadReason == Save.EPendingLoadReason.MenuResume && File.ReadAllBytes(path).SequenceEqual(before), "manual retry resumes original slot without extra charge");
                UIManager.IsGameOver = false;
                Save.ClearPendingLoad();
                dead = false;
                Check(!rules.SrvGameOverIfAllPlayersDead() && fake == 0 && normal == 0, "survivors do not trigger rewind");
                Check(File.Exists(path) && Save.TryReadEntries(path, out var unchanged, out _, out _, true, false) && unchanged.bank.currentTotalScore == 1234, "survivor bank untouched");
                dead = true;
                Check(rules.SrvGameOverIfAllPlayersDead() && fake == 1 && normal == 0 && Save.PendingLoadReason == Save.EPendingLoadReason.LastChance && Save.SaveToLoad == name, "Classic LastChance");
                Check(Save.TryReadEntries(path, out var saved, out var endless, out var got, true, true) && saved.shop.visitCount == 4 && endless == null, "Classic checkpoint");
                Msg("Classic result=" + saved.bank.currentTotalScore + " expected=" + first);
                Check(saved.bank.currentTotalScore == first && Save.TryReadMetadata(name, out var meta) && meta.score == first, "first price, bank and metadata");
                Check(Save._pendingLastChanceCost == 0, "pending price cleared");
                CheckRetry(ui, true, "queued clock allowed");
                Check(Save.PendingLoadReason == Save.EPendingLoadReason.LastChance, "queued clock reason untouched");
                var paid = File.ReadAllBytes(path);
                Save.SrvOnRunEnded();
                Check(File.ReadAllBytes(path).SequenceEqual(paid), "stray run-end after charge ignored");
                Check(rules.SrvGameOverIfAllPlayersDead() && fake == 1 && normal == 0, "duplicate blocked");
                UIManager.IsGameOver = false;
                rules.SrvGameOver(GameOverType.NoPlayerCanPlay);
                Check(fake == 1 && normal == 0 && Save.TryReadEntries(path, out saved, out _, out _, true, false) && saved.bank.currentTotalScore == first, "no duplicate charge during pending load");
                Save.ClearPendingLoad();
                UIManager.IsGameOver = false;
                rules.SrvGameOver(GameOverType.NoPlayerCanPlay);
                Check(fake == 2 && normal == 0 && Save.PendingLoadReason == Save.EPendingLoadReason.LastChance, "second rewind via NoPlayerCanPlay");
                Save.ClearPendingLoad();
                UIManager.IsGameOver = false;
                Check(Save.TryReadEntries(path, out saved, out _, out _, true, false) && saved.bank.currentTotalScore == second && Save.TryReadMetadata(name, out meta) && meta.score == second, "repeated price recalculated on reduced checkpoint balance");
                Msg("Repeated result=" + saved.bank.currentTotalScore + " expected=" + second);
                Save.IsCustomSession = true;
                var previous = File.ReadAllBytes(path);
                Check(rules.SrvGameOverIfAllPlayersDead() && fake == 2 && normal == 1 && !Save.HasPendingSave && File.ReadAllBytes(path).SequenceEqual(previous), "Custom untouched");
                CheckRetry(ui, true, "Custom retry allowed");
                Check(!Save.HasPendingSave && File.ReadAllBytes(path).SequenceEqual(previous), "Custom slot and queue unchanged");
                Save.IsCustomSession = false;
                UIManager.IsGameOver = false;
                var current = new SaveData
                {
                    version = 22
                };
                current.bank.currentTotalScore = 2500;
                current.shop.visitCount = 17;
                current.furnitures.furnitures.Add(EGameRoomFurniture.OLD_CLOCK);
                data.furnitures.furnitures.Add(EGameRoomFurniture.OLD_CLOCK);
                Check(Save.WriteSaveToFile(name, path, data, current, new SaveMetadata(), collection), "write Endless");
                before = File.ReadAllBytes(path);
                Save.SrvOnRunEnded();
                Check(File.ReadAllBytes(path).SequenceEqual(before), "Endless checkpoint protected from rewind-to-first");
                Check(rules.SrvGameOverIfAllPlayersDead() && fake == 3 && normal == 1 && Save.PendingLoadReason == Save.EPendingLoadReason.LastChance, "Endless LastChance");
                Check(Save.TryReadEntries(path, out saved, out endless, out got, true, true) && saved.shop.visitCount == 4 && saved.furnitures.furnitures.Count == 1 && endless.shop.visitCount == 17 && endless.furnitures.furnitures.Count == 0 && saved.bank.currentTotalScore == 1234, "Endless current rank retained, legacy clock consumed, Classic save preserved");
                Msg("Endless result=" + endless.bank.currentTotalScore + " expected=" + afterEndless);
                Check(endless.bank.currentTotalScore == afterEndless && Save.TryReadMetadata(name, out meta) && meta.score == afterEndless, "Endless price and metadata");
                Save.ClearPendingLoad();
                UIManager.IsGameOver = false;
                Check(Save.WriteSaveToFile(name, path, null, null, new SaveMetadata(), collection), "write collection only");
                Check(rules.SrvGameOverIfAllPlayersDead() && fake == 4 && normal == 1 && !Save.HasPendingSave && !Save.HasRunEntry(path), "first-board restart");
                UIManager.IsGameOver = false;
                Check(Save._pendingLastChanceCost == 0, "no pending collection-only fee");
                UIManager.IsGameOver = true;
                CheckRetry(ui, true, "board 1 retry allowed");
                UIManager.IsGameOver = false;
                Check(!Save.HasPendingSave && Save.TryReadMetadata(name, out meta) && meta.savedAtUtcTicks > 0, "collection-only carryover ran");
                File.WriteAllText(path, "BadData");
                Check(rules.SrvGameOverIfAllPlayersDead() && fake == 4 && normal == 2 && !Save.HasPendingSave && File.ReadAllText(path) == "BadData", "invalid save untouched");
                Check(Save._pendingLastChanceCost == 0, "no fee leak after failed read");
                Save.SrvOnRunEnded();
                CheckRetry(ui, false, "unreadable slot cannot be overwritten by retry");
                Check(File.ReadAllText(path) == "BadData" && !Save.HasPendingSave, "corrupt file unchanged");
                UIManager.IsGameOver = false;
                Check(Save.WriteSaveToFile(name, path, null, null, new SaveMetadata(), null), "write metadata-only fixture");
                var noData = File.ReadAllBytes(path);
                Save.SrvOnRunEnded();
                Check(rules.SrvGameOverIfAllPlayersDead() && fake == 4 && normal == 3 && !Save.HasPendingSave && File.ReadAllBytes(path).SequenceEqual(noData), "empty archive protected");
                CheckRetry(ui, false, "metadata-only retry blocked");
                UIManager.IsGameOver = false;
                NetworkServer.active = false;
                UIManager.IsGameOver = false;
                Check(Save.WriteSaveToFile(name, path, data, current, new SaveMetadata(), collection), "fixture menu save");
                Save.QueueLoad(name, Save.EPendingLoadReason.MenuResume);
                File.WriteAllText(path + ".tmp", "Temp");
                Check(Save.DeleteSlot(name) && !File.Exists(path) && !File.Exists(path + ".tmp") && !Save.HasPendingSave, "menu deletion still removes save and temp and clears pending load");
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
    }
}
