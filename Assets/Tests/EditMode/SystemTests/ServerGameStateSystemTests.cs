using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Core;
using Unity.Entities;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Match flow of ServerGameStateSystem in a minimal world: only the match-state singleton, the
    // settings singleton and the ECB system. Time is driven with a fixed step through World.SetTime.
    public class ServerGameStateSystemTests
    {
        private const float FixedStep = 0.5f;
        private const int HumanNetworkId = 1;
        private const int OtherHumanNetworkId = 2;
        private const int BotNetworkId = ConnectionUtils.BotNetworkIdBase;

        private static MatchTimingSettings Timing => new MatchTimingSettings
        {
            WaitingForPlayersTime = 15.5f,
            NewRoundTime = 3.0f,
            RoundFinishedTime = 5.0f,
            RoundFightMessageDelay = 1.5f,
            MatchResultTime = 20.0f
        };

        private World _world;
        private Entity _matchEntity;
        private double _elapsedTime;

        [SetUp]
        public void SetUp()
        {
            _world = new World("ServerGameStateSystemTests");
            _elapsedTime = 0.0;

            _world.EntityManager.CreateSingleton(new ServerSettingsComponent
            {
                DefaultMatchConfig = MatchConfigComponent.Default,
                DefaultGameplayConfig = ServerGameplayConfigComponent.Default
            });

            // Systems created directly on a World are not placed in a group by themselves.
            var simulationGroup = _world.GetOrCreateSystemManaged<SimulationSystemGroup>();
            simulationGroup.AddSystemToUpdateList(_world.GetOrCreateSystemManaged<BeginSimulationEntityCommandBufferSystem>());
            simulationGroup.AddSystemToUpdateList(_world.GetOrCreateSystem<ServerGameStateSystem>());
        }

        [TearDown]
        public void TearDown()
        {
            _world?.Dispose();
        }

        private MatchStateComponent Match => _world.EntityManager.GetComponentData<MatchStateComponent>(_matchEntity);

        // A human that has not pressed ready, so the lobby timer runs its full length.
        private static PlayerInfoComponent Human(int networkId = HumanNetworkId, bool disconnected = false,
            int winsCount = 0)
        {
            return new PlayerInfoComponent
            {
                NetworkId = networkId, Disconnected = disconnected, WinsCount = winsCount
            };
        }

        private static PlayerInfoComponent Bot(int winsCount = 0)
        {
            return new PlayerInfoComponent { NetworkId = BotNetworkId, WinsCount = winsCount, Ready = true };
        }

        private static int Ticks(float seconds)
        {
            return (int)(seconds / FixedStep);
        }

        private void CreateMatch(MatchState state, params PlayerInfoComponent[] players)
        {
            CreateMatch(state, 1, players);
        }

        private void CreateMatch(MatchState state, int round, params PlayerInfoComponent[] players)
        {
            _matchEntity = _world.EntityManager.CreateEntity();
            _world.EntityManager.AddComponentData(_matchEntity, new MatchStateComponent
            {
                State = state,
                Round = round,
                TimeRemaining = state switch
                {
                    MatchState.RoundInProgress => 0f,
                    MatchState.RoundFinished => Timing.RoundFinishedTime,
                    MatchState.MatchFinished => Timing.MatchResultTime,
                    _ => Timing.WaitingForPlayersTime
                },
                TimingSettings = Timing
            });

            var playerInfo = _world.EntityManager.AddBuffer<PlayerInfoComponent>(_matchEntity);
            for (var i = 0; i < players.Length; i++)
                playerInfo.Add(players[i]);
        }

        private void AddPlayer(PlayerInfoComponent player)
        {
            _world.EntityManager.GetBuffer<PlayerInfoComponent>(_matchEntity).Add(player);
        }

        private void MarkDisconnected(int networkId)
        {
            var playerInfo = _world.EntityManager.GetBuffer<PlayerInfoComponent>(_matchEntity);
            playerInfo.GetPlayerInfo(networkId).Disconnected = true;
        }

        private int WinsCount(int networkId)
        {
            return _world.EntityManager.GetBuffer<PlayerInfoComponent>(_matchEntity).GetPlayerInfo(networkId).WinsCount;
        }

        private bool IsReady(int networkId)
        {
            return _world.EntityManager.GetBuffer<PlayerInfoComponent>(_matchEntity).GetPlayerInfo(networkId).Ready;
        }

        private void Tick(int count = 1)
        {
            for (var i = 0; i < count; i++)
            {
                _world.SetTime(new TimeData(_elapsedTime, FixedStep));
                _elapsedTime += FixedStep;
                _world.Update();
            }
        }

        [Test]
        public void WaitingForPlayers_WithoutHumans_StaysWaitingIndefinitely()
        {
            CreateMatch(MatchState.WaitingForPlayers);

            Tick(Ticks(60f));

            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State);
            Assert.AreEqual(Timing.WaitingForPlayersTime, Match.TimeRemaining, "The lobby timer must not run out.");
        }

        [Test]
        public void WaitingForPlayers_WithAHuman_StartsTheRoundWhenTheLobbyTimerRunsOut()
        {
            CreateMatch(MatchState.WaitingForPlayers, Human());

            Tick(Ticks(Timing.WaitingForPlayersTime) - 1);
            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State, "One tick before the lobby timer runs out.");

            Tick();

            Assert.AreEqual(MatchState.RoundInProgress, Match.State);
        }

        [Test]
        public void WaitingForPlayers_WithBotsOnly_StaysWaitingIndefinitely()
        {
            CreateMatch(MatchState.WaitingForPlayers, Bot(), Bot());

            Tick(Ticks(60f));

            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State);
            Assert.AreEqual(Timing.WaitingForPlayersTime, Match.TimeRemaining, "The lobby timer must not run out.");
        }

        [Test]
        public void RoundInProgress_LastHumanDisconnects_AbortsTheRoundAndWaitsForPlayers()
        {
            CreateMatch(MatchState.RoundInProgress, 4, Human(winsCount: 2), Bot(winsCount: 3));
            MarkDisconnected(HumanNetworkId);

            Tick();

            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State);
            Assert.AreEqual(1, Match.Round);
            Assert.AreEqual(0, WinsCount(HumanNetworkId));
            Assert.AreEqual(0, WinsCount(BotNetworkId));
        }

        [Test]
        public void RoundInProgress_WithAConnectedHuman_KeepsRunning()
        {
            CreateMatch(MatchState.RoundInProgress, 2, Human(), Bot());

            Tick(Ticks(60f));

            Assert.AreEqual(MatchState.RoundInProgress, Match.State);
            Assert.AreEqual(2, Match.Round);
        }

        [Test]
        public void AbortedRound_StartsANewMatchOnceAHumanIsBack()
        {
            CreateMatch(MatchState.RoundInProgress, 3, Human(winsCount: 2), Bot(winsCount: 2));
            MarkDisconnected(HumanNetworkId);
            Tick();
            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State);

            AddPlayer(Human(OtherHumanNetworkId));

            Tick(Ticks(Timing.WaitingForPlayersTime) - 1);
            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State);

            Tick();

            Assert.AreEqual(MatchState.RoundInProgress, Match.State);
            Assert.AreEqual(1, Match.Round, "The match restarts from round one.");
            Assert.IsTrue(IsReady(BotNetworkId), "Bots are ready for the new match.");
            Assert.IsFalse(IsReady(OtherHumanNetworkId));
        }

        [Test]
        public void WaitingForPlayers_LobbyTimerRunsOnceAHumanIsIn_AndIsResetWhenTheyLeave()
        {
            CreateMatch(MatchState.WaitingForPlayers);
            Tick(Ticks(60f));

            AddPlayer(Human());
            Tick(Ticks(10f));
            Assert.AreEqual(Timing.WaitingForPlayersTime - 10f, Match.TimeRemaining, "The lobby timer runs once a human is in.");

            MarkDisconnected(HumanNetworkId);
            Tick();

            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State);
            Assert.AreEqual(Timing.WaitingForPlayersTime, Match.TimeRemaining, "The lobby timer is reset for the next human.");
        }

        [Test]
        public void RoundFinished_WithoutHumans_ReturnsToWaitingForPlayersAndStaysThere()
        {
            CreateMatch(MatchState.RoundFinished, 2, Human(disconnected: true), Bot());

            Tick(Ticks(Timing.RoundFinishedTime));

            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State);
            Tick(Ticks(60f));
            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State);
        }

        [Test]
        public void MatchFinished_WithoutHumans_ReturnsToWaitingForPlayersAndStaysThere()
        {
            CreateMatch(MatchState.MatchFinished, 4, Human(disconnected: true, winsCount: 3), Bot());

            Tick(Ticks(Timing.MatchResultTime));

            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State);
            Assert.AreEqual(1, Match.Round);
            Assert.AreEqual(0, WinsCount(HumanNetworkId));
            Tick(Ticks(60f));
            Assert.AreEqual(MatchState.WaitingForPlayers, Match.State);
        }
    }
}
