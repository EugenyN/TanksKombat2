using NUnit.Framework;
using TanksKombat2.Bootstrap;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class BootstrapTests
    {
        private const int DefaultPort = GameBootstrap.DefaultServerPort;

        [TestCase("7979", 7979)]
        [TestCase("0", 0)]
        [TestCase("abc", DefaultPort)]
        [TestCase("-1", DefaultPort)]
        [TestCase("70000", DefaultPort)]
        [TestCase("", DefaultPort)]
        public void ParsePortOrDefault_ParsesAValidPort_OtherwiseReturnsTheDefault(string portString, int expectedPort)
        {
            Assert.AreEqual(expectedPort, (int)GameBootstrap.ParsePortOrDefault(portString));
        }
    }
}
