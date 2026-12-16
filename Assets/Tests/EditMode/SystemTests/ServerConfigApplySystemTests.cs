using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Entities;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Session settings of ServerConfigApplySystem: a MatchConfigOverride replaces the match choices of
    // the baked settings and is consumed; without one the baked choices stay.
    public class ServerConfigApplySystemTests
    {
        private SystemTestWorld _test;

        [SetUp]
        public void SetUp()
        {
            _test = new SystemTestWorld(typeof(ServerConfigApplySystem));
            _test.CreateSingleton(new ServerSettingsComponent
            {
                DefaultMatchConfig = MatchConfigComponent.Default,
                DefaultGameplayConfig = ServerGameplayConfigComponent.Default
            });
        }

        [TearDown]
        public void TearDown()
        {
            _test?.Dispose();
        }

        private MatchConfigComponent MatchConfig =>
            _test.GetSingleton<ServerSettingsComponent>().DefaultMatchConfig;

        [Test]
        public void Override_ReplacesTheMatchChoicesAndIsConsumed()
        {
            var overrideEntity = _test.EntityManager.CreateEntity(typeof(ServerConfigOverride));
            _test.EntityManager.SetComponentData(overrideEntity, new ServerConfigOverride
            {
                MapType = MapType.LargeCave,
                CustomMap = CustomMap.Skull,
                MapTheme = MapTheme.Cave,
                GameMode = GameMode.QuickDeath,
                BotSkill = BotSkill.Hard,
                BotCount = 4,
                RoundsToWin = 7
            });

            _test.Tick();

            var matchConfig = MatchConfig;
            Assert.AreEqual(MapType.LargeCave, matchConfig.MapType);
            Assert.AreEqual(CustomMap.Skull, matchConfig.CustomMap);
            Assert.AreEqual(MapTheme.Cave, matchConfig.MapTheme);
            Assert.AreEqual(GameMode.QuickDeath, matchConfig.GameMode);
            Assert.AreEqual(BotSkill.Hard, matchConfig.BotSkill);
            Assert.AreEqual(4, matchConfig.BotCount);
            Assert.AreEqual(7, matchConfig.RoundsToWin);
            Assert.IsFalse(_test.EntityManager.Exists(overrideEntity));

            var gameplayConfig = _test.GetSingleton<ServerSettingsComponent>().DefaultGameplayConfig;
            Assert.AreEqual(ServerGameplayConfigComponent.Default.BotAiConfig.AiSpeed, gameplayConfig.BotAiConfig.AiSpeed,
                "The override does not touch the server-only tunables.");
        }

        [Test]
        public void WithoutOverride_KeepsTheBakedChoices()
        {
            _test.Tick();

            var matchConfig = MatchConfig;
            Assert.AreEqual(MatchConfigComponent.Default.MapType, matchConfig.MapType);
            Assert.AreEqual(MatchConfigComponent.Default.GameMode, matchConfig.GameMode);
            Assert.AreEqual(MatchConfigComponent.Default.BotSkill, matchConfig.BotSkill);
            Assert.AreEqual(MatchConfigComponent.Default.BotCount, matchConfig.BotCount);
            Assert.AreEqual(MatchConfigComponent.Default.RoundsToWin, matchConfig.RoundsToWin);
        }
    }
}
