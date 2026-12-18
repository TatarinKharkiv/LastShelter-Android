using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace LastShelter.Tests
{
    public sealed class DoorTests
    {
        private string directory;
        [SetUp] public void Setup() { directory = Path.Combine(Path.GetTempPath(), "LastShelterDoors", Guid.NewGuid().ToString("N")); }
        [TearDown] public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        private static ItemCatalog Items() => new ItemCatalog(new[] {
            new ItemDefinition("wood", "Дерево", 100, 250), new ItemDefinition("stone", "Камень", 100, 500),
            new ItemDefinition("scrap", "Лом", 100, 400), new ItemDefinition("axe", "Топор", 1, 1200),
            new ItemDefinition("pickaxe", "Кирка", 1, 1800) });
        private static InventoryState Initial(bool open = false)
        {
            var s = new InventoryState { worldId = "door-test" };
            s.containers.Add(new ContainerState { id = "player", slotLimit = 20, weightLimitGrams = 100000 });
            s.containers.Add(new ContainerState { id = "storage", slotLimit = 20, weightLimitGrams = 100000,
                stacks = new List<ItemStack> {
                    new ItemStack { instanceId = "wood", itemId = "wood", count = 40 },
                    new ItemStack { instanceId = "stone", itemId = "stone", count = 40 } } });
            s.survival.buildings.Add(new BuildingState { id = "foundation", definitionId = "foundation", gridX = 3, health = 300 });
            s.survival.buildings.Add(new BuildingState { id = "door", definitionId = "door", gridX = 3, health = 160, isOpen = open });
            return s;
        }
        private InventoryEngine Engine(InventoryState initial = null) => new InventoryEngine(initial ?? Initial(), Items(),
            new FileInventoryStore(directory, new CompressedJsonCodec()), GameplayCatalog.CreateDefault());
        private static InventoryCommand C(bool open = true, double time = 1, float x = 6, float z = -2) => new InventoryCommand {
            operationId = Guid.NewGuid().ToString("N"), action = InventoryAction.SetDoor, sourceId = "player", entityId = "door",
            definitionId = open ? "closed" : "open", count = open ? 1 : 0, activeSeconds = time, playerX = x, playerY = .2f, playerZ = z };
        private static BuildingState Door(InventoryState s) => s.survival.buildings.Single(b => b.id == "door");

        [Test] public void OpenPersistsAndRetryAfterReloadDoesNotToggle()
        {
            var c = C(); using (var e = Engine()) { e.Execute(c); e.Execute(c); }
            using (var e = Engine()) { e.Execute(c); Assert.IsTrue(Door(e.CaptureState()).isOpen); Assert.AreEqual(1, e.CaptureState().revision); }
        }
        [Test] public void StaleExpectedStateCannotCloseDoor()
        {
            using (var e = Engine()) {
                e.Execute(C()); Assert.Throws<InvalidOperationException>(() => e.Execute(C(time: 2)));
                Assert.IsTrue(Door(e.CaptureState()).isOpen); Assert.AreEqual(1, e.CaptureState().revision);
            }
        }
        [Test] public void ClosingRequiresEmptyPassageAndThenPersists()
        {
            using (var e = Engine(Initial(true))) {
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(false, x: 6, z: 0)));
                Assert.IsTrue(Door(e.CaptureState()).isOpen);
                e.Execute(C(false));
            }
            using (var e = Engine()) Assert.IsFalse(Door(e.CaptureState()).isOpen);
        }
        [Test] public void EnemyInPassagePreventsClosing()
        {
            var s = Initial(true); s.survival.combat.enemies.Add(new EnemyState { id = "enemy", health = 60, x = 6, z = 0 });
            using (var e = Engine(s)) {
                Assert.Throws<InvalidOperationException>(() => e.Execute(C(false)));
                Assert.AreEqual(0, e.CaptureState().revision); Assert.IsTrue(Door(e.CaptureState()).isOpen);
            }
        }
        [Test] public void DoorRequiresProximityAndAlivePlayerOutsideRaid()
        {
            var rules = new InventoryRules(Items());
            Assert.Throws<InvalidOperationException>(() => rules.Plan(Initial(), C(x: 0), "far"));
            var s = Initial(); s.survival.combat.health = 0;
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, C(), "down"));
            s = Initial(); s.survival.raid.active = true;
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, C(), "raid"));
        }
        [Test] public void OpenDoorDoesNotBlockAndClosedDoorBlocksBothRotations()
        {
            var s = Initial(); Assert.IsNotNull(DoorRules.Blocking(s.survival, 6, -3, 6, 3));
            Door(s).isOpen = true; Assert.IsNull(DoorRules.Blocking(s.survival, 6, -3, 6, 3));
            Door(s).isOpen = false; Door(s).rotation = 1;
            Assert.IsNotNull(DoorRules.Blocking(s.survival, 3, 0, 9, 0));
        }
        [Test] public void ClosedDoorTakesEnemyDamageButOpenDoorAllowsMovement()
        {
            var rules = new InventoryRules(Items());
            var s = Initial(); s.survival.combat.enemies.Add(new EnemyState { id = "enemy", health = 60, x = 6, z = .5f });
            var tick = C(); tick.action = InventoryAction.CombatTick;
            var change = rules.Plan(s, tick, "closed-tick");
            Assert.AreEqual(148, change.survivalReplacement.buildings.Single(b => b.id == "door").health);
            Door(s).isOpen = true; change = rules.Plan(s, tick, "open-tick");
            Assert.AreEqual(160, change.survivalReplacement.buildings.Single(b => b.id == "door").health);
            Assert.Less(change.survivalReplacement.combat.enemies.Single().z, .5f);
        }
        [Test] public void PlayerCannotAttackThroughClosedDoor()
        {
            var s = Initial(); s.survival.combat.enemies.Add(new EnemyState { id = "enemy", health = 60, x = 6, z = 1 });
            var c = C(z: -1); c.action = InventoryAction.Attack;
            var rules = new InventoryRules(Items());
            Assert.Throws<InvalidOperationException>(() => rules.Plan(s, c, "blocked"));
            Door(s).isOpen = true;
            Assert.AreEqual(46, rules.Plan(s, c, "open").survivalReplacement.combat.enemies.Single().health);
        }
        [Test] public void WallAndDoorCannotShareCellAndDoorRequiresFoundation()
        {
            var s = Initial(); var config = GameplayCatalog.CreateDefault(); s.survival.playerX = 6; s.survival.playerZ = -2;
            Assert.IsNotEmpty(SurvivalRules.PlacementError(s.survival, config, "wall", 3, 0, 0));
            s.survival.buildings.RemoveAll(b => b.definitionId == "door");
            s.survival.buildings.Add(new BuildingState { id = "wall", definitionId = "wall", gridX = 3, health = 200 });
            Assert.IsNotEmpty(SurvivalRules.PlacementError(s.survival, config, "door", 3, 0, 0));
            s.survival.buildings.Clear();
            Assert.IsNotEmpty(SurvivalRules.PlacementError(s.survival, config, "door", 3, 0, 0));
        }
        [Test] public void DoorBuildSpendsMaterialsAndFoundationCannotBeRemoved()
        {
            var s = Initial(); s.survival.buildings.RemoveAll(b => b.definitionId == "door");
            using (var e = Engine(s)) {
                var c = C(); c.action = InventoryAction.Build; c.definitionId = "door"; c.gridX = 3; e.Execute(c);
                Assert.AreEqual(34, e.CaptureState().containers.Single(b => b.id == "storage").stacks.Single(i => i.itemId == "wood").count);
                c = C(time: 2); c.action = InventoryAction.Dismantle; c.entityId = "foundation";
                Assert.Throws<InvalidOperationException>(() => e.Execute(c));
            }
        }
        [Test] public void UpgradingOpenDoorPreservesOpenStateAndUsesTierHealth()
        {
            using (var e = Engine(Initial(true))) {
                var c = C(); c.action = InventoryAction.UpgradeBuilding; c.count = 1; e.Execute(c);
                Assert.AreEqual(320, Door(e.CaptureState()).health); Assert.AreEqual(2, Door(e.CaptureState()).level);
                Assert.IsTrue(Door(e.CaptureState()).isOpen);
            }
        }
        [Test] public void FailedDiskWriteDoesNotOpenDoor()
        {
            using (var e = new InventoryEngine(Initial(), Items(), new FailingStore())) {
                Assert.Throws<IOException>(() => e.Execute(C())); Assert.IsFalse(Door(e.CaptureState()).isOpen); Assert.AreEqual(0, e.CaptureState().revision);
            }
        }
        [Test] public void VersionSixSnapshotAndJournalPreserveImprovedBase()
        {
            var s = Initial(); s.survival.buildings.RemoveAll(b => b.definitionId == "door");
            s.survival.buildings[0].level = 3; s.survival.buildings[0].health = 1150;
            var c = C(); c.action = InventoryAction.Checkpoint;
            var change = new InventoryRules(Items()).Plan(s, c, "old-checkpoint");
            change.schemaVersion = 6; s.schemaVersion = 6;
            using (var store = new FileInventoryStore(directory, new CompressedJsonCodec())) { store.SaveSnapshot(s); store.Append(change); }
            using (var e = Engine()) {
                var loaded = e.CaptureState(); Assert.AreEqual(8, loaded.schemaVersion); Assert.AreEqual(1, loaded.revision);
                Assert.AreEqual(3, loaded.survival.buildings.Single().level); Assert.AreEqual(1150, loaded.survival.buildings.Single().health);
                Assert.IsFalse(loaded.survival.buildings.Single().isOpen);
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
