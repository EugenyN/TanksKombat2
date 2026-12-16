using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Path following of BotMovementSystem: a move request builds the shortest path to the target and is
    // consumed, the follow-up streams one step per tick into the bot's TankPlayerInput until the path
    // ends, and a stop request cancels the path.
    public class BotMovementSystemTests
    {
        private SystemTestWorld _test;
        private Entity _bot;

        [SetUp]
        public void SetUp()
        {
            _test = new SystemTestWorld(typeof(BotMovementSystem));
            _test.CreateSingleton(TestLevelBuilder.BuildLevel("....."));
            _bot = CreateBot(new int2(0, 0));
        }

        [TearDown]
        public void TearDown()
        {
            _test?.Dispose();
        }

        private SystemTestWorld CreateWorld(params string[] rows)
        {
            var test = new SystemTestWorld(typeof(BotMovementSystem));
            test.CreateSingleton(TestLevelBuilder.BuildLevel(rows));
            return test;
        }

        private Entity CreateBot(int2 cell)
        {
            // No step delay, so the bot emits a step on every tick.
            var bot = _test.EntityManager.CreateEntity(
                typeof(BotComponent), typeof(TankPlayerInput), typeof(LocalTransform), typeof(PathStep), typeof(BotMoveRequest));
            _test.EntityManager.SetComponentData(bot, LocalTransform.FromPosition(LevelHelper.GridToWorld(cell)));
            _test.EntityManager.SetComponentData(bot, new BotComponent { Rand = new Random(7) });
            _test.EntityManager.SetComponentEnabled<BotMoveRequest>(bot, false);
            return bot;
        }

        private void Request(int2 targetCell, bool getUpClose = true, bool stop = false)
        {
            _test.EntityManager.SetComponentData(_bot, new BotMoveRequest
            {
                TargetCell = targetCell, GetUpClose = getUpClose, Stop = stop
            });
            _test.EntityManager.SetComponentEnabled<BotMoveRequest>(_bot, true);
        }

        private BotComponent Bot => _test.EntityManager.GetComponentData<BotComponent>(_bot);

        // One more tick of following. The input is cleared first, so only the step of this tick is seen.
        private TankPlayerInput Step()
        {
            _test.EntityManager.SetComponentData(_bot, default(TankPlayerInput));
            _test.Tick();
            return _test.EntityManager.GetComponentData<TankPlayerInput>(_bot);
        }

        private int2[] PathCells()
        {
            var path = _test.EntityManager.GetBuffer<PathStep>(_bot, true);
            var cells = new int2[path.Length];
            for (var i = 0; i < cells.Length; i++)
                cells[i] = path[i].Cell;
            return cells;
        }

        [Test]
        public void MoveRequest_BuildsTheShortestPathAndIsConsumed()
        {
            Request(new int2(4, 0));

            _test.Tick();

            CollectionAssert.AreEqual(new[] { new int2(0, 0), new int2(1, 0), new int2(2, 0), new int2(3, 0), new int2(4, 0) }, PathCells());
            var bot = Bot;
            Assert.IsTrue(bot.IsMovingToward);
            Assert.IsFalse(bot.IsTargetReached);
            Assert.AreEqual(new int2(4, 0), bot.TargetCell);
            Assert.IsFalse(_test.EntityManager.IsComponentEnabled<BotMoveRequest>(_bot), "The request is consumed.");
        }

        [Test]
        public void MoveRequest_WithGetUpClose_EndsThePathNextToTheTarget()
        {
            Request(new int2(4, 0), getUpClose: false);

            _test.Tick();

            CollectionAssert.AreEqual(new[] { new int2(0, 0), new int2(1, 0), new int2(2, 0), new int2(3, 0) }, PathCells());
        }

        [Test]
        public void Following_EmitsOneStepPerTickAndStopsAtTheEndOfThePath()
        {
            Request(new int2(4, 0));

            for (var step = 1; step <= 4; step++)
            {
                var input = Step();

                Assert.IsTrue(input.MoveRight.IsSet, $"Step {step} moves right along the corridor.");
                Assert.IsFalse(input.MoveUp.IsSet || input.MoveDown.IsSet || input.MoveLeft.IsSet, $"Step {step}");
                Assert.IsTrue(Bot.IsMovingToward, $"Step {step}");
            }

            Assert.IsFalse(Step().IsMove, "The path is over: no more steps.");

            var bot = Bot;
            Assert.IsFalse(bot.IsMovingToward);
            Assert.IsTrue(bot.IsTargetReached);
        }

        [Test]
        public void Following_TurnsTheStepsAlongThePath()
        {
            _test.Dispose();
            _test = CreateWorld("..", "..");
            _bot = CreateBot(new int2(0, 0));
            Request(new int2(1, 1));

            var first = Step();
            Assert.IsTrue(first.MoveUp.IsSet, "Up first: the path goes (0,0) -> (0,1).");
            Assert.IsFalse(first.MoveRight.IsSet);

            // The movement system takes the tank one cell up in the same tick; here the test does it.
            _test.EntityManager.SetComponentData(_bot, LocalTransform.FromPosition(LevelHelper.GridToWorld(new int2(0, 1))));

            var second = Step();
            Assert.IsTrue(second.MoveRight.IsSet, "Then right: (0,1) -> (1,1).");
            Assert.IsFalse(second.MoveUp.IsSet);
        }

        [Test]
        public void UnreachableTarget_LeavesTheBotWithoutAPath()
        {
            _test.Dispose();
            _test = CreateWorld(".#.");
            _bot = CreateBot(new int2(0, 0));
            Request(new int2(2, 0));

            _test.Tick();

            Assert.AreEqual(0, PathCells().Length);
            Assert.IsFalse(Bot.IsMovingToward);
            Assert.AreEqual(new int2(2, 0), Bot.TargetCell, "The request was handled.");
            Assert.IsFalse(_test.EntityManager.IsComponentEnabled<BotMoveRequest>(_bot));
        }

        [Test]
        public void StopRequest_CancelsThePath()
        {
            Request(new int2(4, 0));
            _test.Tick();
            Assert.IsTrue(Bot.IsMovingToward);

            Request(new int2(3, 0), stop: true);
            _test.Tick();

            Assert.IsFalse(_test.EntityManager.IsComponentEnabled<BotMoveRequest>(_bot));
            var bot = Bot;
            Assert.IsFalse(bot.IsMovingToward);
            Assert.AreEqual(0, bot.PathIndex);
            Assert.AreEqual(new int2(-1, -1), bot.TargetCell);
        }
    }
}
