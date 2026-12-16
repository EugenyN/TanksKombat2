using NUnit.Framework;
using TanksKombat2.Shared;
using UnityEditor;
using UnityEngine;
using CollisionFlags = TanksKombat2.Shared.CollisionFlags;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class ColliderContractTests
    {
        private static ColliderAuthoring LoadColliderAuthoring(string prefabName)
        {
            var prefabPath = $"Assets/Prefabs/{prefabName}.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.IsNotNull(prefab, $"Prefab is missing: {prefabPath}");

            return prefab.GetComponentInChildren<ColliderAuthoring>(true);
        }

        [TestCase("Tank", CollisionFlags.Tank, CollisionFlags.Tank | CollisionFlags.Bullet, false)]
        [TestCase("Bullet", CollisionFlags.Bullet, CollisionFlags.None, false)]
        [TestCase("Bonus", CollisionFlags.Bonus, CollisionFlags.Tank | CollisionFlags.Bullet, true)]
        public void GameplayPrefab_ColliderMatchesTheContract(
            string prefabName, CollisionFlags belongsTo, CollisionFlags collidesWith, bool isTrigger)
        {
            var authoring = LoadColliderAuthoring(prefabName);

            Assert.IsNotNull(authoring, $"{prefabName}.prefab must have a {nameof(ColliderAuthoring)}.");
            Assert.AreEqual(belongsTo, authoring.BelongsTo, $"{prefabName}: BelongsTo");
            Assert.AreEqual(collidesWith, authoring.CollidesWith, $"{prefabName}: CollidesWith");
            Assert.AreEqual(isTrigger, authoring.IsTrigger, $"{prefabName}: IsTrigger");
        }

        [Test]
        public void WallPrefab_HasNoColliderAuthoring()
        {
            Assert.IsNull(LoadColliderAuthoring("Wall"), "Walls are level tiles, not entity colliders.");
        }
    }
}
