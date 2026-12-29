using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Netcode;
using UnityEngine;

namespace TanksKombat2.Client
{
    // Client input: polls keyboard actions (Unity Input System, managed) into the
    // local player's TankPlayerInput ghost. Without [BurstCompile] this ISystem runs on Mono,
    // which is required for the managed Input System polling. Held movement keys also auto-repeat
    // through MoveRepeatState, so holding a direction keeps stepping cell by cell.
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(GhostInputSystemGroup))]
    public partial struct PlayerInputSystem : ISystem
    {
        private MoveRepeatState _moveRepeat;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<NetworkStreamInGame>();
            state.RequireForUpdate<NetworkId>();
            state.RequireForUpdate<MatchStateComponent>();
            state.RequireForUpdate<ClientSettingsComponent>();

            _moveRepeat.Reset();
        }

        public void OnUpdate(ref SystemState state)
        {
            // TryGetSingleton/GetSingleton is a check-only fast path (no auto-complete), so the
            // pending GhostUpdateSystem:UpdateJob write must be completed explicitly before reading.
            state.EntityManager.CompleteDependencyBeforeRO<MatchStateComponent>();
            
            foreach (var playerInput in SystemAPI.Query<RefRW<TankPlayerInput>>().WithAll<GhostOwnerIsLocal>())
                playerInput.ValueRW = default;
            
            var matchState = SystemAPI.GetSingleton<MatchStateComponent>();
            if (matchState.State != MatchState.RoundInProgress)
            {
                _moveRepeat.Reset();
                return;
            }

            // UI windows are open (menu/options): keep sending an empty command so the
            // click that opened or closes a window never reaches the simulation.
            if (!GameInput.IsPlayerInputAllowed)
            {
                _moveRepeat.Reset();
                return;
            }

            var inputConfig = SystemAPI.GetSingleton<ClientSettingsComponent>().InputConfig.Value;
            double now = Time.unscaledTimeAsDouble;

            var inputActions = GameInput.Actions.Player;

            int pressedMask = 0;
            if (inputActions.MoveUp.WasPressedThisFrame()) pressedMask |= MoveKeyMask.Up;
            if (inputActions.MoveRight.WasPressedThisFrame()) pressedMask |= MoveKeyMask.Right;
            if (inputActions.MoveDown.WasPressedThisFrame()) pressedMask |= MoveKeyMask.Down;
            if (inputActions.MoveLeft.WasPressedThisFrame()) pressedMask |= MoveKeyMask.Left;

            int heldMask = 0;
            if (inputActions.MoveUp.IsPressed()) heldMask |= MoveKeyMask.Up;
            if (inputActions.MoveRight.IsPressed()) heldMask |= MoveKeyMask.Right;
            if (inputActions.MoveDown.IsPressed()) heldMask |= MoveKeyMask.Down;
            if (inputActions.MoveLeft.IsPressed()) heldMask |= MoveKeyMask.Left;

            int moveDirection = _moveRepeat.Advance(
                pressedMask,
                heldMask,
                now,
                inputConfig.InitialRepeatDelayMs / 1000.0,
                inputConfig.RepeatIntervalMs / 1000.0);

            bool shoot = inputActions.Shoot.WasPressedThisFrame();
            bool block = inputActions.Block.IsPressed();

            foreach (var playerInput in SystemAPI.Query<RefRW<TankPlayerInput>>().WithAll<GhostOwnerIsLocal>())
            {
                ref var inputData = ref playerInput.ValueRW;

                if (moveDirection >= 0) inputData.SetMove(moveDirection);
                if (shoot) inputData.Shoot.Set();
                if (block) inputData.Block.Set();
            }
        }
    }
    
    // Direction bits for movement keys, in TankPlayerInput direction order (Up, Right, Down, Left).
    public static class MoveKeyMask
    {
        public const int Up = 1 << 0;
        public const int Right = 1 << 1;
        public const int Down = 1 << 2;
        public const int Left = 1 << 3;

        // Returns the direction index (0-3) of the highest-priority pressed key, or -1 for an empty mask.
        public static int HighestPriorityDirection(int mask)
        {
            for (int direction = 0; direction < 4; direction++)
            {
                if ((mask & (1 << direction)) != 0)
                    return direction;
            }
            return -1;
        }
    }

    // Pure time-based state machine for auto-repeating held movement keys. A fresh press moves
    // immediately; while held, the same direction repeats after the initial delay and then every interval.
    public struct MoveRepeatState
    {
        private int _activeDirectionPlusOne;
        private double _nextRepeatTime;

        public int ActiveDirection => _activeDirectionPlusOne - 1;
        public double NextRepeatTime => _nextRepeatTime;

        // Stops any repeat and forgets the held direction until a fresh press arrives.
        public void Reset()
        {
            _activeDirectionPlusOne = 0;
            _nextRepeatTime = 0;
        }

        // Advances to the current time in seconds; returns the direction (0-3) to emit as a move event, or -1.
        public int Advance(int pressedMask, int heldMask, double now, double initialDelay, double repeatInterval)
        {
            if (pressedMask != 0)
                return Activate(MoveKeyMask.HighestPriorityDirection(pressedMask), now + initialDelay);

            if (_activeDirectionPlusOne == 0)
                return -1;

            int activeDirection = _activeDirectionPlusOne - 1;
            if ((heldMask & (1 << activeDirection)) == 0)
            {
                // The active key was released: a still-held key starts over as a fresh press.
                int nextDirection = MoveKeyMask.HighestPriorityDirection(heldMask);
                if (nextDirection < 0)
                {
                    Reset();
                    return -1;
                }

                return Activate(nextDirection, now + initialDelay);
            }

            if (now < _nextRepeatTime)
                return -1;

            _nextRepeatTime = now + repeatInterval;
            return activeDirection;
        }

        private int Activate(int direction, double nextRepeatTime)
        {
            _activeDirectionPlusOne = direction + 1;
            _nextRepeatTime = nextRepeatTime;
            return direction;
        }
    }
}
