using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace LastShelter.Tests
{
    public sealed class InventoryPersistenceTests
    {
        private string directory;
        private ItemCatalog catalog;
        [SetUp] public void Setup()
        {
            directory = Path.Combine(Path.GetTempPath(), "LastShelterTests", Guid.NewGuid().ToString("N"));
            catalog = new ItemCatalog(new[] { new ItemDefinition("wood", "Дерево", 20, 250), new ItemDefinition("water", "Вода", 5, 500) });
        }
        [TearDown] public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        private InventoryState Initial(int slots = 3, int grams = 20000)
        {
            return new InventoryState { worldId = "test", containers = new List<ContainerState>
            {
                new ContainerState { id = "a", slotLimit = 4, weightLimitGrams = 20000, stacks = new List<ItemStack>
                { new ItemStack { instanceId = "wood-1", itemId = "wood", count = 20 }, new ItemStack { instanceId = "wood-2", itemId = "wood", count = 10 } } },
                new ContainerState { id = "b", slotLimit = slots, weightLimitGrams = grams }
            } };
        }
        private FileInventoryStore Store() => new FileInventoryStore(directory, new CompressedJsonCodec());
        private InventoryEngine Engine(InventoryState state = null) => new InventoryEngine(state ?? Initial(), catalog, Store());
        private InventoryCommand Move(int count = 5, string operation = "move", string from = "a", string to = "b") =>
            new InventoryCommand { operationId = operation, action = InventoryAction.Transfer, sourceId = from, targetId = to, itemId = "wood", count = count };
        private static int Count(InventoryState s, string container) => s.containers.Single(c => c.id == container).stacks.Sum(x => x.count);

        [Test] public void TransferConservesItemsAndCreatesUniqueSplitId()
        {
            using (var e = Engine())
            {
                e.Execute(Move()); var s = e.CaptureState();
                Assert.AreEqual(25, Count(s, "a")); Assert.AreEqual(5, Count(s, "b"));
                Assert.AreEqual(1, s.revision);
                Assert.AreEqual(3, s.containers.SelectMany(c => c.stacks).Select(x => x.instanceId).Distinct().Count());
            }
        }
        [Test] public void WholeStackKeepsItsId()
        {
            using (var e = Engine()) { e.Execute(Move(20)); Assert.AreEqual("wood-1", e.CaptureState().containers[1].stacks[0].instanceId); }
        }
        [Test] public void WeightFailureDoesNotChangeEitherContainer()
        {
            using (var e = Engine(Initial(3, 1000)))
            { Assert.Throws<InvalidOperationException>(() => e.Execute(Move())); Assert.AreEqual(0, e.CaptureState().revision); Assert.AreEqual(30, Count(e.CaptureState(), "a")); }
        }
        [Test] public void StackLimitFailureIsAtomic()
        {
            using (var e = Engine(Initial(1)))
            { Assert.Throws<InvalidOperationException>(() => e.Execute(Move(21))); Assert.AreEqual(30, Count(e.CaptureState(), "a")); }
        }
        [Test] public void TransferAllMovesOnlyWhatFits()
        {
            using (var e = Engine(Initial(1, 2500)))
            {
                e.Execute(new InventoryCommand { operationId = "all", action = InventoryAction.TransferAll, sourceId = "a", targetId = "b" });
                Assert.AreEqual(10, Count(e.CaptureState(), "b")); Assert.AreEqual(20, Count(e.CaptureState(), "a"));
            }
        }
        [Test] public void DuplicateCommandStaysIdempotentAfterReload()
        {
            using (var e = Engine()) e.Execute(Move());
            using (var e = Engine()) { e.Execute(Move()); Assert.AreEqual(1, e.CaptureState().revision); Assert.AreEqual(5, Count(e.CaptureState(), "b")); }
        }
        [Test] public void ReusedIdWithDifferentPayloadIsRejected()
        {
            using (var e = Engine()) { e.Execute(Move()); Assert.Throws<InvalidOperationException>(() => e.Execute(Move(6))); }
        }
        [Test] public void StaleContainerVersionIsRejected()
        {
            using (var e = Engine())
            { e.Execute(Move()); var c = Move(1, "second"); c.expectedSourceVersion = 0; Assert.Throws<InvalidOperationException>(() => e.Execute(c)); }
        }
        [Test] public void CaptureIsAnIsolatedCopy()
        {
            using (var e = Engine()) { e.CaptureState().containers[0].stacks.Clear(); Assert.AreEqual(30, Count(e.CaptureState(), "a")); }
        }
        [Test] public void CorruptLatestSnapshotReplaysJournalFromBackup()
        {
            using (var e = Engine()) { e.Execute(Move()); e.SaveSnapshot(); }
            string latest = Directory.GetFiles(Path.Combine(directory, "snapshots"), "*.save").OrderBy(x => x).Last();
            File.WriteAllBytes(latest, new byte[] { 1, 2, 3 });
            using (var store = Store())
            {
                var restored = store.Load(Initial(), new InventoryRules(catalog));
                Assert.AreEqual(1, restored.revision); Assert.AreEqual(5, Count(restored, "b"));
                Assert.IsNotEmpty(store.RecoveryMessage);
            }
        }
        [Test] public void CorruptCommittedJournalFailsClosedWithoutResettingWorld()
        {
            using (var e = Engine()) e.Execute(Move());
            string path = Directory.GetFiles(Path.Combine(directory, "journal"), "*.event").Single();
            File.WriteAllBytes(path, new byte[] { 0 });
            using (var store = Store()) Assert.Throws<InvalidDataException>(() => store.Load(Initial(), new InventoryRules(catalog)));
            Assert.IsTrue(File.Exists(path));
        }
        [Test] public void MissingJournalRevisionFailsClosed()
        {
            using (var e = Engine()) { e.Execute(Move()); e.Execute(Move(1, "second")); }
            File.Delete(Directory.GetFiles(Path.Combine(directory, "journal"), "*.event").OrderBy(x => x).First());
            using (var store = Store()) Assert.Throws<InvalidDataException>(() => store.Load(Initial(), new InventoryRules(catalog)));
        }
        [Test] public void FailedWriteDoesNotApplyOperation()
        {
            using (var e = new InventoryEngine(Initial(), catalog, new FailingStore()))
            { Assert.Throws<IOException>(() => e.Execute(Move())); Assert.AreEqual(0, e.CaptureState().revision); Assert.AreEqual(30, Count(e.CaptureState(), "a")); }
        }
        [Test] public void FutureSchemaIsNotSilentlyLoaded()
        {
            var s = Initial(); s.schemaVersion = 999;
            Assert.Throws<InvalidOperationException>(() => new InventoryRules(catalog).Validate(s));
        }
        [Test] public void HundredInterruptedTempWritesDoNotLoseConfirmedTransfers()
        {
            // Это имитация незавершённых файлов, а не реальное убийство процесса Android.
            var random = new Random(735);
            for (int i = 0; i < 100; i++)
            {
                using (var e = Engine())
                {
                    bool outward = Count(e.CaptureState(), "a") > 0;
                    e.Execute(Move(1, "operation-" + i, outward ? "a" : "b", outward ? "b" : "a"));
                    if (i % 7 == 0) e.SaveSnapshot();
                }
                byte[] incomplete = new byte[random.Next(1, 100)]; random.NextBytes(incomplete);
                File.WriteAllBytes(Path.Combine(directory, "journal", "interrupted-" + i + ".tmp"), incomplete);
                using (var e = Engine()) { Assert.AreEqual(i + 1, e.CaptureState().revision); Assert.AreEqual(30, Count(e.CaptureState(), "a") + Count(e.CaptureState(), "b")); }
            }
        }
        [Test] public void FiveRecentSnapshotsAreRetained()
        {
            using (var e = Engine())
                for (int i = 0; i < 12; i++) { e.Execute(Move(1, "m" + i)); e.SaveSnapshot(); }
            Assert.AreEqual(5, Directory.GetFiles(Path.Combine(directory, "snapshots"), "*.save").Length);
        }
        [Test] public void ConsumeRemovesExactlyRequestedQuantity()
        {
            using (var e = Engine())
            { e.Execute(new InventoryCommand { operationId = "consume", action = InventoryAction.Consume, sourceId = "a", itemId = "wood", count = 3 }); Assert.AreEqual(27, Count(e.CaptureState(), "a")); }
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
