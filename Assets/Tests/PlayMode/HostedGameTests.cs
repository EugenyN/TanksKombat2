using System.Collections;
using NUnit.Framework;
using TanksKombat2.Client;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Netcode;
using Unity.Scripting.LifecycleManagement;
using Unity.Transforms;
using UnityEngine.TestTools;

namespace TanksKombat2.Tests.PlayMode
{
    // PlayMode network tests on a game hosted by this process, as it really runs: entering Play Mode runs
    // GameBootstrap, which creates the worlds and starts the server. The tests are one journey through a
    // match and build on each other, so the fixture runs in order: the game boots and builds its level,
    // the host player joins, remote players join through NetCode thin client worlds (real clients on the
    // loopback connection), a player joining after another left is registered as a new player (Order 5,
    // the NetworkId-reuse regression: it needs a match nobody has left yet, so it runs before the kick
    // test, and its guard ignores it when a rerun in one session already has a leaver), one of the
    // players is kicked and the server announces it, the ready-up starts the round, a remote player's
    // input moves its tank and shoots a bullet on the server, kicking a player once the round runs
    // leaves its tank and is announced, and a player who joins once the round runs is refused. The
    // last test ends the journey by shutting the server world down, as quitting the game does: it
    // drops every connected player, and the worlds it kills are the fixture's own.
    //
    // A thin client discards the snapshots it is sent, by NetCode's design, so it has no ghost state. What
    // the running tests check about a remote player is what the server does with it and what it is told
    // by RPC; what the remote player's own world shows needs a full client world.
    [NoAutoStaticsCleanup]
    public class HostedGameTests
    {
        private const float RoundTimeout = 45f;

        // The two remote players that join in the lobby; both stay in the game until the fixture ends.
        private static NetcodeWorld _remotePlayer;
        private static NetcodeWorld _newcomer;

        // A player that joins the lobby after the kick test and stays in the game into the round: the
        // mid-round kick test's victim. Joining once the round runs is refused, so it must get in
        // while the lobby is open; the lobby kick test is where that window still exists.
        private static NetcodeWorld _thirdPlayer;

        [OneTimeTearDown]
        public void TearDown()
        {
            _newcomer?.Dispose();
            _remotePlayer?.Dispose();
            _thirdPlayer?.Dispose();
            _newcomer = null;
            _remotePlayer = null;
            _thirdPlayer = null;
        }

        [UnityTest, Order(1)]
        public IEnumerator Bootstrap_OnPlayModeEntry_CreatesTheWorldsAndStartsTheServer()
        {
            PlayModeGame.RequireHosting();

            // One frame, so the worlds run their first update.
            yield return null;

            var server = PlayModeGame.Server;
            Assert.IsTrue(server != null && server.IsCreated, "The bootstrap creates the server world.");
            Assert.IsTrue(server.Listening(), "The server listens for clients.");

            var localPlayer = PlayModeGame.LocalPlayer;
            Assert.IsTrue(localPlayer != null && localPlayer.IsCreated, "A world plays for the local player.");
            Assert.AreEqual(server.IsHost(), localPlayer == server,
                "In single-world host mode the host world plays for the local player, otherwise a client world does.");
        }

        [UnityTest, Order(2)]
        public IEnumerator GameScene_Loaded_StreamsTheSubSceneAndTheServerBuildsTheLevel()
        {
            yield return PlayModeGame.EnterGameScene();

            var server = PlayModeGame.Server;
            Assert.IsTrue(PlayModeGame.HasSingleton<ServerSettingsComponent>(server), "The sub-scene streamed into the server world.");
            Assert.IsTrue(PlayModeGame.HasSingleton<LevelDataComponent>(server), "The server built the level.");

            var level = PlayModeGame.GetSingleton<LevelDataComponent>(server);
            var walls = 0;
            foreach (var tile in level.Data.Value.Cells.ToArray())
            {
                if (tile.IsWall())
                    walls++;
            }
            Assert.Greater(walls, 0, "The level has walls.");
        }

        [UnityTest, Order(3)]
        public IEnumerator HostPlayer_IsRegisteredAsTheHostOnceTheSubSceneHasStreamedIn()
        {
            yield return PlayModeGame.EnterGameScene();

            var server = PlayModeGame.Server;
            var localPlayer = PlayModeGame.LocalPlayer;
            var connection = PlayModeGame.LocalConnectionOf(localPlayer);
            var playerName = GameSettings.Instance.PlayerName;

            Assert.IsTrue(localPlayer.EntityManager.HasComponent<NetworkStreamInGame>(connection), "The local player is in the game.");
            Assert.AreEqual(playerName,
                localPlayer.EntityManager.GetComponentData<JoinedPlayerComponent>(connection).PlayerName.ToString());

            // The host marker lives where the server sees the player: on the host world's own
            // connection in single-world mode, on the server-side connection entity in binary-worlds
            // mode (the client world does not copy the tag there).
            var serverConnection = PlayModeGame.ServerConnectionOf(PlayModeGame.NetworkIdOf(localPlayer));
            Assert.IsTrue(serverConnection != Entity.Null && server.EntityManager.HasComponent<HostPlayerTag>(serverConnection),
                "This process hosts the game.");

            var playerInfo = PlayModeGame.PlayerInfoOf(PlayModeGame.NetworkIdOf(localPlayer));
            Assert.AreEqual(playerName, playerInfo.PlayerName.ToString());
            Assert.IsTrue(playerInfo.IsHost);
            Assert.IsFalse(playerInfo.Disconnected);
            Assert.IsFalse(playerInfo.Ready);
            Assert.AreEqual(MatchState.WaitingForPlayers, PlayModeGame.MatchStateOf(server));
        }

        [UnityTest, Order(4)]
        public IEnumerator RemotePlayers_JoiningWhileTheMatchWaitsForPlayers_AreRegisteredAndReceiveTheLevel()
        {
            yield return PlayModeGame.EnterGameScene();

            var server = PlayModeGame.Server;
            RequireLobby(server);

            // The first keeps the RPCs it receives, to look at what the server tells the others.
            _remotePlayer = PlayModeGame.CreateObserver("TestRemotePlayer");
            _newcomer = PlayModeGame.CreateRemotePlayer("TestNewcomer");

            yield return PlayModeGame.WaitInLobby(
                () => PlayModeGame.IsRegistered(_remotePlayer) && PlayModeGame.IsRegistered(_newcomer),
                "both remote players to join");
            yield return PlayModeGame.WaitInLobby(
                () => PlayModeGame.HasSingleton<LevelDataComponent>(_remotePlayer) &&
                      PlayModeGame.HasSingleton<LevelDataComponent>(_newcomer),
                "the level to arrive on the remote players' side");

            // The clients rebuilt the server's level from its RPC, tile for tile.
            var serverLevel = PlayModeGame.GetSingleton<LevelDataComponent>(server);
            foreach (var remote in new[] { _remotePlayer, _newcomer })
            {
                var remoteLevel = PlayModeGame.GetSingleton<LevelDataComponent>(remote);
                Assert.AreEqual(serverLevel.Size, remoteLevel.Size);
                Assert.AreEqual(serverLevel.Data.Value.Cells.ToArray(), remoteLevel.Data.Value.Cells.ToArray());
                Assert.AreEqual(PlayModeGame.GetSingleton<MatchConfigComponent>(server),
                    PlayModeGame.GetSingleton<MatchConfigComponent>(remote));
            }

            // The players already in the game are told about a join.
            var newcomerId = PlayModeGame.NetworkIdOf(_newcomer);
            yield return PlayModeGame.WaitInLobby(
                () => PlayModeGame.TryGetRpc<PlayerJoinedRpc>(_remotePlayer, rpc => rpc.NetworkId == newcomerId, out _),
                "the join announcement to reach the first remote player");

            var newcomerInfo = PlayModeGame.PlayerInfoOf(newcomerId);
            Assert.IsTrue(PlayModeGame.TryGetRpc<PlayerJoinedRpc>(_remotePlayer, rpc => rpc.NetworkId == newcomerId, out var joined));
            Assert.AreEqual(newcomerInfo.PlayerName.ToString(), joined.PlayerName.ToString());
            Assert.AreEqual(newcomerInfo.ColorIndex, joined.ColorIndex);

            // A remote player readies itself once the level has arrived.
            var remotePlayerId = PlayModeGame.NetworkIdOf(_remotePlayer);
            yield return PlayModeGame.WaitInLobby(
                () => PlayModeGame.PlayerInfoOf(newcomerId).Ready && PlayModeGame.PlayerInfoOf(remotePlayerId).Ready,
                "the remote players to ready up");
        }

        // Regression guard for the NetworkId-reuse bug that PlayerRegistrationSystem now fixes:
        // NetCode hands the leaver's NetworkId to the next connection, and the stale Disconnected
        // entry under it used to be taken for the new player's — the newcomer stayed invisible to
        // the player list. It needs a match nobody has left yet, so it runs before the kick test;
        // the guard inside ignores it when a rerun in one session already has a leaver.
        [UnityTest, Order(5)]
        public IEnumerator Player_JoiningAfterAnotherLeft_IsRegisteredAsANewPlayer()
        {
            PlayModeGame.RequireHosting();
            yield return PlayModeGame.LoadGameScene();
            yield return PlayModeGame.WaitUntil(() => PlayModeGame.IsRegistered(PlayModeGame.LocalPlayer), "the local player to join");

            var server = PlayModeGame.Server;
            RequireLobby(server);
            if (PlayModeGame.HasLeftPlayer(server))
                Assert.Ignore("A player left this match earlier in this session; the test needs a fresh one.");

            NetcodeWorld first = PlayModeGame.CreateRemotePlayer("TestFirstPlayer");
            NetcodeWorld second = null;
            try
            {
                yield return PlayModeGame.WaitInLobby(() => PlayModeGame.IsRegistered(first), "the first player to join");
                var firstId = PlayModeGame.NetworkIdOf(first);

                yield return PlayModeGame.Leave(first);
                first = null;

                second = PlayModeGame.CreateRemotePlayer("TestSecondPlayer");
                yield return PlayModeGame.WaitInLobby(() => PlayModeGame.NetworkIdOf(second) != 0, "the second player to connect", 5f);
                var secondId = PlayModeGame.NetworkIdOf(second);
                Assert.AreEqual(firstId, secondId, "NetCode hands the leaver's NetworkId to the next connection.");

                yield return PlayModeGame.WaitInLobby(
                    () => PlayModeGame.IsRegistered(second),
                    "the second player to be registered as a player of its own: the entry under its NetworkId is the leaver's", 5f);
            }
            finally
            {
                // A world that got in the game leaves through the kick path (Leave waits for the
                // server to mark it); a plain Dispose would go unnoticed by the server. A world
                // that never got in, e.g. after a failure, has nothing to announce and is dropped.
                if (second != null && PlayModeGame.IsRegistered(second))
                    PlayModeGame.Kick(PlayModeGame.NetworkIdOf(second));
                second?.Dispose();
                first?.Dispose();
            }
        }

        [UnityTest, Order(6)]
        public IEnumerator Server_KickingAPlayer_MarksItDisconnectedAndAnnouncesItToTheOthers()
        {
            yield return PlayModeGame.EnterGameScene();

            var server = PlayModeGame.Server;
            RequireLobby(server);
            RequireRemotePlayers();

            var leaverId = PlayModeGame.NetworkIdOf(_newcomer);
            var leaverName = PlayModeGame.PlayerInfoOf(leaverId).PlayerName.ToString();

            // The server kicks the player: NetCode raises the Disconnected connection event on the
            // server itself for a manually disconnected connection, which is what PlayerDisconnectSystem
            // reacts to. A client-side leave request does not turn into a server connection event in
            // this harness (see the join-after-leave test above), so the kicked player's world just
            // sits there disconnected until the test throws it away.
            PlayModeGame.Kick(leaverId);

            yield return PlayModeGame.WaitInLobby(() => PlayModeGame.PlayerInfoOf(leaverId).Disconnected,
                "the server to mark the kicked player as disconnected");

            yield return PlayModeGame.WaitInLobby(
                () => PlayModeGame.TryGetRpc<PlayerDisconnectedRpc>(_remotePlayer, rpc => rpc.NetworkId == leaverId, out _),
                "the leave announcement to reach the remote player");
            Assert.IsTrue(PlayModeGame.TryGetRpc<PlayerDisconnectedRpc>(_remotePlayer, rpc => rpc.NetworkId == leaverId, out var left));
            Assert.AreEqual(leaverName, left.PlayerName.ToString());

            // The kicked player saw the boot: its own connection is gone.
            yield return PlayModeGame.WaitInLobby(() => PlayModeGame.LocalConnectionOf(_newcomer) == Entity.Null,
                "the kicked player's world to drop its connection");

            _newcomer.Dispose();
            _newcomer = null;

            // While the lobby is still open, one more player gets in: the mid-round kick test needs a
            // victim that joined while joining was still allowed, and this is the last such window.
            _thirdPlayer = PlayModeGame.CreateRemotePlayer("TestThirdPlayer");
            yield return PlayModeGame.WaitInLobby(() => PlayModeGame.IsRegistered(_thirdPlayer),
                "the third player to join");
        }

        [UnityTest, Order(7)]
        public IEnumerator PlayersReady_StartsTheRound_AndTheServerSpawnsATankForEveryPlayer()
        {
            yield return PlayModeGame.EnterGameScene();

            var server = PlayModeGame.Server;
            RequireLobby(server);
            RequireRemotePlayer();

            var localId = PlayModeGame.NetworkIdOf(PlayModeGame.LocalPlayer);
            var remoteId = PlayModeGame.NetworkIdOf(_remotePlayer);

            // The remote players readied themselves when their level arrived; the local player readies now.
            PlayModeGame.SendReady(PlayModeGame.LocalPlayer);
            yield return PlayModeGame.WaitUntil(() => PlayModeGame.MatchStateOf(server) == MatchState.RoundInProgress, "the round to start");

            yield return PlayModeGame.WaitUntil(
                () => PlayModeGame.TankOf(server, localId) != Entity.Null && PlayModeGame.TankOf(server, remoteId) != Entity.Null,
                "tanks to spawn for both players");

            var localTank = PlayModeGame.TankOf(server, localId);
            var remoteTank = PlayModeGame.TankOf(server, remoteId);
            var lives = PlayModeGame.GetSingleton<MatchConfigComponent>(server).GameModeConfig.Lives;
            Assert.AreEqual(lives, server.EntityManager.GetComponentData<TankStateComponent>(localTank).Lives);
            Assert.AreEqual(lives, server.EntityManager.GetComponentData<TankStateComponent>(remoteTank).Lives);

            // The tanks start apart.
            var localSpawn = server.EntityManager.GetComponentData<LocalTransform>(localTank).Position;
            var remoteSpawn = server.EntityManager.GetComponentData<LocalTransform>(remoteTank).Position;
            Assert.AreNotEqual(LevelHelper.WorldToGrid(localSpawn), LevelHelper.WorldToGrid(remoteSpawn));
        }

        // The input path of a remote player: the thin client holds its move key towards a free neighbour
        // cell, the command reaches the server and the server's tank moves, its TankPlayerInput carrying
        // the pressed direction. A thin client discards the snapshots it is sent, so there is nothing to
        // check in the player's own world: what a full client world shows needs its own test.
        [UnityTest, Order(8)]
        public IEnumerator RemotePlayer_Input_MovesItsTankOnTheServer()
        {
            yield return PlayModeGame.EnterGameScene();

            var server = PlayModeGame.Server;
            RequireRemotePlayer();
            yield return PlayModeGame.WaitUntil(() => PlayModeGame.MatchStateOf(server) == MatchState.RoundInProgress, "the round to start", RoundTimeout);

            var remoteId = PlayModeGame.NetworkIdOf(_remotePlayer);
            var serverTank = PlayModeGame.TankOf(server, remoteId);
            var remoteSpawn = server.EntityManager.GetComponentData<LocalTransform>(serverTank).Position;
            var input = PlayModeGame.TakeControl(_remotePlayer);
            Assert.IsTrue(input != Entity.Null, "The remote player has an input entity.");

            var direction = FreeDirectionFrom(server, remoteSpawn);
            // Commands the thin client's random input system sent before the test took control may
            // still be in flight in the server's command buffer. The wait ignores them: it succeeds
            // only once the server applies the direction the test presses.
            yield return PlayModeGame.WaitUntil(
                () => LeftSpawnCell(server.EntityManager, serverTank, remoteSpawn) &&
                      server.EntityManager.GetComponentData<TankPlayerInput>(serverTank).GetDirection() == direction,
                "the remote player's pressed direction to move its tank on the server", 30f,
                () => PlayModeGame.PressMove(_remotePlayer, input, direction));

            // The movement came from the remote player's command, not from anything else: the server's
            // tank keeps the pressed direction in its input.
            var appliedInput = server.EntityManager.GetComponentData<TankPlayerInput>(serverTank);
            Assert.AreEqual(direction, appliedInput.GetDirection(),
                "The server's tank input carries the direction the remote player pressed.");
        }

        // The shoot command path: the remote player presses Fire, the server's tank spends a bullet
        // and spawns a bullet ghost owned by the player. The shot lands while the round runs, so the
        // bullet may fly on; what the bullet hits is the BulletHitSystemTests' business, not a network
        // round trip's.
        [UnityTest, Order(9)]
        public IEnumerator RemotePlayer_Input_ShootsOnTheServer()
        {
            yield return PlayModeGame.EnterGameScene();

            var server = PlayModeGame.Server;
            RequireRemotePlayer();
            yield return PlayModeGame.WaitUntil(() => PlayModeGame.MatchStateOf(server) == MatchState.RoundInProgress, "the round to start", RoundTimeout);

            var remoteId = PlayModeGame.NetworkIdOf(_remotePlayer);
            var serverTank = PlayModeGame.TankOf(server, remoteId);
            var bulletsBefore = server.EntityManager.GetComponentData<TankStateComponent>(serverTank).Bullets;
            Assert.Greater(bulletsBefore, 0, "The remote player's tank has ammo.");

            var input = PlayModeGame.TakeControl(_remotePlayer);
            Assert.IsTrue(input != Entity.Null, "The remote player has an input entity.");

            yield return PlayModeGame.WaitUntil(
                () => server.EntityManager.GetComponentData<TankStateComponent>(serverTank).Bullets == bulletsBefore - 1,
                "the server to spend a bullet of the remote player's tank", 10f,
                () => PlayModeGame.PressShoot(_remotePlayer, input));

            yield return PlayModeGame.WaitUntil(
                () => PlayModeGame.HasOwnedBullet(server, remoteId),
                "the server to spawn a bullet owned by the remote player");
        }

        // Kicking a player once the round runs: the disconnect path is the same as in the lobby, but
        // the round keeps going and the tank is left behind unowned (the round may end because of it,
        // which is fine). The victim is the third remote player that joined while the lobby was open;
        // the kicked world is thrown away afterwards, as in the lobby kick test.
        [UnityTest, Order(10)]
        public IEnumerator Server_KickingAPlayerWhileTheRoundRuns_LeavesItsTankAndAnnouncesIt()
        {
            yield return PlayModeGame.EnterGameScene();

            var server = PlayModeGame.Server;
            RequireRemotePlayer();
            RequireThirdPlayer();
            yield return PlayModeGame.WaitUntil(() => PlayModeGame.MatchStateOf(server) == MatchState.RoundInProgress, "the round to start", RoundTimeout);

            var leaverId = PlayModeGame.NetworkIdOf(_thirdPlayer);
            var leaverName = PlayModeGame.PlayerInfoOf(leaverId).PlayerName.ToString();

            var kickedTank = PlayModeGame.TankOf(server, leaverId);
            Assert.IsTrue(kickedTank != Entity.Null, "The kicked player has a tank while the round runs.");

            // The server kicks the player mid-round: the same DisconnectAClient path as in the lobby.
            PlayModeGame.Kick(leaverId);

            yield return PlayModeGame.WaitUntil(() => PlayModeGame.PlayerInfoOf(leaverId).Disconnected,
                "the server to mark the mid-round kicked player as disconnected");

            // The round goes on (until the tank count drops it, if it does): the match state never
            // jumps straight from RoundInProgress to MatchFinished on a kick.
            var matchState = PlayModeGame.GetSingleton<MatchStateComponent>(server);
            Assert.IsTrue(matchState.State is MatchState.RoundInProgress or MatchState.RoundFinished,
                $"The round keeps running after a mid-round kick, but is {matchState.State}.");

            // The NetworkId was handed to this player by NetCode (a leaver's id reused), so the
            // observer's RPC buffer holds announcements of the earlier owners too: match the one
            // about this player by name as well.
            yield return PlayModeGame.WaitUntil(
                () => PlayModeGame.TryGetRpc<PlayerDisconnectedRpc>(_remotePlayer,
                    rpc => rpc.NetworkId == leaverId && rpc.PlayerName.ToString() == leaverName, out _),
                "the leave announcement to reach the remote player", 20f);
            Assert.IsTrue(PlayModeGame.TryGetRpc<PlayerDisconnectedRpc>(_remotePlayer,
                rpc => rpc.NetworkId == leaverId && rpc.PlayerName.ToString() == leaverName, out var left));
            Assert.AreEqual(leaverName, left.PlayerName.ToString());

            // The tank outlives its owner: the server leaves it standing, detached from the dead
            // connection (ConnectionUtils.DetachTankFromConnection clears the CommandTarget on the
            // round end; a mid-round disconnect leaves the tank with the dead connection's
            // PlayerIdComponent).
            Assert.IsTrue(server.EntityManager.Exists(kickedTank), "The kicked player's tank is left standing.");

            // The kicked player saw the boot: its own connection is gone.
            yield return PlayModeGame.WaitUntil(() => PlayModeGame.LocalConnectionOf(_thirdPlayer) == Entity.Null,
                "the kicked player's world to drop its connection", 20f);

            _thirdPlayer.Dispose();
            _thirdPlayer = null;
        }

        [UnityTest, Order(11)]
        public IEnumerator Player_JoiningWhileTheRoundIsInProgress_IsRefused()
        {
            yield return PlayModeGame.EnterGameScene();
            // The lobby timer starts the round by itself once a human has joined; in the journey the round
            // is already running.
            yield return PlayModeGame.WaitUntil(() => PlayModeGame.MatchStateOf(PlayModeGame.Server) == MatchState.RoundInProgress,
                "the round to start", RoundTimeout);

            // A full client world, the one "join by IP" creates: it reports the refusal the way players see it.
            var late = ClientServerBootstrap.CreateClientWorld("TestLatePlayer");
            try
            {
                yield return PlayModeGame.WaitUntil(
                    () => PlayModeGame.GetSingleton<ClientConnectionStateComponent>(late).State == ConnectionState.State.Disconnected,
                    "the server to refuse the late player");

                var refusal = PlayModeGame.GetSingleton<ClientConnectionStateComponent>(late);
                Assert.AreEqual(NetworkStreamDisconnectReason.ClosedByRemote, refusal.Reason);
                Assert.AreEqual(0, PlayModeGame.NetworkIdOf(late), "The refused player never gets a NetworkId.");
                // The message ends in "!": the one for the tracked reason, not the fallback for an untracked
                // connection, which ends in ".".
                Assert.AreEqual("Server rejected the connection!",
                    ConnectionErrors.GetMessage(late.EntityManager, refusal.ConnectionEntity));
            }
            finally
            {
                late.Dispose();
            }
        }

        // The host ends the game: disposing the server world (what GameManager.QuitGame does to it)
        // drops every connected player. Runs last, because the world it kills is the fixture's own;
        // after it the journey is over and a rerun needs a fresh Play Mode session.
        [UnityTest, Order(12)]
        public IEnumerator Server_ShuttingDown_DropsTheConnectedPlayers()
        {
            yield return PlayModeGame.EnterGameScene();
            RequireRemotePlayer();

            var server = PlayModeGame.Server;
            PlayModeGame.Server.Dispose();

            yield return PlayModeGame.WaitUntil(
                () => PlayModeGame.LocalConnectionOf(_remotePlayer) == Entity.Null,
                "the remote player's world to drop its connection", 20f);
        }

        // The lobby, where players can join, stays open only until the round starts: the tests that need
        // it run before.
        private static void RequireLobby(NetcodeWorld server)
        {
            Assert.AreEqual(MatchState.WaitingForPlayers, PlayModeGame.MatchStateOf(server),
                "The round has already started: run the fixture in order.");
        }

        private static void RequireRemotePlayer()
        {
            Assert.IsTrue(_remotePlayer != null && _remotePlayer.IsCreated,
                "The remote player of the join test is missing: run the fixture in order.");
        }

        private static void RequireRemotePlayers()
        {
            Assert.IsTrue(_newcomer != null && _newcomer.IsCreated, "The second remote player of the join test is missing: run the fixture in order.");
            RequireRemotePlayer();
        }

        private static void RequireThirdPlayer()
        {
            Assert.IsTrue(_thirdPlayer != null && _thirdPlayer.IsCreated,
                "The third remote player of the lobby kick test is missing: run the fixture in order.");
        }

        // A direction (0 up, 1 right, 2 down, 3 left) in which the tank can leave the cell.
        private static int FreeDirectionFrom(World server, float3 position)
        {
            var level = PlayModeGame.GetSingleton<LevelDataComponent>(server);
            var cell = LevelHelper.WorldToGrid(position);
            var direction = 0;
            while (!level.IsWalkable(cell + LevelHelper.Direction(direction)))
                direction++;

            return direction;
        }

        // The tank is alive and stands in a different grid cell than the spawn one: it truly moved away.
        private static bool LeftSpawnCell(EntityManager entityManager, Entity tank, float3 spawn)
        {
            return tank != Entity.Null && entityManager.Exists(tank) &&
                   math.any(LevelHelper.WorldToGrid(entityManager.GetComponentData<LocalTransform>(tank).Position) !=
                            LevelHelper.WorldToGrid(spawn));
        }
    }
}
