using System.Collections.Generic;
using NUnit.Framework;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Grid movement of the shared predicted TankMovementSystem on the server: one cell per tick, walls
    // and other tanks block, triggers are entered, the map wraps around, and tanks never share a cell.
    public class TankMovementSystemTests
    {
        private static readonly int2 Start = new int2(2, 2);

        // 5x3 map without border walls, so stepping off an edge lands on the open opposite edge.
        private static readonly string[] OpenMap = { ".....", ".....", "....." };

        private PredictedGameplayWorld _game;

        [SetUp]
        public void SetUp()
        {
            _game = new PredictedGameplayWorld(isServer: true);
        }

        [TearDown]
        public void TearDown()
        {
            _game?.Dispose();
        }

        [Test]
        public void Move_StepsOneCellForwardAndTurnsTheTank()
        {
            var tank = _game.CreateTank(Start);

            _game.PressMove(tank, 0);
            _game.Tick();

            Assert.AreEqual(new float3(2.5f, 3.5f, 0f), _game.TransformOf(tank).Position);
            Assert.AreEqual(0, _game.DirectionOf(tank));
        }

        [Test]
        public void MoveIntoAWall_TurnsTheTankButKeepsItInPlace()
        {
            // (2, 4) is the last open cell below the top border.
            var tank = _game.CreateTank(new int2(2, 4), direction: 1);

            _game.PressMove(tank, 0);
            _game.Tick();

            Assert.AreEqual(new float3(2.5f, 4.5f, 0f), _game.TransformOf(tank).Position);
            Assert.AreEqual(0, _game.DirectionOf(tank), "The tank still turns towards the blocked move.");
        }

        [Test]
        public void MoveIntoAnotherTank_IsBlockedAndReportedAsAContact()
        {
            // The moving tank is created first, so it is simulated before the tank it runs into.
            var tank = _game.CreateTank(Start);
            var other = _game.CreateTank(new int2(3, 2), networkId: 2);

            _game.PressMove(tank, 1);
            _game.Tick();

            Assert.AreEqual(new float3(2.5f, 2.5f, 0f), _game.TransformOf(tank).Position);
            Assert.AreEqual(1, _game.DirectionOf(tank), "The tank still turns towards the blocked move.");
            Assert.AreEqual(new float3(3.5f, 2.5f, 0f), _game.TransformOf(other).Position);

            Assert.AreEqual(1, _game.TankContacts.Length);
            var contact = _game.TankContacts[0];
            Assert.AreEqual(tank, contact.Tank);
            Assert.AreEqual(other, contact.Target);
            Assert.AreEqual(1, contact.OwnerNetworkId);
        }

        [Test]
        public void MoveOntoABonus_EntersTheCellAndPicksItUp()
        {
            var tank = _game.CreateTank(Start);
            var bonus = _game.CreateBonus(new int2(3, 2), BonusType.Ammo);

            _game.PressMove(tank, 1);
            _game.Tick();

            Assert.AreEqual(new float3(3.5f, 2.5f, 0f), _game.TransformOf(tank).Position, "A trigger does not block the tank.");
            Assert.AreEqual(
                PredictedGameplayWorld.DefaultBullets + MatchConfigComponent.Default.GameModeConfig.AmmoInBonus,
                _game.StateOf(tank).Bullets);
            Assert.IsFalse(_game.Exists(bonus), "The server consumes the bonus.");
        }

        [Test]
        public void MoveOffAnOpenEdge_WrapsToTheOppositeEdge()
        {
            _game.Dispose();
            _game = new PredictedGameplayWorld(isServer: true, OpenMap);
            var acrossRightEdge = _game.CreateTank(new int2(4, 1), networkId: 1);
            var acrossBottomEdge = _game.CreateTank(new int2(2, 0), networkId: 2);

            _game.PressMove(acrossRightEdge, 1);
            _game.PressMove(acrossBottomEdge, 2);
            _game.Tick();

            Assert.AreEqual(new float3(0.5f, 1.5f, 0f), _game.TransformOf(acrossRightEdge).Position);
            Assert.AreEqual(new float3(2.5f, 2.5f, 0f), _game.TransformOf(acrossBottomEdge).Position);
        }

        [Test]
        public void Block_TurnsTheTankWithoutMovingIt()
        {
            var tank = _game.CreateTank(Start);
            var input = new TankPlayerInput();
            input.SetDirection(2);
            _game.EntityManager.SetComponentData(tank, input);

            _game.Tick();

            Assert.AreEqual(new float3(2.5f, 2.5f, 0f), _game.TransformOf(tank).Position);
            Assert.AreEqual(2, _game.DirectionOf(tank));
        }

        [Test]
        public void RandomMoves_NeverLeaveTwoTanksOnTheSameCell()
        {
            var startCells = new[] { new int2(1, 1), new int2(3, 1), new int2(6, 1), new int2(2, 4) };
            var tanks = new Entity[startCells.Length];
            for (var i = 0; i < tanks.Length; i++)
                tanks[i] = _game.CreateTank(startCells[i], networkId: i + 1);

            var random = new Random(2026);
            for (var tick = 0; tick < 200; tick++)
            {
                for (var i = 0; i < tanks.Length; i++)
                    _game.PressMove(tanks[i], random.NextInt(0, 4));

                _game.Tick();

                var occupiedCells = new HashSet<int2>();
                for (var i = 0; i < tanks.Length; i++)
                {
                    var cell = _game.CellOf(tanks[i]);
                    Assert.IsTrue(occupiedCells.Add(cell), $"Tick {tick}: two tanks ended up on cell {cell}.");
                }
            }
        }

        [Test]
        public void OutsideRoundInProgress_TheTankStandsStill()
        {
            var tank = _game.CreateTank(Start);

            _game.PressMove(tank, 0);
            _game.Tick();
            Assert.AreEqual(new float3(2.5f, 3.5f, 0f), _game.TransformOf(tank).Position, "During the round the tank moves.");

            _game.CurrentMatchState = MatchState.RoundFinished;
            _game.PressMove(tank, 1);
            _game.Tick();

            Assert.AreEqual(new float3(2.5f, 3.5f, 0f), _game.TransformOf(tank).Position);
            Assert.AreEqual(0, _game.DirectionOf(tank), "Outside the round the tank does not even turn.");
        }
    }
}
