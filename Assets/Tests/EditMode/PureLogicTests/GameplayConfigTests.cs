using System.Collections.Generic;
using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class GameplayConfigTests
    {
        public static IEnumerable<TestCaseData> GameModeConfigs()
        {
            var modes = ServerGameplayConfigComponent.Default.GameModeConfigs;
            yield return new TestCaseData("GameModeConfigs.Standard", modes.Standard);
            yield return new TestCaseData("GameModeConfigs.Pro", modes.Pro);
            yield return new TestCaseData("GameModeConfigs.FireAndIron", modes.FireAndIron);
            yield return new TestCaseData("GameModeConfigs.QuickDeath", modes.QuickDeath);
            yield return new TestCaseData("MatchConfigComponent.Default.GameModeConfig", MatchConfigComponent.Default.GameModeConfig);
        }

        [TestCaseSource(nameof(GameModeConfigs))]
        public void GameModeConfig_DefaultsArePlayable(string configName, GameModeConfig config)
        {
            Assert.Greater((int)config.Lives, 0, $"{configName}: Lives");
            Assert.GreaterOrEqual((int)config.Ammo, 1, $"{configName}: Ammo");
            Assert.GreaterOrEqual((int)config.AmmoInBonus, 1, $"{configName}: AmmoInBonus");
            Assert.Greater(config.MaxBonusesOnScene, 0, $"{configName}: MaxBonusesOnScene");
            Assert.Greater(config.BonusSpawnDelay, 0f, $"{configName}: BonusSpawnDelay");
            Assert.GreaterOrEqual(config.BonusSpawnDelayRandom, 0f, $"{configName}: BonusSpawnDelayRandom");
            Assert.GreaterOrEqual(config.InvulnerabilityTime, 0, $"{configName}: InvulnerabilityTime");
            Assert.That(config.AmmoChance, Is.InRange(0f, 1f), $"{configName}: AmmoChance");
        }

        [TestCase(-1f, BotSkill.Easy)]
        [TestCase(0f, BotSkill.Normal)]
        [TestCase(1f, BotSkill.Hard)]
        public void BotAiConfig_AfterTheBotSkillShift_StaysPlayable(float skillFactor, BotSkill skill)
        {
            var aiConfig = ServerGameplayConfigComponent.Default.BotAiConfig;

            // Same shift as ServerLevelLoadSystem.OnUpdate applies for the bot skill.
            aiConfig.AiSpeed += skillFactor * aiConfig.AiSpeedSkillFactor;
            aiConfig.EscapeChance += skillFactor * aiConfig.EscapeChanceSkillFactor;
            aiConfig.StrafeChance += skillFactor * aiConfig.StrafeChanceSkillFactor;
            aiConfig.AttackChance += skillFactor * aiConfig.AttackChanceSkillFactor;
            aiConfig.MoveStepDelay += skillFactor * aiConfig.MoveStepDelaySkillFactor;

            Assert.Greater(aiConfig.AiSpeed, 0f, $"{skill}: AiSpeed");
            Assert.Greater(aiConfig.MoveStepDelay, 0f, $"{skill}: MoveStepDelay");
            Assert.That(aiConfig.AttackChance, Is.InRange(0f, 1f), $"{skill}: AttackChance");
            Assert.That(aiConfig.EscapeChance, Is.InRange(0f, 1f), $"{skill}: EscapeChance");
            Assert.That(aiConfig.StrafeChance, Is.InRange(0f, 1f), $"{skill}: StrafeChance");
        }
    }
}
