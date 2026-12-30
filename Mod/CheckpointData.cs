using System;
using System.Collections.Generic;
using System.IO;
using Entities.Player;
using EnvironmentElements;
using GameDevWare.Serialization;
using Invykr.Photo;
using User;
using _000_Game.Boards;
using _200_Dev.BoardGameLogic;
using _200_Dev.Database.HouseRule;
using _200_Dev.Database.NodeEvent;
using _200_Dev.EndGame;
using _200_Dev.Entities;
using _200_Dev.EnvironmentElements.Doors;
using _200_Dev.EnvironmentElements.Furnitures;
using _200_Dev.Expedition;
using _200_Dev.GlobalSystems;
using _200_Dev.Utility;
using Category = DangerCategory.EDangerCategoryType;
using PlayerList = Il2CppSystem.Collections.Generic.List<Entities.Player.PlayerEntity>;
using RuleList = Il2CppSystem.Collections.Generic.List<_200_Dev.Database.HouseRule.HouseRule>;
using RunBuffer = Il2CppSystem.IO.MemoryStream;
using Section = BoardCellDistribution.EBoardSectionType;

namespace Invokyr.Mods
{
    internal sealed class Checkpoint
    {
        public BoardProgress Board;
        public TeamState Team;
        public bool Endless;
        public float Multiplier;
        public string[] Rules;

        internal static Checkpoint Capture()
        {
            var active = HouseRuleManager.Instance.GetAllActiveHouseRules();
            var ids = new string[active.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = active[i].Id;
            return new Checkpoint
            {
                Board = BoardProgress.Capture(),
                Team = TeamState.Capture(),
                Endless = ZoneManager.Instance.GameModeType == ZoneManager.EGameModeType.Endless,
                Multiplier = RoundEndManager.Instance.CurrentScoreMultiplier,
                Rules = ids
            };
        }

        internal bool Valid()
        {
            if (Board?.Valid() != true || Team?.Valid() != true ||
                !float.IsFinite(Multiplier) || Multiplier < 0 || Rules == null || Rules.Length > 128)
                return false;
            foreach (var id in Rules)
                if (string.IsNullOrWhiteSpace(id) || id.Length > 256) return false;
            return true;
        }

        internal RuleList ResolveRules()
        {
            var resolved = new RuleList();
            foreach (var id in Rules)
            {
                var rule = HouseRuleManager.Instance.GetHouseRuleById(id);
                if (!rule || resolved.Contains(rule)) throw new InvalidDataException("Invalid house rule.");
                resolved.Add(rule);
            }
            return resolved;
        }
    }

    // At this boundary the shared pawn has landed and the roll has already been spent.
    // Network IDs belong to the current lobby and never go into the checkpoint.
    internal sealed class BoardProgress
    {
        public string BoardName;
        public int Node, Cell, Turn;
        public int RollerCharacter = -1;
        public byte Area;
        public bool HasDrawn, AfterExpedition;
        public float DifficultyBonus;
        public int[] Sections;
        public bool[] Opened = new bool[(int)Section.End + 1];
        public int[] Usage = new int[(int)Category.None];

        public int FirstEvent, RuleCrossover;
        public List<int> Seen = new(), Triggered = new(), Twins = new(), Crossovers = new();
        public bool ResumeStarted;
        public float ResumeChance;

        internal static BoardProgress Capture()
        {
            var manager = BoardGameManager.Instance;
            var rules = manager.BoardGameRulesEngine;
            if (manager.BoardGameState != EBoardGameState.Playable || rules.PawnInfos.Count != 1)
                throw new InvalidOperationException("No shared pawn on a playable board.");

            var pawn = rules.PawnInfos[0];
            var roller = rules._lastPlayerHavingPlayed?.playerEntity;
            var data = GameEventManager.Instance.BoardConfigurationData;
            var expedition = ExpeditionManager.Instance;
            var result = new BoardProgress
            {
                BoardName = GameEventManager.Instance.BoardConfigurationName,
                Area = pawn.BoardAreaIndex,
                Node = pawn.TargetNodeIndex,
                Cell = pawn.CellId,
                Turn = rules.TurnNumber,
                RollerCharacter = roller ? (int)roller.PlayerCharacter : -1,
                HasDrawn = data.FirstPawnMoveDone,
                AfterExpedition = data._lastPickedEventWasExpedition,
                DifficultyBonus = data.ZoneDifficultyBonus,
                Sections = new int[data.BoardSectionsInitialized ? data.cellEffects.Count : 0],
                FirstEvent = expedition._roundFirstEventIndex,
                RuleCrossover = expedition._ruleCrossoverEventId,
                ResumeStarted = expedition.HasInit,
                // A temporary event override expires with that event.
                ResumeChance = expedition._resumeOverridden ? expedition.previousCumulativeResumeProbability
                    : expedition.currentCumulativeResumeProbability
            };

            // The game randomizes the section boundaries once per board.
            for (int i = 0; i < result.Sections.Length; i++)
                result.Sections[i] = (int)data._cellsBySection[i];
            for (int i = 0; i < result.Opened.Length; i++)
                data._sectionTypeInitialized.TryGetValue((Section)i, out result.Opened[i]);
            for (int i = 0; i < result.Usage.Length; i++)
                data._dangerCategoryTypeUsageCount.TryGetValue((Category)i, out result.Usage[i]);

            foreach (var e in ExpeditionManager._runWideSeenEvents)
                if (e) result.Seen.Add(e.GameEventId);
            foreach (var id in expedition._triggeredGameEventIndices) result.Triggered.Add(id);
            foreach (var id in expedition._twinMonstersEventIndices) result.Twins.Add(id);
            foreach (var id in expedition._crossoverEventIds) result.Crossovers.Add(id);
            return result;
        }

        internal bool Valid()
        {
            if (string.IsNullOrWhiteSpace(BoardName) || BoardName.Length > 256 || Area != 0 ||
                Node < 1 || Cell < 0 || Turn < 1 || Turn == int.MaxValue ||
                !float.IsFinite(DifficultyBonus) || ResumeChance is not (>= 0f and <= 1f) ||
                Opened?.Length != (int)Section.End + 1 || Usage?.Length != (int)Category.None ||
                Sections == null || Sections.Length > 1024 ||
                Seen is not { Count: <= 1024 } || Triggered is not { Count: <= 1024 } ||
                Twins is not { Count: <= 1024 } || Crossovers is not { Count: <= 1024 }) return false;
            foreach (int section in Sections) if ((uint)section >= Opened.Length) return false;
            foreach (int n in Usage) if (n < 0 || n == int.MaxValue) return false;
            return true;
        }

        // Check the live board again at each stage. The host can wait before opening it.
        internal BoardConfiguration CheckBoard()
        {
            var config = GameEventManager.Instance.BoardConfigurationData;
            var board = BoardGameManager.Instance.Board;
            if (!config || config.name != BoardName || Cell >= config.cellEffects.Count ||
                Node >= board.GetPath(Area).nodes.Count || board.GetBoardCellByNode(Area, Node)?.cellId != Cell ||
                Sections.Length != 0 && Sections.Length != config.cellEffects.Count)
                throw new InvalidDataException("This board no longer contains the saved square.");
            return config;
        }

        // Onboarding registered the new host as the shared agent. Keep that live binding.
        internal void Restore()
        {
            var manager = BoardGameManager.Instance;
            var rules = manager.BoardGameRulesEngine;
            var expedition = ExpeditionManager.Instance;
            if (!Valid() || manager.BoardGameState != EBoardGameState.Playable || !expedition ||
                GameEventManager.Instance.BoardConfigurationName != BoardName ||
                GameEventManager.Instance._appliedBoardConfigurationName != BoardName ||
                rules.PawnInfos.Count != 1 || manager.PawnManager._srvAwaitingPawnMove)
                throw new InvalidOperationException("The saved square does not match the live board.");

            var data = CheckBoard();
            var pawn = rules.PawnInfos[0];
            var agent = rules.SrvCurrentTurnPlayer?.playerEntity?.PlayerTurnBasedAgent;
            if (!agent || agent.AgentId != pawn.AgentId || rules.CurrentTurnAgentId != pawn.AgentId)
                throw new InvalidOperationException("The shared pawn has no live turn owner.");

            data.FirstPawnMoveDone = HasDrawn;
            data._lastPickedEventWasExpedition = AfterExpedition;
            data._zoneDifficultyBonus = DifficultyBonus;
            data._cellsBySection.Clear();
            for (int i = 0; i < Sections.Length; i++) data._cellsBySection[i] = (Section)Sections[i];
            data.BoardSectionsInitialized = Sections.Length > 0;
            for (int i = 0; i < Opened.Length; i++) data._sectionTypeInitialized[(Section)i] = Opened[i];
            for (int i = 0; i < Usage.Length; i++) data._dangerCategoryTypeUsageCount[(Category)i] = Usage[i];

            expedition.SrvResetRunWideSeenEvents();
            foreach (int id in Seen) expedition.SrvAddRunWideSeenEvent(GameEventDatabase.GetByGameEventId(id));
            expedition._triggeredGameEventIndices.Clear();
            foreach (int id in Triggered) expedition._triggeredGameEventIndices.Add(id);
            expedition._twinMonstersEventIndices.Clear();
            foreach (int id in Twins) expedition._twinMonstersEventIndices.Add(id);
            expedition._crossoverEventIds.Clear();
            foreach (int id in Crossovers) expedition._crossoverEventIds.Add(id);
            expedition._roundFirstEventIndex = FirstEvent;
            expedition._ruleCrossoverEventId = RuleCrossover;
            expedition.HasInit = ResumeStarted;
            expedition.currentCumulativeResumeProbability = ResumeChance;

            // Some events target the last roller, who need not own the shared pawn.
            var roller = rules.SrvCurrentTurnPlayer;
            if (RollerCharacter >= 0 && UserInstancesManager.Instance)
            {
                foreach (var user in UserInstancesManager.Instance.All())
                {
                    if (!user || !user.playerEntity || (int)user.playerEntity.PlayerCharacter != RollerCharacter) continue;
                    roller = user;
                    break;
                }
            }
            rules.LastPlayerHavingPlayed = roller;

            // The normal movement helper would run modifiers and draw a second event.
            // Set the replicated state directly and use a single-point move for guest visuals.
            rules.Network_turnNumber = Turn;
            manager.SrvNotifyDiceThrown();
            agent.Network_actionsLeft = 0;
            agent.OnOwnTurnEnd(Turn);
            pawn.BoardAreaIndex = Area;
            pawn.TargetNodeIndex = Node;
            pawn.CellId = Cell;
            rules.OccupiedBoardCellIds.Clear();
            rules.OccupiedBoardCellIds.Add(Cell);
            rules.PawnInfos[0] = pawn;
            DoorManager.Instance.SrvCloseStartDoors();
            // Clients exclude the starting node. Starting one earlier gives them just the saved square.
            manager.PawnManager.RpcInitiatePawnMove(pawn.AgentId, Node - 1, Node, Area, Node);
        }
    }

    internal sealed class TeamState
    {
        private const int MaxPayload = 1024 * 1024;
        public byte[] Payload;
        public int RoundScore;
        public int KillScore;
        public int DiceScore;
        public int PaidSkeletonKills;
        public int ClockPrice;
        public uint PendingFigurines;
        public Dictionary<int, int> Health = new();

        private static PlayerList GetPlayers()
        {
            var players = new PlayerList();
            EntityManager.GetAllPlayersNoAlloc(players);
            return players;
        }

        internal static TeamState Capture()
        {
            if (!Save.TryCaptureSaveData(out var data) || data?.bank == null || data.shop == null)
                throw new InvalidOperationException("Run capture unavailable.");

            // Shop capture can append the board still in play. Keep only the actual altar ledger.
            int completed = ZoneManager.Instance.SrvCompletedBoards.Count;
            var anchors = data.shop.completedBoardsAnchorIndexes;
            var boards = data.shop.completedBoardsConfigurations;
            if (anchors.Count != boards.Count || anchors.Count < completed || anchors.Count > completed + 1)
                throw new InvalidDataException("Unexpected completed board ledger.");
            if (anchors.Count > completed)
            {
                anchors.RemoveAt(completed);
                boards.RemoveAt(completed);
            }

            // A shop save cashes out the round. Keep these amounts pending until settlement.
            var bank = Bank.instance;
            data.bank.currentTotalScore = bank.GetCurrentTotalScore();
            var team = new TeamState
            {
                Payload = Pack(data),
                RoundScore = bank.currentScore,
                KillScore = bank.GetMonsterKillScore(),
                DiceScore = bank._diceScore,
                PaidSkeletonKills = bank._paidSkeletonKills,
                PendingFigurines = ZoneManager.Instance._monsterCollectionProgress.Pending,
                ClockPrice = Save._pendingLastChanceCost
            };
            foreach (var player in GetPlayers())
            {
                int character = (int)player.PlayerCharacter;
                if (character >= 0) team.Health[character] = Math.Max(0, player.CurrentHealthSync);
            }
            return team;
        }

        // Use the game's serializer in memory. Never open a slot for writing.
        internal static byte[] Pack(SaveData data)
        {
            var stream = new RunBuffer();
            try
            {
                MsgPack.Serialize(data, stream, SerializationOptions.SuppressTypeInformation);
                if (stream.Length is <= 0 or > MaxPayload)
                    throw new InvalidDataException("Unexpected run snapshot size.");
                return stream.ToArray().AsSpan().ToArray();
            }
            finally { stream.Close(); }
        }

        internal bool Valid()
        {
            if (Payload == null || Payload.Length is <= 0 or > MaxPayload || Health == null ||
                Health.Count > 64 || RoundScore < 0 || KillScore < 0 || DiceScore < 0 ||
                PaidSkeletonKills < 0 || ClockPrice < 0)
                return false;
            foreach (var pair in Health)
                if (pair.Key < 0 || pair.Value < 0) return false;
            return true;
        }

        internal SaveData Unpack()
        {
            if (!Valid()) throw new InvalidDataException("Invalid team checkpoint.");
            var data = MsgPack.Deserialize<SaveData>(Payload, 0, Payload.Length, SerializationOptions.SuppressTypeInformation);
            if (data == null || data.version <= 0 || data.bank == null || data.bank.currentTotalScore < 0 ||
                data.shop == null || data.shop.visitCount < 0 || data.upgrades == null || data.furnitures == null ||
                data.playerInventories == null || data.gameRoomTools == null ||
                !float.IsFinite(data.playTimeSeconds) || data.playTimeSeconds < 0)
                throw new InvalidDataException("Incomplete run snapshot.");
            return data;
        }

        // Fresh host only. Leave the shop entrance and slot ownership to the session manager.
        internal static void ApplyBase(SaveData data, CollectionSaveData collection)
        {
            var zone = ZoneManager.Instance;
            var events = GameEventManager.Instance;
            var doors = DoorManager.Instance;
            var items = ItemManager.Instance;
            if (!zone || !events || !doors || !items || !Items.ItemDropManager.instance ||
                !Bank.instance || !EntityManager.Instance ||
                !CharacterUpgradesManager.Instance || !GameRoomFurnituresManager.Instance)
                throw new InvalidOperationException("The game room is not ready for event recovery.");

            zone.SrvApplySave(data.shop);
            zone.SrvApplyCollection(collection);
            // The shop loader normally subtracts one visit in anticipation of entering the shop.
            zone.ShopVisitCount = data.shop.visitCount;
            doors.SrvApplyKeyDoorsSave(data.unlockedKeyDoors);
            Bank.instance.SrvApplySave(data.bank);
            GameTimeManager.Instance?.SetGameTime(data.playTimeSeconds);
            events.Leaderboard?.SrvApplySave(data.leaderboard);

            CharacterUpgradesManager.Instance.SrvApplySave(data.upgrades);
            EntityManager.Instance.RestoreSaveCloth(data.playerColors);
            GameRoomSkinManager.Instance?.SrvApplySave(data.gameRoomSkinIndex);
            GameRoomFurnituresManager.Instance.SrvApplySave(data.furnitures);
        }

        internal static void RestoreLoot(SaveData data)
        {
            var layout = new ShelfItemLayout(GameEventManager.Instance.GameRoomShelves);
            EntityManager.SrvClearLivePlayerInventories();
            int overflow = 0;
            ItemManager.Instance.SrvRestoreSavedTools(data, layout, ref overflow);
            PhotoPrintTool.SrvApplySave(data.photos, layout, ref overflow);
            DangerToolStorage.Instance?.SrvRefreshStorage();
        }

        // Once the board starts, restore the round counters.
        internal void Restore()
        {
            // Onboarding starts a new collection board. Replay encounters so a wipe can still discard them.
            for (int i = 0; i < MonsterCollectionProgress.Count; i++)
                if ((PendingFigurines & (1u << i)) != 0)
                    ZoneManager.Instance.SrvRecordMonsterFigurineEncounter((MonsterCollectionId)i);

            var bank = Bank.instance;
            bank.NetworkcurrentScore = RoundScore;
            bank.Network_monsterKillScore = KillScore;
            bank.Network_diceScore = DiceScore;
            bank._paidSkeletonKills = PaidSkeletonKills;

            foreach (var player in GetPlayers())
            {
                // Match character-based upgrades even if the party joins in a different order.
                // A fresh run has no corpse to revive. Re-enter at 1 HP for a fallen character.
                if (player.MaxHealthSync > 0 && player.CurrentHealthSync > 0 &&
                    Health.TryGetValue((int)player.PlayerCharacter, out int hp))
                    player.SrvSetCurrentHealth(Math.Clamp(hp, 1, player.MaxHealthSync));
            }
        }
    }
}
