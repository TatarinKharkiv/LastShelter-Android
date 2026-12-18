using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace LastShelter.Tests
{
    public sealed class SurvivalTests
    {
        private string directory;
        private ItemCatalog items;
        [SetUp] public void Setup()
        {
            directory = Path.Combine(Path.GetTempPath(), "LastShelterSurvival", Guid.NewGuid().ToString("N"));
            items = new ItemCatalog(new[] { new ItemDefinition("wood", "Дерево", 20, 250), new ItemDefinition("stone", "Камень", 20, 500),
                new ItemDefinition("axe", "Топор", 1, 1200), new ItemDefinition("pickaxe", "Кирка", 1, 1800) });
        }
        [TearDown] public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        private InventoryState Initial() => new InventoryState
        {
            worldId = "survival-test", containers = new List<ContainerState>
            {
                new ContainerState { id = "player", slotLimit = 20, weightLimitGrams = 50000 },
                new ContainerState { id = "storage", slotLimit = 20, weightLimitGrams = 50000, stacks = new List<ItemStack>
                { new ItemStack { instanceId = "wood", itemId = "wood", count = 20 }, new ItemStack { instanceId = "stone", itemId = "stone", count = 20 } } }
            }
        };
        private InventoryEngine Engine(InventoryState state = null) => new InventoryEngine(state ?? Initial(), items,
            new FileInventoryStore(directory, new CompressedJsonCodec()), GameplayCatalog.CreateDefault());
        private InventoryCommand Command(InventoryAction action, string definition = "", string entity = "", double time = 1, float x = 0, float z = -2) => new InventoryCommand
        {
            operationId = Guid.NewGuid().ToString("N"), action = action, sourceId = "player", definitionId = definition, entityId = entity,
            activeSeconds = time, playerX = x, playerY = .2f, playerZ = z, gridX = 0, gridZ = -4
        };
        [Test] public void CraftSpendsStorageAndSurvivesRestartWithoutDuplication()
        {
            var c = Command(InventoryAction.Craft, "axe");
            using (var e = Engine()) e.Execute(c);
            using (var e = Engine())
            {
                e.Execute(c); var s = e.CaptureState();
                Assert.AreEqual(1, s.revision); Assert.AreEqual(100, s.containers[0].stacks.Single().durability);
                Assert.AreEqual(17, s.containers[1].stacks.Single(i => i.itemId == "wood").count);
                Assert.AreEqual(18, s.containers[1].stacks.Single(i => i.itemId == "stone").count);
            }
        }
        [Test] public void FailedCraftDoesNotSpendAnyIngredient()
        {
            var s = Initial(); s.containers[1].stacks.RemoveAll(i => i.itemId == "stone");
            using (var e = Engine(s))
            { Assert.Throws<InvalidOperationException>(() => e.Execute(Command(InventoryAction.Craft, "axe"))); Assert.AreEqual(20, e.CaptureState().containers[1].stacks[0].count); }
        }
        [Test] public void CraftOutputWithoutRoomDoesNotSpendIngredients()
        {
            var s = Initial(); s.containers[0].weightLimitGrams = 100;
            using (var e = Engine(s))
            { Assert.Throws<InvalidOperationException>(() => e.Execute(Command(InventoryAction.Craft, "axe"))); Assert.AreEqual(20, e.CaptureState().containers[1].stacks[0].count); }
        }
        [Test] public void HarvestRequiresToolAndDepletesDurabilityAtomically()
        {
            using (var e = Engine())
            {
                Assert.Throws<InvalidOperationException>(() => e.Execute(Command(InventoryAction.Harvest, entity: "tree-0", x: -10, z: -3)));
                e.Execute(Command(InventoryAction.Craft, "axe"));
                e.Execute(Command(InventoryAction.Harvest, entity: "tree-0", time: 2, x: -10, z: -3));
                var s = e.CaptureState(); Assert.AreEqual(9, s.survival.nodes[0].remaining);
                Assert.AreEqual(95, s.containers[0].stacks.Single(i => i.itemId == "axe").durability);
                Assert.AreEqual(3, s.containers[0].stacks.Single(i => i.itemId == "wood").count);
            }
        }
        [Test] public void HarvestCooldownPreventsRapidRepeatedLoot()
        {
            using (var e = Engine())
            {
                e.Execute(Command(InventoryAction.Craft, "axe"));
                e.Execute(Command(InventoryAction.Harvest, entity: "tree-0", time: 2, x: -10, z: -3));
                Assert.Throws<InvalidOperationException>(() => e.Execute(Command(InventoryAction.Harvest, entity: "tree-0", time: 2.1, x: -10, z: -3)));
                Assert.AreEqual(9, e.CaptureState().survival.nodes[0].remaining);
            }
        }
        [Test] public void EmptyResourceRespawnsOnlyAfterActiveWorldTime()
        {
            using (var e = Engine())
            {
                e.Execute(Command(InventoryAction.Craft, "axe"));
                for (int i = 0; i < 4; i++) e.Execute(Command(InventoryAction.Harvest, entity: "tree-0", time: 2 + i * 2, x: -10, z: -3));
                Assert.AreEqual(0, e.CaptureState().survival.nodes[0].remaining);
                foreach (double t in new[] { 100d, 200d, 300d }) e.Execute(Command(InventoryAction.Checkpoint, time: t));
                Assert.AreEqual(0, e.CaptureState().survival.nodes[0].remaining);
                e.Execute(Command(InventoryAction.Checkpoint, time: 309)); Assert.AreEqual(12, e.CaptureState().survival.nodes[0].remaining);
            }
        }
        [Test] public void BuildRejectsDuplicateCellAndPersistsPosition()
        {
            var c = Command(InventoryAction.Build, "foundation");
            using (var e = Engine())
            {
                e.Execute(c); Assert.Throws<InvalidOperationException>(() => e.Execute(Command(InventoryAction.Build, "foundation", time: 2)));
                e.Execute(Command(InventoryAction.Checkpoint, time: 3, x: 2, z: -3));
            }
            using (var e = Engine()) { Assert.AreEqual(1, e.CaptureState().survival.buildings.Count); Assert.AreEqual(2, e.CaptureState().survival.playerX); }
        }
        [Test] public void FoundationCannotBeRemovedFromUnderWall()
        {
            using (var e = Engine())
            {
                var f = Command(InventoryAction.Build, "foundation"); e.Execute(f);
                e.Execute(Command(InventoryAction.Build, "wall", time: 2));
                Assert.Throws<InvalidOperationException>(() => e.Execute(Command(InventoryAction.Dismantle, entity: f.operationId, time: 3, z: -5)));
                Assert.AreEqual(2, e.CaptureState().survival.buildings.Count);
            }
        }
        [Test] public void DismantleReturnsHalfCostExactlyOnce()
        {
            using (var e = Engine())
            {
                var f = Command(InventoryAction.Build, "foundation"); e.Execute(f);
                var remove = Command(InventoryAction.Dismantle, entity: f.operationId, time: 2, z: -5);
                e.Execute(remove); e.Execute(remove);
                Assert.AreEqual(0, e.CaptureState().survival.buildings.Count);
                Assert.AreEqual(2, e.CaptureState().containers[0].stacks.Single(i => i.itemId == "wood").count);
            }
        }
        [Test] public void VersionOneMigratesWithoutChangingInventoryOrRevision()
        {
            var s = Initial(); s.schemaVersion = 1; s.survival = null;
            using (var store = new FileInventoryStore(directory, new CompressedJsonCodec())) store.SaveSnapshot(s);
            using (var e = Engine())
            { var loaded = e.CaptureState(); Assert.AreEqual(8, loaded.schemaVersion); Assert.AreEqual(0, loaded.revision); Assert.AreEqual(16, loaded.survival.nodes.Count); Assert.AreEqual(20, loaded.containers[1].stacks[0].count); }
        }
    }
}
