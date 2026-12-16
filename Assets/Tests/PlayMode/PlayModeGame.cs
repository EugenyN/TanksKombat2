using System;
using System.Collections;
using NUnit.Framework;
using TanksKombat2.Bootstrap;
using TanksKombat2.Client;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Netcode;
using Unity.Scenes;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TanksKombat2.Tests.PlayMode
{
    // Helpers for the PlayMode tests: the worlds the game bootstrap created, scene loading, waiting on
    // real time and the small actions a test takes on a player's behalf. Entering Play Mode runs
    // GameBootstrap, so the worlds exist before the first test.
    internal static class PlayModeGame
    {
        public const float JoinTimeout = 20f;

        // The world with the server systems: the host world (single-world host) or the server world.
        public static NetcodeWorld Server => ClientServerBootstrap.ServerWorld;

        // The world that plays for the local player: the client world, which is the host world itself in
        // single-world host mode.
        public static NetcodeWorld LocalPlayer => ClientServerBootstrap.ClientWorld;

        // Hosting a game needs the PlayMode Tools to allow both client and server.
        public static bool IsHosting =>
            ClientServerBootstrap.RequestedPlayType == ClientServerBootstrap.PlayType.ClientAndServer;

        public static void RequireHosting()
        {
            if (!IsHosting)
                Assert.Ignore($"PlayMode Tools is set to {ClientServerBootstrap.RequestedPlayType}; hosting a game needs ClientAndServer.");
        }

        // An extra player in this process: a NetCode thin client, a real remote client on the loopback
        // connection that joins the server by itself, sends input and RPCs and receives RPCs. A world
        // created at runtime is not given the game's sub-scene, without which the player has no prefabs
        // and never builds its level, so the server's scenes are loaded into it: what NetCode's
        // AutomaticThinClientWorldsUtility does for the thin clients it creates at runtime.
        // A thin client discards the snapshots it is sent, so it never has the ghosts: what such a
        // player's world shows cannot be checked with it.
        public static NetcodeWorld CreateRemotePlayer(string name)
        {
            var player = ClientServerBootstrap.CreateThinClientWorld(name);

            using var loadedScenes = Server.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<RequestSceneLoaded>(), ComponentType.ReadOnly<SceneReference>());
            using var sceneReferences = loadedScenes.ToComponentDataArray<SceneReference>(Allocator.Temp);
            for (var i = 0; i < sceneReferences.Length; i++)
            {
                SceneSystem.LoadSceneAsync(player.Unmanaged, sceneReferences[i].SceneGUID, new SceneSystem.LoadParameters
                {
                    Flags = SceneLoadFlags.BlockOnImport | SceneLoadFlags.BlockOnStreamIn,
                    AutoLoad = true
                });
            }

            return player;
        }

        // A thin client that keeps the RPCs it receives, so a test can look at them.
        public static NetcodeWorld CreateObserver(string name)
        {
            var observer = CreateRemotePlayer(name);
            var cleanup = observer.Unmanaged.GetExistingUnmanagedSystem<ThinClientRpcCleanupSystem>();
            observer.Unmanaged.ResolveSystemStateRef(cleanup).Enabled = false;
            return observer;
        }

        public static T GetSingleton<T>(World world) where T : unmanaged, IComponentData
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(T));
            return query.GetSingleton<T>();
        }

        // The only entity carrying T; Entity.Null when there is none or more than one.
        public static Entity GetSingletonEntity<T>(World world) where T : unmanaged
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(T));
            return query.CalculateEntityCount() == 1 ? query.GetSingletonEntity() : Entity.Null;
        }

        public static bool HasSingleton<T>(World world) where T : unmanaged
        {
            return GetSingletonEntity<T>(world) != Entity.Null;
        }

        // The RPC of type T that matches, out of those the world has received.
        public static bool TryGetRpc<T>(World world, Func<T, bool> match, out T rpc) where T : unmanaged, IComponentData
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(T));
            using var rpcs = query.ToComponentDataArray<T>(Allocator.Temp);
            for (var i = 0; i < rpcs.Length; i++)
            {
                if (!match(rpcs[i]))
                    continue;
                rpc = rpcs[i];
                return true;
            }

            rpc = default;
            return false;
        }

        // Fails the test when the condition does not hold within the timeout, counted in real seconds.
        // eachFrame runs before every check.
        public static IEnumerator WaitUntil(Func<bool> condition, string waitingFor, float timeoutSeconds = JoinTimeout,
            Action eachFrame = null)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (true)
            {
                eachFrame?.Invoke();
                if (condition())
                    yield break;

                Assert.Less(Time.realtimeSinceStartup, deadline, $"Timed out after {timeoutSeconds:0}s waiting for {waitingFor}.");
                yield return null;
            }
        }

        // Waits while keeping the lobby open: left alone, the lobby timer starts the round by itself
        // while a test is still setting up its players. The round start itself is only tested through
        // the ready-up.
        public static IEnumerator WaitInLobby(Func<bool> condition, string waitingFor, float timeoutSeconds = JoinTimeout)
        {
            return WaitUntil(() =>
            {
                HoldLobby();
                return condition();
            }, waitingFor, timeoutSeconds);
        }

        // The scene the game plays in; loading it streams the entity sub-scene into the client and
        // server worlds, which is what starts the match systems.
        public static IEnumerator LoadGameScene()
        {
            if (SceneManager.GetActiveScene().name != GameBootstrap.GameSceneName)
                yield return SceneManager.LoadSceneAsync(GameBootstrap.GameSceneName, LoadSceneMode.Single);
        }

        // Loads the game scene and waits for the local player to be in the game: where every test starts.
        public static IEnumerator EnterGameScene()
        {
            RequireHosting();
            yield return LoadGameScene();
            yield return WaitUntil(() => IsRegistered(LocalPlayer), "the local player to join");
        }

        // The connection of the world's own player; Entity.Null while the player is not connected yet.
        public static Entity LocalConnectionOf(World world)
        {
            return GetSingletonEntity<LocalConnection>(world);
        }

        // The NetworkId of the world's own player; 0 while the player is not connected yet.
        public static int NetworkIdOf(World world)
        {
            var connection = LocalConnectionOf(world);
            return connection == Entity.Null ? 0 : world.EntityManager.GetComponentData<NetworkId>(connection).Value;
        }

        // The server's connection entity of the player with the given NetworkId; Entity.Null without
        // one. In single-world host mode this is the player's own connection; in binary-worlds mode
        // it is the server-side counterpart of the client's connection, which is where the server
        // keeps what it knows about the player (HostPlayerTag, SpectatorTag).
        public static Entity ServerConnectionOf(int networkId)
        {
            using var connections = Server.EntityManager.CreateEntityQuery(typeof(NetworkId));
            using var ids = connections.ToComponentDataArray<NetworkId>(Allocator.Temp);
            using var entities = connections.ToEntityArray(Allocator.Temp);
            for (var i = 0; i < ids.Length; i++)
            {
                if (ids[i].Value == networkId)
                    return entities[i];
            }

            return Entity.Null;
        }

        // True once the server has the player in the game: connected, approved and registered as a
        // player who is still connected.
        public static bool IsRegistered(World player)
        {
            var networkId = NetworkIdOf(player);
            return networkId != 0 && TryGetPlayerInfo(Server, networkId, out var playerInfo) && !playerInfo.Disconnected;
        }

        // The player-info entry with the given NetworkId, as the world knows it: the real one on the
        // server, a ghosted copy on a client.
        public static bool TryGetPlayerInfo(World world, int networkId, out PlayerInfoComponent playerInfo)
        {
            var matchState = GetSingletonEntity<MatchStateComponent>(world);
            if (matchState != Entity.Null && world.EntityManager.HasBuffer<PlayerInfoComponent>(matchState))
            {
                var players = world.EntityManager.GetBuffer<PlayerInfoComponent>(matchState, true);
                for (var i = 0; i < players.Length; i++)
                {
                    if (players[i].NetworkId != networkId)
                        continue;
                    playerInfo = players[i];
                    return true;
                }
            }

            playerInfo = default;
            return false;
        }

        // The server's player-info entry of a registered player.
        public static PlayerInfoComponent PlayerInfoOf(int networkId)
        {
            Assert.IsTrue(TryGetPlayerInfo(Server, networkId, out var playerInfo), $"No player with NetworkId {networkId} is registered.");
            return playerInfo;
        }

        // True when a player on the world's player list has left the game.
        public static bool HasLeftPlayer(World world)
        {
            var players = world.EntityManager.GetBuffer<PlayerInfoComponent>(GetSingletonEntity<MatchStateComponent>(world), true);
            for (var i = 0; i < players.Length; i++)
                if (players[i].Disconnected)
                    return true;

            return false;
        }

        public static MatchState MatchStateOf(World world)
        {
            return GetSingleton<MatchStateComponent>(world).State;
        }

        // What PlayerReadySenderSystem sends when the local player presses Fire.
        public static void SendReady(World world)
        {
            var rpc = world.EntityManager.CreateEntity(typeof(PlayerReadyRpc), typeof(SendRpcCommandRequest));
            world.EntityManager.SetComponentData(rpc, new SendRpcCommandRequest { TargetConnection = LocalConnectionOf(world) });
        }

        // The server disconnects the player with the given NetworkId (a kick). NetCode raises the
        // Disconnected connection event on the server itself for a manually disconnected connection,
        // which is what PlayerDisconnectSystem reacts to. A client-side leave request does not turn
        // into a server connection event in this harness, so the remote players leave by being kicked
        // (see the join-after-leave test).
        public static void Kick(int networkId)
        {
            Server.DisconnectAClient(new NetworkId { Value = networkId });
        }

        // The player leaves the game: the server kicks it (a thin client's world going away is not
        // noticed by the server in this harness). Waits for the server to mark the player, so the
        // journey stays consistent for the tests that follow.
        public static IEnumerator Leave(NetcodeWorld player)
        {
            var networkId = NetworkIdOf(player);
            Assert.Greater(networkId, 0, "The player is in the game and can leave.");
            Kick(networkId);
            yield return WaitInLobby(() => PlayerInfoOf(networkId).Disconnected,
                "the server to mark the leaving player as disconnected");
            player.Dispose();
        }

        // Keeps the lobby open by putting the lobby timer back; a no-op once the round has started.
        public static void HoldLobby()
        {
            var matchStateEntity = GetSingletonEntity<MatchStateComponent>(Server);
            if (matchStateEntity == Entity.Null)
                return;

            var matchState = Server.EntityManager.GetComponentData<MatchStateComponent>(matchStateEntity);
            if (matchState.State != MatchState.WaitingForPlayers)
                return;

            matchState.TimeRemaining = matchState.TimingSettings.WaitingForPlayersTime;
            Server.EntityManager.SetComponentData(matchStateEntity, matchState);
        }

        // The tank of the player with the given NetworkId, as the world knows it: the real one on the
        // server, a ghost on a client. Entity.Null without one.
        public static Entity TankOf(World world, int networkId)
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(TankStateComponent), typeof(GhostOwner));
            using var owners = query.ToComponentDataArray<GhostOwner>(Allocator.Temp);
            using var tanks = query.ToEntityArray(Allocator.Temp);
            for (var i = 0; i < tanks.Length; i++)
            {
                if (owners[i].NetworkId == networkId)
                    return tanks[i];
            }

            return Entity.Null;
        }

        // True while a bullet owned by the player with the given NetworkId exists: one the server
        // spawned for the player's shoot command.
        public static bool HasOwnedBullet(World world, int networkId)
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(BulletTagComponent), typeof(GhostOwner));
            using var owners = query.ToComponentDataArray<GhostOwner>(Allocator.Temp);
            for (var i = 0; i < owners.Length; i++)
            {
                if (owners[i].NetworkId == networkId)
                    return true;
            }

            return false;
        }

        // The remote player's tank follows the input the test gives it, instead of the random play of
        // ThinClientInputSystem. Returns the entity that carries the player's input; the level must have
        // arrived on the player's side, since that is what creates it.
        public static Entity TakeControl(NetcodeWorld player)
        {
            var randomInput = player.Unmanaged.GetExistingUnmanagedSystem<ThinClientInputSystem>();
            player.Unmanaged.ResolveSystemStateRef(randomInput).Enabled = false;

            var connection = LocalConnectionOf(player);
            return player.EntityManager.GetComponentData<CommandTarget>(connection).targetEntity;
        }

        // The player holds the move key of a direction: 0 up, 1 right, 2 down, 3 left.
        public static void PressMove(World player, Entity input, int direction)
        {
            var move = new TankPlayerInput();
            move.SetMove(direction);
            player.EntityManager.SetComponentData(input, move);
        }

        // The player presses Fire for one input sample: the shoot event is an InputEvent counter,
        // one press per command is enough for the server to spawn a bullet.
        public static void PressShoot(World player, Entity input)
        {
            var shoot = new TankPlayerInput();
            shoot.SetShoot();
            player.EntityManager.SetComponentData(input, shoot);
        }
    }
}
