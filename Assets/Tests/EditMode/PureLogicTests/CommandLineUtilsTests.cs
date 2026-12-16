using System;
using NUnit.Framework;
using TanksKombat2.Bootstrap;
using TanksKombat2.Shared;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    // The overloads differ only by the type of their out value, so every call names the type
    // explicitly: `out var` would be ambiguous between the string and the int overload.
    public class CommandLineUtilsTests
    {
        [Test]
        public void TryGetCommandLineValueFromKey_KeyIsTheLastArgument_ReturnsFalseWithoutThrowing()
        {
            var args = new[] { "TanksKombat2.exe", "-port" };
            var found = true;
            var value = "not probed";

            Assert.DoesNotThrow(() => found = CommandLineUtils.TryGetCommandLineValueFromKey(args, "port", out value));

            Assert.IsFalse(found, "A key without a following argument has no value.");
            Assert.AreEqual(string.Empty, value);
        }

        [Test]
        public void TryGetCommandLineValueFromKey_KeyIsMissing_ReturnsFalseAndEmptyValue()
        {
            var args = new[] { "game.exe", "-botskill", "easy" };

            var found = CommandLineUtils.TryGetCommandLineValueFromKey(args, "port", out string value);

            Assert.IsFalse(found);
            Assert.AreEqual(string.Empty, value);
        }

        [TestCase("-PORT")]
        public void TryGetCommandLineValueFromKey_MatchesTheKeyCaseInsensitively(string keyArgument)
        {
            var args = new[] { "game.exe", keyArgument, "8000" };

            var found = CommandLineUtils.TryGetCommandLineValueFromKey(args, "port", out string value);

            Assert.IsTrue(found);
            Assert.AreEqual("8000", value);
        }

        [Test]
        public void TryGetCommandLineValueFromKey_ReturnsTheWordRightAfterTheKey()
        {
            var args = new[] { "game.exe", "-map", "LargeCave", "-port", "8000", "-name", "Host Server" };

            Assert.IsTrue(CommandLineUtils.TryGetCommandLineValueFromKey(args, "map", out string map));
            Assert.AreEqual("LargeCave", map);
            Assert.IsTrue(CommandLineUtils.TryGetCommandLineValueFromKey(args, "port", out string port));
            Assert.AreEqual("8000", port);
        }

        [Test]
        public void TryGetCommandLineValueFromKey_KeyAppearsTwice_ReturnsTheFirstValue()
        {
            var args = new[] { "game.exe", "-port", "7000", "-port", "8000" };

            var found = CommandLineUtils.TryGetCommandLineValueFromKey(args, "port", out string value);

            Assert.IsTrue(found);
            Assert.AreEqual("7000", value);
        }

        [TestCase("FireAndIron", GameMode.FireAndIron)]
        [TestCase("fireandiron", GameMode.FireAndIron)]
        public void TryGetCommandLineValueFromKey_EnumValueIsParsedCaseInsensitively(string valueArgument, GameMode expected)
        {
            var args = new[] { "game.exe", "-gamemode", valueArgument };

            var found = CommandLineUtils.TryGetCommandLineValueFromKey<GameMode>(args, "gamemode", out GameMode gameMode);

            Assert.IsTrue(found);
            Assert.AreEqual(expected, gameMode);
        }

        [Test]
        public void TryGetCommandLineValueFromKey_UnknownEnumValue_ReturnsFalseAndDefaultValue()
        {
            var args = new[] { "game.exe", "-gamemode", "NoSuchMode" };

            var found = CommandLineUtils.TryGetCommandLineValueFromKey<GameMode>(args, "gamemode", out GameMode gameMode);

            Assert.IsFalse(found);
            Assert.AreEqual(default(GameMode), gameMode);
        }

        [TestCase("3")]
        public void TryGetCommandLineValueFromKey_IntValueIsParsed(string valueArgument)
        {
            var args = new[] { "game.exe", "-roundstowin", valueArgument };

            var found = CommandLineUtils.TryGetCommandLineValueFromKey(args, "roundstowin", out int roundsToWin);

            Assert.IsTrue(found);
            Assert.AreEqual(int.Parse(valueArgument), roundsToWin);
        }

        [TestCase("abc")]
        [TestCase("2.5")]
        public void TryGetCommandLineValueFromKey_IntValueIsNotANumber_ReturnsFalseAndZero(string valueArgument)
        {
            var args = new[] { "game.exe", "-roundstowin", valueArgument };

            var found = CommandLineUtils.TryGetCommandLineValueFromKey(args, "roundstowin", out int roundsToWin);

            // int.TryParse leaves the type default behind; only a missing key reports -1.
            Assert.IsFalse(found);
            Assert.AreEqual(0, roundsToWin);
        }

        [Test]
        public void TryGetCommandLineValueFromKey_IntKeyIsMissing_ReturnsFalseAndMinusOne()
        {
            var args = new[] { "game.exe" };

            var found = CommandLineUtils.TryGetCommandLineValueFromKey(args, "roundstowin", out int roundsToWin);

            Assert.IsFalse(found);
            Assert.AreEqual(-1, roundsToWin);
        }

        [Test]
        public void TryGetCommandLineValueFromKey_ProcessArguments_NoAbsentKeyThrowsNothing()
        {
            // The key-only overloads read Environment.GetCommandLineArgs(); an absent key must simply miss.
            const string absentKey = "__tanks_kombat2_no_such_key__";

            Assert.IsFalse(CommandLineUtils.TryGetCommandLineValueFromKey(absentKey, out string text));
            Assert.AreEqual(string.Empty, text);
            Assert.IsFalse(CommandLineUtils.TryGetCommandLineValueFromKey(absentKey, out int number));
            Assert.AreEqual(-1, number);
            Assert.IsFalse(CommandLineUtils.TryGetCommandLineValueFromKey<MapType>(absentKey, out MapType mapType));
            Assert.AreEqual(default(MapType), mapType);
        }
    }
}
