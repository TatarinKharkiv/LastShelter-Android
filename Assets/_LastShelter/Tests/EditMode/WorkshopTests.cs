using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace LastShelter.Tests
{
    public sealed class WorkshopTests
    {
        private string directory;
        [SetUp] public void Setup() { directory = Path.Combine(Path.GetTempPath(), "LastShelterWorkshop", Guid.NewGuid().ToString("N")); }
        [TearDown] public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        private static ItemCatalog Items() => new ItemCatalog(new[] {
            new ItemDefinition("wood", "Дерево", 100, 250), new ItemDefinition("stone", "Камень", 100, 500),
            new ItemDefinition("scrap", "Лом", 100, 400), new ItemDefinition("axe", "Топор", 1, 1200), new ItemDefinition("pickaxe", "Кирка", 1, 1800) });
        private static InventoryState Initial()
        {
            var s = new InventoryState { worldId = "workshop-test" };
            s.containers.Add(new ContainerState { id = "player", slotLimit = 12, weightLimitGrams = 15000,
                stacks = new List<ItemStack> { new ItemStack { instanceId = "tool", itemId = "axe", count = 1, durability = 50 } } });
            s.containers.Add(new ContainerState { id = "storage", slotLimit = 40, weightLimitGrams = 100000,
                stacks = new List<ItemStack> { new ItemStack { instanceId = "wood", itemId = "wood", count = 40 },
                    new ItemStack { instanceId = "stone", itemId = "stone", count = 40 }, new ItemStack { instanceId = "scrap", itemId = "scrap", count = 20 } } });
            s.survival.buildings.Add(new BuildingState { id = "foundation", definitionId = "foundation", gridX = 3, health = 300 });
            s.survival.buildings.Add(new BuildingState { id = "bench", definitionId = "workbench", gridX = 3, health = 200 });
            return s;
        }
        private InventoryEngine Engine(InventoryState initial = null) => new InventoryEngine(initial ?? Initial(), Items(), new FileInventoryStore(directory, new CompressedJsonCodec()));
        private static InventoryCommand C(InventoryAction action = InventoryAction.UpgradeStorage, int count = 1, double time = 1, float x = 1) => new InventoryCommand {
            operationId = Guid.NewGuid().ToString("N"), action = action, sourceId = "player", count = count, activeSeconds = time,
            playerX = x, playerY = .2f, playerZ = 0, entityId = "bench", targetId = "tool" };
        [Test] public void StorageUpgradePersistsCapacityAndRetryDoesNotExpandAgain()
        {
            var c = C(); using (var e = Engine()) { e.Execute(c); e.Execute(c); }
            using (var e = Engine()) {
                e.Execute(c); var s = e.CaptureState(); Assert.AreEqual(2, s.survival.storageLevel); Assert.AreEqual(1, s.revision);
                Assert.AreEqual(60, s.containers[1].slotLimit); Assert.AreEqual(150000, s.containers[1].weightLimitGrams);
                Assert.AreEqual(28, s.containers[1].stacks.Single(i => i.itemId == "wood").count);
            }
        }
        [Test] public void StorageRejectsStaleLevelMaximumAndDistance()
        {
            using (var e = Engine()) {
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(x: 10)));
                e.Execute(C()); Assert.Throws<InvalidOperationException>(() => e.Execute(C(time: 2)));
                e.Execute(C(count: 2, time: 2)); Assert.Throws<InvalidOperationException>(() => e.Execute(C(count: 3, time: 3)));
                Assert.AreEqual(80, e.CaptureState().containers[1].slotLimit); Assert.AreEqual(2, e.CaptureState().revision);
            }
        }
        [Test] public void MissingUpgradeIngredientDoesNotSpendOrExpand()
        {
            var s = Initial(); s.containers[1].stacks.RemoveAll(i => i.itemId == "scrap");
            using (var e = Engine(s)) {
                Assert.Throws<InvalidOperationException>(() => e.Execute(C())); var saved = e.CaptureState();
                Assert.AreEqual(40, saved.containers[1].stacks.Single(i => i.itemId == "wood").count); Assert.AreEqual(40, saved.containers[1].slotLimit);
                Assert.AreEqual(1, saved.survival.storageLevel); Assert.AreEqual(0, saved.revision);
            }
        }
        [Test] public void RepairToolPersistsIdentityAndDoesNotSpendTwice()
        {
            var c = C(InventoryAction.RepairTool, 50, x: 4);
            using (var e = Engine()) { e.Execute(c); e.Execute(c); }
            using (var e = Engine()) {
                e.Execute(c); var s = e.CaptureState(); Assert.AreEqual("tool", s.containers[0].stacks.Single().instanceId);
                Assert.AreEqual(100, s.containers[0].stacks.Single().durability);
                Assert.AreEqual(38, s.containers[1].stacks.Single(i => i.itemId == "wood").count);
                Assert.AreEqual(38, s.containers[1].stacks.Single(i => i.itemId == "stone").count);
            }
        }
        [Test] public void RepairRequiresBenchProximityAndExpectedDurability()
        {
            var rules = new InventoryRules(Items()); var s = Initial();
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, C(InventoryAction.RepairTool, 50), "far"));
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, C(InventoryAction.RepairTool, 49, x: 4), "stale"));
            s.survival.buildings.RemoveAll(b => b.id == "bench");
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, C(InventoryAction.RepairTool, 50, x: 4), "missing"));
        }
        [Test] public void ForgedCapacityChangeWithoutMatchingLevelIsRejected()
        {
            var rules = new InventoryRules(Items()); var s = Initial(); var change = rules.Plan(s, C(), "upgrade");
            change.survivalReplacement.storageLevel = 1;
            Assert.Throws<InvalidOperationException>(() => rules.Apply(s, change));
            change = rules.Plan(s, C(), "upgrade"); change.replacements.Single(c => c.id == "storage").slotLimit++;
            Assert.Throws<InvalidOperationException>(() => rules.Apply(s, change));
        }
        [Test] public void VersionSevenMigrationPreservesBaseAndStorageCapacity()
        {
            var s = Initial(); s.schemaVersion = 7; s.survival.storageLevel = 0; s.survival.buildings[0].level = 3; s.survival.buildings[0].health = 1100;
            using (var store = new FileInventoryStore(directory, new CompressedJsonCodec())) store.SaveSnapshot(s);
            using (var e = Engine()) {
                var saved = e.CaptureState(); Assert.AreEqual(8, saved.schemaVersion); Assert.AreEqual(1, saved.survival.storageLevel);
                Assert.AreEqual(3, saved.survival.buildings[0].level); Assert.AreEqual(1100, saved.survival.buildings[0].health); Assert.AreEqual(40, saved.containers[1].slotLimit);
            }
        }
        [Test] public void FailedDiskWriteDoesNotExpandOrRepair()
        {
            using (var e = new InventoryEngine(Initial(), Items(), new FailingStore())) {
                Assert.Throws<IOException>(() => e.Execute(C())); Assert.Throws<IOException>(() => e.Execute(C(InventoryAction.RepairTool, 50, x: 4)));
                var s = e.CaptureState(); Assert.AreEqual(40, s.containers[1].slotLimit); Assert.AreEqual(1, s.survival.storageLevel);
                Assert.AreEqual(50, s.containers[0].stacks.Single().durability); Assert.AreEqual(0, s.revision);
            }
        }
        [Test] public void LegacyJournalReplaysThenNewStorageUpgradeSurvivesReload()
        {
            var s = Initial(); var c = C(); c.action = InventoryAction.Checkpoint;
            var change = new InventoryRules(Items()).Plan(s, c, "old-checkpoint");
            change.schemaVersion = 7; s.schemaVersion = 7;
            using (var store = new FileInventoryStore(directory, new CompressedJsonCodec())) { store.SaveSnapshot(s); store.Append(change); }
            using (var e = Engine()) { Assert.AreEqual(1, e.CaptureState().revision); e.Execute(C(time: 2)); }
            using (var e = Engine()) { Assert.AreEqual(2, e.CaptureState().survival.storageLevel); Assert.AreEqual(60, e.CaptureState().containers[1].slotLimit); }
        }
        [Test] public void WorkshopRejectsRaidDownedPlayerAndMissingRepairIngredient()
        {
            var rules = new InventoryRules(Items()); var s = Initial(); s.survival.raid.active = true;
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, C(), "raid"));
            s = Initial(); s.survival.combat.health = 0;
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, C(InventoryAction.RepairTool, 50, x: 4), "down"));
            s = Initial(); s.containers[1].stacks.RemoveAll(i => i.itemId == "stone");
            using (var e = Engine(s)) {
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(InventoryAction.RepairTool, 50, x: 4)));
                Assert.AreEqual(50, e.CaptureState().containers[0].stacks.Single().durability);
                Assert.AreEqual(40, e.CaptureState().containers[1].stacks.Single(i => i.itemId == "wood").count);
            }
        }
        private sealed class FailingStore : IInventoryStore
        {
            public InventoryState Load(InventoryState initial, InventoryRules rules) { rules.Validate(initial); return initial.Copy(); }
            public void Append(InventoryEvent change) { throw new IOException("Имитация отказа диска."); }
            public void SaveSnapshot(InventoryState state) { }
            public void Dispose() { }
        }
    }
}
