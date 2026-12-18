using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace LastShelter.Tests
{
    public sealed class BaseBuildingTests
    {
        private string directory;
        [SetUp] public void Setup() { directory = Path.Combine(Path.GetTempPath(), "LastShelterBase", Guid.NewGuid().ToString("N")); }
        [TearDown] public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        private static ItemCatalog Items() => new ItemCatalog(new[] {
            new ItemDefinition("wood", "Дерево", 100, 250), new ItemDefinition("stone", "Камень", 100, 500),
            new ItemDefinition("scrap", "Лом", 100, 400), new ItemDefinition("axe", "Топор", 1, 1200),
            new ItemDefinition("pickaxe", "Кирка", 1, 1800) });
        private static InventoryState Initial(int level = 1, int health = 250)
        {
            var s = new InventoryState { worldId = "base-test" };
            s.containers.Add(new ContainerState { id = "player", slotLimit = 20, weightLimitGrams = 100000 });
            s.containers.Add(new ContainerState { id = "storage", slotLimit = 20, weightLimitGrams = 100000,
                stacks = new List<ItemStack> {
                    new ItemStack { instanceId = "wood", itemId = "wood", count = 40 },
                    new ItemStack { instanceId = "stone", itemId = "stone", count = 40 },
                    new ItemStack { instanceId = "scrap", itemId = "scrap", count = 20 } } });
            s.survival.buildings.Add(new BuildingState { id = "foundation", definitionId = "foundation", gridX = 3, gridZ = 0, level = level, health = health });
            return s;
        }
        private InventoryEngine Engine(InventoryState initial = null) => new InventoryEngine(initial ?? Initial(), Items(),
            new FileInventoryStore(directory, new CompressedJsonCodec()), GameplayCatalog.CreateDefault());
        private static InventoryCommand C(InventoryAction action = InventoryAction.UpgradeBuilding, int level = 1, double time = 1, float x = 3, float z = 0) =>
            new InventoryCommand { operationId = Guid.NewGuid().ToString("N"), action = action, sourceId = "player", entityId = "foundation",
                count = level, activeSeconds = time, playerX = x, playerY = .2f, playerZ = z };
        private static int Count(InventoryState s, string container, string item) => s.containers.Single(c => c.id == container).stacks.Where(i => i.itemId == item).Sum(i => i.count);

        [Test] public void UpgradePersistsAndRetryAfterReloadDoesNotSpendAgain()
        {
            var command = C();
            using (var e = Engine()) { e.Execute(command); e.Execute(command); Assert.AreEqual(1, e.CaptureState().revision); }
            using (var e = Engine()) {
                e.Execute(command); var s = e.CaptureState(); var b = s.survival.buildings.Single();
                Assert.AreEqual(2, b.level); Assert.AreEqual(550, b.health); Assert.AreEqual(1, s.revision);
                Assert.AreEqual(36, Count(s, "storage", "wood")); Assert.AreEqual(30, Count(s, "storage", "stone"));
            }
        }
        [Test] public void UpgradePreservesIdentityPlacementAndAbsoluteDamage()
        {
            using (var e = Engine()) {
                e.Execute(C()); e.Execute(C(level: 2, time: 2));
                var b = e.CaptureState().survival.buildings.Single();
                Assert.AreEqual("foundation", b.id); Assert.AreEqual(3, b.gridX); Assert.AreEqual(0, b.gridZ);
                Assert.AreEqual(3, b.level); Assert.AreEqual(1150, b.health);
            }
        }
        [Test] public void StaleExpectedLevelCannotUpgradeTwice()
        {
            using (var e = Engine()) {
                e.Execute(C()); Assert.Throws<InvalidOperationException>(() => e.Execute(C(time: 2)));
                Assert.AreEqual(2, e.CaptureState().survival.buildings.Single().level); Assert.AreEqual(1, e.CaptureState().revision);
            }
        }
        [Test] public void MissingMaterialLeavesBuildingAndAllIngredientsUntouched()
        {
            var initial = Initial(); initial.containers[1].stacks.Single(s => s.itemId == "stone").count = 9;
            using (var e = Engine(initial)) {
                Assert.Throws<InvalidOperationException>(() => e.Execute(C())); var s = e.CaptureState();
                Assert.AreEqual(40, Count(s, "storage", "wood")); Assert.AreEqual(9, Count(s, "storage", "stone"));
                Assert.AreEqual(1, s.survival.buildings.Single().level); Assert.AreEqual(250, s.survival.buildings.Single().health);
                Assert.AreEqual(0, Directory.GetFiles(Path.Combine(directory, "journal"), "*.event").Length);
            }
        }
        [Test] public void UpgradeCanCombineStorageAndBackpackMaterials()
        {
            var initial = Initial(); initial.containers[1].stacks.Single(s => s.itemId == "stone").count = 6;
            initial.containers[0].stacks.Add(new ItemStack { instanceId = "carried-stone", itemId = "stone", count = 4 });
            using (var e = Engine(initial)) {
                e.Execute(C()); var s = e.CaptureState(); Assert.AreEqual(2, s.survival.buildings.Single().level);
                Assert.AreEqual(0, Count(s, "storage", "stone")); Assert.AreEqual(0, Count(s, "player", "stone"));
                Assert.AreEqual(1, s.containers[0].version); Assert.AreEqual(1, s.containers[1].version);
            }
        }
        [Test] public void RemoteStorageCannotPayForUpgrade()
        {
            var initial = Initial(); initial.survival.buildings[0].gridX = 6;
            using (var e = Engine(initial)) {
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(x: 12)));
                Assert.AreEqual(40, Count(e.CaptureState(), "storage", "wood")); Assert.AreEqual(0, e.CaptureState().revision);
            }
        }
        [Test] public void UpgradeRequiresProximityAndAlivePlayerOutsideRaid()
        {
            using (var e = Engine()) Assert.Throws<InvalidOperationException>(() => e.Execute(C(x: 0)));
            var rules = new InventoryRules(Items());
            var s = Initial(); s.survival.combat.health = 0;
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, C(), "down"));
            s = Initial(); s.survival.raid.active = true;
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, C(), "raid"));
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, C(InventoryAction.Repair), "repair-in-raid"));
        }
        [Test] public void MaximumTierAndDestroyedBuildingRejectUpgrade()
        {
            var rules = new InventoryRules(Items());
            Assert.Throws<InvalidOperationException>(() => rules.Plan(Initial(3, 1200), C(level: 3), "maximum"));
            Assert.Throws<InvalidOperationException>(() => rules.Plan(Initial(1, 0), C(), "destroyed"));
        }
        [Test] public void RepairUsesTierMaximumAndInvestedMaterialCosts()
        {
            using (var e = Engine(Initial(2, 550))) {
                e.Execute(C(InventoryAction.Repair)); var s = e.CaptureState();
                Assert.AreEqual(600, s.survival.buildings.Single().health);
                Assert.AreEqual(39, Count(s, "storage", "wood")); Assert.AreEqual(39, Count(s, "storage", "stone"));
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(InventoryAction.Repair, time: 2)));
            }
        }
        [Test] public void DismantleRefundsHalfTotalInvestmentOnce()
        {
            var command = C(InventoryAction.Dismantle);
            using (var e = Engine(Initial(3, 1200))) {
                e.Execute(command); e.Execute(command); var s = e.CaptureState();
                Assert.IsEmpty(s.survival.buildings);
                Assert.AreEqual(4, Count(s, "player", "wood")); Assert.AreEqual(13, Count(s, "player", "stone"));
                Assert.AreEqual(2, Count(s, "player", "scrap"));
            }
        }
        [Test] public void UpgradedWallStillProtectsFoundationFromDismantle()
        {
            var initial = Initial(2, 600); initial.survival.buildings.Add(new BuildingState {
                id = "wall", definitionId = "wall", gridX = 3, gridZ = 0, level = 3, health = 800 });
            using (var e = Engine(initial)) {
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(InventoryAction.Dismantle)));
                Assert.AreEqual(2, e.CaptureState().survival.buildings.Count);
            }
        }
        [Test] public void LegacySnapshotAndJournalKeepHealthAndInitializeLevel()
        {
            var s = Initial(); var change = new InventoryRules(Items()).Plan(s, C(InventoryAction.Checkpoint), "legacy");
            s.schemaVersion = 5; s.survival.buildings[0].level = 0;
            change.schemaVersion = 5; change.survivalReplacement.buildings[0].level = 0;
            using (var store = new FileInventoryStore(directory, new CompressedJsonCodec())) { store.SaveSnapshot(s); store.Append(change); }
            using (var e = Engine()) {
                var loaded = e.CaptureState(); Assert.AreEqual(8, loaded.schemaVersion); Assert.AreEqual(1, loaded.revision);
                Assert.AreEqual(1, loaded.survival.buildings.Single().level); Assert.AreEqual(250, loaded.survival.buildings.Single().health);
                e.Execute(C(time: 2));
            }
            using (var e = Engine()) Assert.AreEqual(2, e.CaptureState().survival.buildings.Single().level);
        }
        [Test] public void InvalidTierIsNotSilentlyAcceptedInCurrentSchema()
        {
            var s = Initial(); s.survival.buildings[0].level = 0;
            Assert.Throws<InvalidOperationException>(() => new InventoryRules(Items()).Validate(s));
            s.survival.buildings[0].level = 4;
            Assert.Throws<InvalidOperationException>(() => new InventoryRules(Items()).Validate(s));
        }
        [Test] public void FailedDiskWriteDoesNotImproveOrSpend()
        {
            using (var e = new InventoryEngine(Initial(), Items(), new FailingStore())) {
                Assert.Throws<IOException>(() => e.Execute(C())); var s = e.CaptureState();
                Assert.AreEqual(0, s.revision); Assert.AreEqual(1, s.survival.buildings.Single().level);
                Assert.AreEqual(250, s.survival.buildings.Single().health); Assert.AreEqual(40, Count(s, "storage", "wood"));
            }
        }
        [Test] public void UpgradedWallTakesEnemyDamageAndCheckpointPersistsIt()
        {
            var initial = Initial(); initial.survival.buildings.Add(new BuildingState {
                id = "wall", definitionId = "wall", gridX = 3, gridZ = 0, level = 3, health = 800 });
            initial.survival.combat.enemies.Add(new EnemyState { id = "enemy", x = 6, z = .5f, health = 60 });
            using (var e = Engine(initial)) {
                e.Execute(C(InventoryAction.CombatTick, x: 6, z: -2));
                Assert.AreEqual(788, e.CaptureState().survival.buildings.Single(b => b.id == "wall").health);
                e.SaveSnapshot();
            }
            using (var e = Engine()) Assert.AreEqual(788, e.CaptureState().survival.buildings.Single(b => b.id == "wall").health);
        }
        [Test] public void DismantleWithoutRefundCapacityDoesNotRemoveBuilding()
        {
            var initial = Initial(3, 1200); initial.containers[0].weightLimitGrams = 0;
            using (var e = Engine(initial)) {
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(InventoryAction.Dismantle)));
                Assert.AreEqual(1, e.CaptureState().survival.buildings.Count); Assert.AreEqual(0, e.CaptureState().revision);
                Assert.IsEmpty(e.CaptureState().containers[0].stacks);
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
