using NUnit.Framework;
using TanksKombat2.Client;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    // MoveRepeatState: immediate first move, delayed auto-repeat while held, release/switch/reset
    // handling and time-based repeat deadlines used by PlayerInputSystem.
    public class MoveRepeatStateTests
    {
        private const double Delay = 0.5;
        private const double Interval = 0.1;
        private const double StartTime = 10.0;

        [Test]
        public void FirstPress_MovesImmediatelyAndStartsInitialDelay()
        {
            var state = NewState();

            Assert.AreEqual(0, state.Advance(MoveKeyMask.Up, MoveKeyMask.Up, StartTime, Delay, Interval));
            Assert.AreEqual(0, state.ActiveDirection);
            Assert.AreEqual(StartTime + Delay, state.NextRepeatTime);
        }

        [Test]
        public void HeldKey_RepeatsAfterInitialDelayThenEveryInterval()
        {
            var state = NewState();
            state.Advance(MoveKeyMask.Up, MoveKeyMask.Up, StartTime, Delay, Interval);

            double firstRepeatTime = StartTime + Delay;
            Assert.AreEqual(-1, state.Advance(0, MoveKeyMask.Up, firstRepeatTime - 0.001, Delay, Interval));
            Assert.AreEqual(0, state.Advance(0, MoveKeyMask.Up, firstRepeatTime, Delay, Interval));
            Assert.AreEqual(firstRepeatTime + Interval, state.NextRepeatTime);

            double secondRepeatTime = firstRepeatTime + Interval;
            Assert.AreEqual(-1, state.Advance(0, MoveKeyMask.Up, secondRepeatTime - 0.001, Delay, Interval));
            Assert.AreEqual(0, state.Advance(0, MoveKeyMask.Up, secondRepeatTime, Delay, Interval));
            Assert.AreEqual(secondRepeatTime + Interval, state.NextRepeatTime);
        }

        [Test]
        public void SeveralUpdatesAtTheSameTime_DoNotRepeatTwice()
        {
            var state = NewState();
            state.Advance(MoveKeyMask.Up, MoveKeyMask.Up, StartTime, Delay, Interval);

            double deadline = StartTime + Delay;
            Assert.AreEqual(0, state.Advance(0, MoveKeyMask.Up, deadline, Delay, Interval));
            Assert.AreEqual(-1, state.Advance(0, MoveKeyMask.Up, deadline, Delay, Interval));
            Assert.AreEqual(-1, state.Advance(0, MoveKeyMask.Up, deadline + Interval - 0.001, Delay, Interval));
            Assert.AreEqual(0, state.Advance(0, MoveKeyMask.Up, deadline + Interval, Delay, Interval));
        }

        [Test]
        public void MissedDeadlines_EmitOneRepeatAndContinueFromTheActualTime()
        {
            var state = NewState();
            state.Advance(MoveKeyMask.Up, MoveKeyMask.Up, StartTime, Delay, Interval);

            // The frame stalled past the deadlines at StartTime + 0.5, + 0.6 and + 0.7.
            double stalledTime = StartTime + Delay + 2 * Interval + 0.05;
            Assert.AreEqual(0, state.Advance(0, MoveKeyMask.Up, stalledTime, Delay, Interval));
            Assert.AreEqual(stalledTime + Interval, state.NextRepeatTime);

            Assert.AreEqual(-1, state.Advance(0, MoveKeyMask.Up, stalledTime, Delay, Interval));
            Assert.AreEqual(-1, state.Advance(0, MoveKeyMask.Up, stalledTime + Interval - 0.001, Delay, Interval));
            Assert.AreEqual(0, state.Advance(0, MoveKeyMask.Up, stalledTime + Interval, Delay, Interval));
        }

        [Test]
        public void Release_CancelsRepeatAndRequiresFreshPress()
        {
            var state = NewState();
            state.Advance(MoveKeyMask.Up, MoveKeyMask.Up, StartTime, Delay, Interval);

            Assert.AreEqual(-1, state.Advance(0, 0, StartTime + 0.01, Delay, Interval));
            Assert.AreEqual(-1, state.ActiveDirection);

            Assert.AreEqual(-1, state.Advance(0, MoveKeyMask.Up, StartTime + Delay + 2 * Interval, Delay, Interval));

            double freshPressTime = StartTime + 1.0;
            Assert.AreEqual(0, state.Advance(MoveKeyMask.Up, MoveKeyMask.Up, freshPressTime, Delay, Interval));
            Assert.AreEqual(freshPressTime + Delay, state.NextRepeatTime);
        }

        [Test]
        public void NewPressWhileOldKeyHeld_ActivatesNewDirectionImmediately()
        {
            var state = NewState();
            state.Advance(MoveKeyMask.Up, MoveKeyMask.Up, StartTime, Delay, Interval);

            double pressTime = StartTime + 0.05;
            Assert.AreEqual(1, state.Advance(MoveKeyMask.Right, MoveKeyMask.Up | MoveKeyMask.Right, pressTime, Delay, Interval));
            Assert.AreEqual(1, state.ActiveDirection);
            Assert.AreEqual(pressTime + Delay, state.NextRepeatTime);

            Assert.AreEqual(-1, state.Advance(0, MoveKeyMask.Up | MoveKeyMask.Right, pressTime + Delay - 0.001, Delay, Interval));
            Assert.AreEqual(1, state.Advance(0, MoveKeyMask.Up | MoveKeyMask.Right, pressTime + Delay, Delay, Interval));
        }

        [Test]
        public void ReleaseActiveKey_SwitchesToStillHeldKeyAsFreshPress()
        {
            var state = NewState();
            state.Advance(MoveKeyMask.Up, MoveKeyMask.Up, StartTime, Delay, Interval);

            double switchTime = StartTime + 0.05;
            Assert.AreEqual(1, state.Advance(0, MoveKeyMask.Right, switchTime, Delay, Interval));
            Assert.AreEqual(1, state.ActiveDirection);
            Assert.AreEqual(switchTime + Delay, state.NextRepeatTime);

            Assert.AreEqual(-1, state.Advance(0, MoveKeyMask.Right, switchTime + Delay - 0.001, Delay, Interval));
            Assert.AreEqual(1, state.Advance(0, MoveKeyMask.Right, switchTime + Delay, Delay, Interval));
        }

        [TestCase(MoveKeyMask.Up | MoveKeyMask.Right, 0)]
        [TestCase(MoveKeyMask.Right | MoveKeyMask.Down, 1)]
        [TestCase(MoveKeyMask.Down | MoveKeyMask.Left, 2)]
        [TestCase(MoveKeyMask.Left, 3)]
        public void SimultaneousPresses_UseConfiguredDirectionPriority(int mask, int expectedDirection)
        {
            var state = NewState();

            Assert.AreEqual(expectedDirection, state.Advance(mask, mask, StartTime, Delay, Interval));
        }

        [Test]
        public void Reset_WhileKeyHeld_DoesNotRestartUntilFreshPress()
        {
            var state = NewState();
            state.Advance(MoveKeyMask.Up, MoveKeyMask.Up, StartTime, Delay, Interval);

            state.Reset();

            Assert.AreEqual(-1, state.Advance(0, MoveKeyMask.Up, StartTime + Delay + Interval, Delay, Interval));

            double freshPressTime = StartTime + 1.0;
            Assert.AreEqual(0, state.Advance(MoveKeyMask.Up, MoveKeyMask.Up, freshPressTime, Delay, Interval));
        }

        private static MoveRepeatState NewState()
        {
            var state = default(MoveRepeatState);
            state.Reset();
            return state;
        }
    }
}
