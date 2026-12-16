using NUnit.Framework;
using TanksKombat2.Shared;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    // MatchStateComponent.AcceptsJoiners: only the initial lobby (WaitingForPlayers, round 1)
    // accepts joiners. WaitingForPlayers with Round > 1 is the between-rounds countdown and
    // rejects them; Round 0 is a default (not yet loaded) MatchStateComponent and also rejects.
    public class MatchStateComponentTests
    {
        private static MatchStateComponent Match(MatchState state, int round)
        {
            return new MatchStateComponent { State = state, Round = round };
        }

        [Test]
        public void InitialLobby_AcceptsJoiners()
        {
            Assert.IsTrue(Match(MatchState.WaitingForPlayers, 1).AcceptsJoiners());
        }

        [Test]
        public void BetweenRoundsCountdown_RejectsJoiners()
        {
            // WaitingForPlayers is reused for the brief countdown between rounds.
            Assert.IsFalse(Match(MatchState.WaitingForPlayers, 2).AcceptsJoiners());
        }

        [TestCase(MatchState.RoundInProgress)]
        [TestCase(MatchState.RoundFinished)]
        [TestCase(MatchState.MatchFinished)]
        public void OtherStates_RejectJoiners(MatchState state)
        {
            Assert.IsFalse(Match(state, 1).AcceptsJoiners());
        }

        [Test]
        public void DefaultComponent_RejectsJoiners()
        {
            // Round 0 is the default of a MatchStateComponent that has not loaded yet.
            Assert.IsFalse(default(MatchStateComponent).AcceptsJoiners());
        }
    }
}
