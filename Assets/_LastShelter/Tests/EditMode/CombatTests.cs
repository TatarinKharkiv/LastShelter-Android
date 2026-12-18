using System;
using System.Linq;
using NUnit.Framework;

namespace LastShelter.Tests
{
    public sealed class CombatTests
    {
        private static InventoryState World() => new InventoryState
        { worldId = "combat", containers = { new ContainerState { id = "player", slotLimit = 12, weightLimitGrams = 15000 } } };
        private static InventoryCommand Command(InventoryAction action) => new InventoryCommand { action = action };
        private static void Run(InventoryState s, InventoryAction action, double elapsed = .25)
        {
            CombatRules.Plan(s, Command(action), elapsed,
                (c, id, n) => throw new InvalidOperationException("Нет расходника."),
                (c, id, n, d) => c.stacks.Add(new ItemStack { instanceId = Guid.NewGuid().ToString("N"), itemId = id, count = n }));
        }
        [Test] public void HordeSpawnsFourEnemiesAfterPreparation()
        {
            var s = World(); Run(s, InventoryAction.StartHorde); s.survival.activeSeconds = 8;
            Run(s, InventoryAction.CombatTick); Assert.AreEqual(4, s.survival.combat.enemies.Count); Assert.AreEqual(1, s.survival.combat.wave);
        }
        [Test] public void AttackCooldownPreventsRepeatedDamage()
        {
            var s = World(); s.survival.combat.enemies.Add(new EnemyState { id = "enemy", health = 60, z = -2 });
            Run(s, InventoryAction.Attack); Assert.AreEqual(46, s.survival.combat.enemies.Single().health);
            Assert.Throws<InvalidOperationException>(() => Run(s, InventoryAction.Attack));
        }
        [Test] public void DownedPlayerCannotRespawnBeforeDeadline()
        {
            var s = World(); s.survival.combat.health = 0; s.survival.combat.downUntil = 45;
            Assert.Throws<InvalidOperationException>(() => Run(s, InventoryAction.Respawn));
            s.survival.activeSeconds = 45; Run(s, InventoryAction.Respawn); Assert.AreEqual(100, s.survival.combat.health);
        }
        [Test] public void FinalWaveGrantsOnePendingReward()
        {
            var s = World(); s.survival.combat.hordeActive = true; s.survival.combat.wave = 3;
            s.survival.combat.nextWaveAt = 100;
            Run(s, InventoryAction.CombatTick); Run(s, InventoryAction.CombatTick);
            Assert.AreEqual(1, s.survival.combat.pendingRewards); Assert.AreEqual(1, s.survival.combat.victories);
            Run(s, InventoryAction.ClaimReward); Assert.Throws<InvalidOperationException>(() => Run(s, InventoryAction.ClaimReward));
        }
    }
}
