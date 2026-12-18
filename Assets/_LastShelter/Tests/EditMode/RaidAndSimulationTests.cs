using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace LastShelter.Tests
{
    public sealed class RaidAndSimulationTests
    {
        private string directory;
        [SetUp] public void Setup() { directory = Path.Combine(Path.GetTempPath(), "LastShelterRaid", Guid.NewGuid().ToString("N")); }
        [TearDown] public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        private static ItemCatalog Items() => new ItemCatalog(new[] { new ItemDefinition("wood", "Дерево", 20, 250),
            new ItemDefinition("stone", "Камень", 20, 500), new ItemDefinition("scrap", "Лом", 10, 400),
            new ItemDefinition("axe", "Топор", 1, 1200), new ItemDefinition("pickaxe", "Кирка", 1, 1800) });
        private static InventoryState Initial() => new InventoryState
        { worldId = "raid-test", containers = new List<ContainerState> { new ContainerState { id = "player", slotLimit = 12, weightLimitGrams = 15000 } } };
        private InventoryEngine Engine() => new InventoryEngine(Initial(), Items(), new FileInventoryStore(directory, new CompressedJsonCodec()), GameplayCatalog.CreateDefault());
        private static InventoryCommand C(InventoryAction action, double time = 1, float x = 0, float z = -2, string id = null) => new InventoryCommand
        { operationId = id ?? Guid.NewGuid().ToString("N"), action = action, sourceId = "player", activeSeconds = time, playerX = x, playerY = .2f, playerZ = z };
        [Test] public void TwentySimulationStepsDoNotCreateTwentyDiskEvents()
        {
            using (var e = Engine())
            {
                for (int i = 1; i <= 20; i++) e.Execute(C(InventoryAction.CombatTick, i * .2));
                Assert.AreEqual(0, e.CaptureState().revision);
                Assert.AreEqual(0, Directory.GetFiles(Path.Combine(directory, "journal"), "*.event").Length);
                e.SaveSnapshot(); Assert.AreEqual(1, e.CaptureState().revision);
            }
            using (var e = Engine()) Assert.AreEqual(4, e.CaptureState().survival.activeSeconds);
        }
        [Test] public void CrashBeforeCheckpointLosesOnlyVolatileState()
        {
            using (var e = Engine()) { e.Execute(C(InventoryAction.Checkpoint, 1)); e.Execute(C(InventoryAction.CombatTick, 2)); }
            using (var e = Engine()) Assert.AreEqual(1, e.CaptureState().survival.activeSeconds);
        }
        [Test] public void OrdinaryInventoryEventPersistsSimulationChanges()
        {
            using (var e = Engine())
            { e.Execute(C(InventoryAction.CombatTick, 2)); e.Execute(C(InventoryAction.Sort)); }
            using (var e = Engine()) Assert.AreEqual(2, e.CaptureState().survival.activeSeconds);
        }
        [Test] public void CargoCheckpointPersistsAndCannotBeCollectedTwice()
        {
            using (var e = Engine())
            { e.Execute(C(InventoryAction.StartRaid)); e.Execute(C(InventoryAction.RaidCheckpoint, 2, 23, -12)); }
            using (var e = Engine())
            {
                Assert.AreEqual(1, e.CaptureState().survival.raid.pendingCargo);
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(InventoryAction.RaidCheckpoint, 3, 23, -12)));
            }
        }
        [Test] public void ExtractionRequiresFiveSecondsThenReturnsHome()
        {
            using (var e = Engine())
            {
                e.Execute(C(InventoryAction.StartRaid)); e.Execute(C(InventoryAction.RaidCheckpoint, 2, 23, -12));
                e.Execute(C(InventoryAction.Evacuate, 3, 18, -20));
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(InventoryAction.Evacuate, 4, 18, -20)));
                e.Execute(C(InventoryAction.Evacuate, 8, 18, -20));
                var s = e.CaptureState(); Assert.IsFalse(s.survival.raid.active); Assert.AreEqual(1, s.survival.raid.completions);
                Assert.AreEqual(-2, s.survival.playerZ); Assert.AreEqual(0, s.survival.combat.enemies.Count);
            }
        }
        [Test] public void LeavingExtractionZoneResetsCountdown()
        {
            using (var e = Engine())
            {
                e.Execute(C(InventoryAction.StartRaid)); e.Execute(C(InventoryAction.RaidCheckpoint, 2, 23, -12));
                e.Execute(C(InventoryAction.Evacuate, 3, 18, -20)); e.Execute(C(InventoryAction.CombatTick, 4, 23, -20));
                Assert.AreEqual(0, e.CaptureState().survival.raid.extractAt);
            }
        }
        [Test] public void AbortedRaidKeepsCargoButRewardIsIssuedOnce()
        {
            using (var e = Engine())
            {
                e.Execute(C(InventoryAction.StartRaid)); e.Execute(C(InventoryAction.RaidCheckpoint, 2, 23, -12));
                e.Execute(C(InventoryAction.AbortRaid, 3, 23, -12));
                var reward = C(InventoryAction.ClaimReward, 4, id: "reward"); e.Execute(reward); e.Execute(reward);
                Assert.AreEqual(5, e.CaptureState().containers[0].stacks[0].count);
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(InventoryAction.ClaimReward, 5)));
            }
        }
        [Test] public void NavigationRoutesAroundStarterHouseWall()
        {
            var w = WorldFactory.Create(); w.playerX = 0; w.playerZ = 0;
            var navigation = new NavigationField(w);
            float x = 0, z = 6;
            for (int i = 0; i < 30; i++)
            {
                navigation.Next(x, z, out float nx, out float nz);
                Assert.IsFalse(NavigationField.StaticBlocked(nx, nz, w)); x = nx; z = nz;
            }
            Assert.Less(Math.Abs(x) + Math.Abs(z), 1);
        }
    }
}
