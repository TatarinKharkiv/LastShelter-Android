using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace LastShelter.Tests
{
    public sealed class PlayerHudTests
    {
        private string directory;
        [SetUp] public void Setup() { directory = Path.Combine(Path.GetTempPath(), "LastShelterHud", Guid.NewGuid().ToString("N")); }
        [TearDown] public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        private static ItemCatalog Items() => new ItemCatalog(new[] {
            new ItemDefinition("wood", "Дерево", 20, 250), new ItemDefinition("stone", "Камень", 20, 500),
            new ItemDefinition("axe", "Топор", 1, 1200), new ItemDefinition("pickaxe", "Кирка", 1, 1800),
            new ItemDefinition("bandage", "Бинт", 10, 100), new ItemDefinition("water", "Вода", 10, 500) });
        private static InventoryState Initial() => new InventoryState {
            worldId = "hud-test", containers = new List<ContainerState> {
                new ContainerState { id = "player", slotLimit = 12, weightLimitGrams = 15000, stacks = new List<ItemStack> {
                    new ItemStack { instanceId = "axe", itemId = "axe", count = 1, durability = 100 },
                    new ItemStack { instanceId = "bandage", itemId = "bandage", count = 2 } } },
                new ContainerState { id = "crate", slotLimit = 4, weightLimitGrams = 10000, stacks = new List<ItemStack> {
                    new ItemStack { instanceId = "wood", itemId = "wood", count = 4 } } } } };
        private InventoryEngine Engine() => new InventoryEngine(Initial(), Items(), new FileInventoryStore(directory, new CompressedJsonCodec()));
        private static InventoryCommand C(InventoryAction action, double time = 1) => new InventoryCommand {
            operationId = Guid.NewGuid().ToString("N"), action = action, sourceId = "player", activeSeconds = time, playerY = .2f, playerZ = -2 };

        [Test] public void AssignmentSurvivesReloadAndRetryDoesNotCreateRevision()
        {
            var command = C(InventoryAction.AssignQuickSlot); command.count = 0; command.itemId = "bandage";
            using (var e = Engine()) { e.Execute(command); e.Execute(command); Assert.AreEqual(1, e.CaptureState().revision); }
            using (var e = Engine()) {
                Assert.AreEqual("bandage", e.CaptureState().survival.hud.quickSlots[0]);
                e.Execute(command); Assert.AreEqual(1, e.CaptureState().revision);
                command.itemId = "water";
                Assert.Throws<InvalidOperationException>(() => e.Execute(command));
            }
        }
        [Test] public void InvalidAssignmentDoesNotCommit()
        {
            using (var e = Engine()) {
                var c = C(InventoryAction.AssignQuickSlot); c.count = 4; c.itemId = "water";
                Assert.Throws<InvalidOperationException>(() => e.Execute(c));
                c.count = 0; c.itemId = "wood";
                Assert.Throws<InvalidOperationException>(() => e.Execute(c));
                Assert.AreEqual(0, e.CaptureState().revision);
                Assert.AreEqual(0, Directory.GetFiles(Path.Combine(directory, "journal"), "*.event").Length);
            }
        }
        [Test] public void QuickBandageUsesExistingHealTransactionExactlyOnce()
        {
            var initial = Initial(); initial.survival.combat.health = 50;
            using (var e = new InventoryEngine(initial, Items(), new FileInventoryStore(directory, new CompressedJsonCodec()))) {
                var c = PlayerHudRules.Use(e.CaptureState(), 2, C(InventoryAction.Checkpoint));
                e.Execute(c); e.Execute(c);
                Assert.AreEqual(85, e.CaptureState().survival.combat.health);
                Assert.AreEqual(1, PlayerHudRules.Count(e.CaptureState().containers[0], "bandage"));
            }
            using (var e = Engine()) Assert.AreEqual(85, e.CaptureState().survival.combat.health);
        }
        [Test] public void EmptyOrBrokenQuickSlotCannotCreateItems()
        {
            var s = Initial();
            Assert.Throws<InvalidOperationException>(() => PlayerHudRules.Use(s, 3, C(InventoryAction.Checkpoint)));
            s.containers[0].stacks[0].durability = 0;
            Assert.Throws<InvalidOperationException>(() => PlayerHudRules.Use(s, 0, C(InventoryAction.Checkpoint)));
            Assert.AreEqual(2, s.containers[0].stacks.Count);
        }
        [Test] public void AxeHarvestAndTutorialProgressPersistTogether()
        {
            using (var e = Engine()) {
                var context = C(InventoryAction.Checkpoint); context.playerX = -10; context.playerZ = -3;
                e.Execute(PlayerHudRules.Use(e.CaptureState(), 0, context));
                Assert.AreEqual(3, PlayerHudRules.Count(e.CaptureState().containers[0], "wood"));
                Assert.AreEqual(95, e.CaptureState().containers[0].stacks[0].durability);
            }
            using (var e = Engine()) Assert.AreEqual(4, e.CaptureState().survival.hud.tutorialFlags);
        }
        [Test] public void FailedCollectionDoesNotAdvanceTutorial()
        {
            using (var e = Engine()) {
                var c = C(InventoryAction.Transfer); c.sourceId = "crate"; c.targetId = "player"; c.itemId = "wood"; c.count = 5;
                Assert.Throws<InvalidOperationException>(() => e.Execute(c));
                Assert.AreEqual(0, e.CaptureState().survival.hud.tutorialFlags);
                c.count = 4; e.Execute(c);
            }
            using (var e = Engine()) Assert.AreEqual(1, e.CaptureState().survival.hud.tutorialFlags);
        }
        [Test] public void VersionFourMigrationKeepsInventoryAndInitializesHud()
        {
            var s = Initial(); s.schemaVersion = 4; s.survival.hud = null;
            using (var store = new FileInventoryStore(directory, new CompressedJsonCodec())) store.SaveSnapshot(s);
            using (var e = Engine()) {
                var loaded = e.CaptureState(); Assert.AreEqual(8, loaded.schemaVersion);
                CollectionAssert.AreEqual(new[] { "axe", "pickaxe", "bandage", "water" }, loaded.survival.hud.quickSlots);
                Assert.AreEqual(2, loaded.containers[0].stacks.Count); Assert.AreEqual(0, loaded.revision);
            }
        }
        [Test] public void SnapshotCopiesDoNotAliasQuickSlots()
        {
            using (var e = Engine()) {
                var captured = e.CaptureState(); captured.survival.hud.quickSlots[0] = "water";
                Assert.AreEqual("axe", e.CaptureState().survival.hud.quickSlots[0]);
            }
        }
        [Test] public void VersionFourJournalReplaysBeforeNewHudAssignment()
        {
            var initial = Initial();
            var command = C(InventoryAction.Sort);
            var change = new InventoryRules(Items()).Plan(initial, command, "old-fingerprint");
            change.schemaVersion = 4; change.survivalReplacement.hud = null;
            initial.schemaVersion = 4; initial.survival.hud = null;
            using (var store = new FileInventoryStore(directory, new CompressedJsonCodec())) {
                store.SaveSnapshot(initial); store.Append(change);
            }
            using (var e = Engine()) {
                Assert.AreEqual(1, e.CaptureState().revision);
                var assignment = C(InventoryAction.AssignQuickSlot); assignment.count = 1; assignment.itemId = "water";
                e.Execute(assignment);
            }
            using (var e = Engine()) Assert.AreEqual("water", e.CaptureState().survival.hud.quickSlots[1]);
        }
        [Test] public void TutorialExtractionOnlyCountsCompletedRaid()
        {
            var s = Initial(); s.survival.raid.active = true;
            var c = C(InventoryAction.Evacuate);
            PlayerHudRules.Observe(s, c); Assert.AreEqual(0, s.survival.hud.tutorialFlags);
            s.survival.raid.active = false;
            PlayerHudRules.Observe(s, c); Assert.AreEqual(32, s.survival.hud.tutorialFlags);
            s.survival.hud.tutorialFlags = PlayerHudRules.TutorialComplete;
            StringAssert.StartsWith("Обучение завершено", PlayerHudRules.Objective(s.survival.hud));
        }
        [Test] public void FailedDiskWriteDoesNotChangeHudOrTutorial()
        {
            using (var e = new InventoryEngine(Initial(), Items(), new FailingStore())) {
                var c = C(InventoryAction.AssignQuickSlot); c.count = 0; c.itemId = "water";
                Assert.Throws<IOException>(() => e.Execute(c));
                Assert.AreEqual("axe", e.CaptureState().survival.hud.quickSlots[0]);
                c = C(InventoryAction.TransferAll); c.sourceId = "crate"; c.targetId = "player";
                Assert.Throws<IOException>(() => e.Execute(c));
                Assert.AreEqual(0, e.CaptureState().survival.hud.tutorialFlags);
                Assert.AreEqual(0, e.CaptureState().revision);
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
