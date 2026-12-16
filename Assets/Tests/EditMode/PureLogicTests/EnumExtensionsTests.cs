using System;
using System.Collections.Generic;
using NUnit.Framework;
using TanksKombat2.Client;
using TanksKombat2.Shared;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class EnumExtensionsTests
    {
        private static Type[] DisplayedEnumTypes()
        {
            return new[]
            {
                typeof(MapType), typeof(CustomMap), typeof(MapTheme), typeof(GameMode),
                typeof(BotSkill), typeof(ConnectionMode), typeof(MapSizePreset)
            };
        }

        public static IEnumerable<TestCaseData> DisplayedEnumTypeCases()
        {
            foreach (var enumType in DisplayedEnumTypes())
                yield return new TestCaseData(enumType);
        }

        [TestCaseSource(nameof(DisplayedEnumTypeCases))]
        public void FromDisplayString_AfterToDisplayString_ReturnsTheOriginalValue(Type enumType)
        {
            var fromDisplayString = typeof(EnumExtensions).GetMethod(nameof(EnumExtensions.FromDisplayString));
            Assert.IsNotNull(fromDisplayString, $"{nameof(EnumExtensions.FromDisplayString)} must exist.");
            var parseForType = fromDisplayString.MakeGenericMethod(enumType);

            foreach (var value in Enum.GetValues(enumType))
            {
                var display = ((Enum)value).ToDisplayString();

                Assert.AreEqual(value, parseForType.Invoke(null, new object[] { display }), $"{enumType.Name}.{value}");
            }
        }

        [Test]
        public void ToDisplayString_SplitsCamelCaseNamesWithSpaces()
        {
            Assert.AreEqual("Fire And Iron", GameMode.FireAndIron.ToDisplayString());
            Assert.AreEqual("Extra Large", MapSizePreset.ExtraLarge.ToDisplayString());
            Assert.AreEqual("Custom Random", MapType.CustomRandom.ToDisplayString());
            Assert.AreEqual("Direct IP", ConnectionMode.DirectIP.ToDisplayString());
        }
    }
}
