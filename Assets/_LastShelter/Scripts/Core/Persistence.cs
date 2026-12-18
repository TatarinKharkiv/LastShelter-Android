using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace LastShelter
{
    public interface ISaveable<T>
    {
        string SaveId { get; }
        T CaptureState();
        void RestoreState(T state);
    }

    public interface ISaveCodec
    {
        byte[] Encode<T>(T value);
        T Decode<T>(byte[] bytes);
    }

    // JsonUtility сериализует только DTO: никаких Unity-объектов или словарей.
    public sealed class CompressedJsonCodec : ISaveCodec
    {
        public byte[] Encode<T>(T value)
        {
            byte[] json = Encoding.UTF8.GetBytes(JsonUtility.ToJson(value));
            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, CompressionLevel.Fastest, true)) gzip.Write(json, 0, json.Length);
                return output.ToArray();
            }
        }
        public T Decode<T>(byte[] bytes)
        {
            using (var input = new MemoryStream(bytes))
            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                var buffer = new byte[8192]; int read;
                while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
                { if (output.Length + read > 32 * 1024 * 1024) throw new InvalidDataException("Слишком большой снимок."); output.Write(buffer, 0, read); }
                return JsonUtility.FromJson<T>(Encoding.UTF8.GetString(output.ToArray()));
            }
        }
    }

    public interface IInventoryStore : IDisposable
    {
        InventoryState Load(InventoryState initial, InventoryRules rules);
        void Append(InventoryEvent change);
        void SaveSnapshot(InventoryState state);
    }

    // Каждая операция — неизменяемый файл. Основной снимок не перезаписывается.
    // Это исключает окно между удалением старого файла и записью нового.
    public sealed class FileInventoryStore : IInventoryStore
    {
        private const int Magic = 0x4C534831;
        private const int MaxPayload = 16 * 1024 * 1024;
        private readonly string root;
        private readonly ISaveCodec codec;
        private readonly FileStream writerLock;
        public string RecoveryMessage { get; private set; } = "";
        public FileInventoryStore(string directory, ISaveCodec codec)
        {
            root = Path.GetFullPath(directory); this.codec = codec;
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(Path.Combine(root, "journal"));
            Directory.CreateDirectory(Path.Combine(root, "snapshots"));
            writerLock = new FileStream(Path.Combine(root, "writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        public InventoryState Load(InventoryState initial, InventoryRules rules)
        {
            RecoveryMessage = "";
            var candidates = Directory.GetFiles(Path.Combine(root, "snapshots"), "*.save")
                .OrderByDescending(RevisionOf).ToArray();
            var events = Directory.GetFiles(Path.Combine(root, "journal"), "*.event").OrderBy(RevisionOf).ToArray();
            long knownRevision = candidates.Concat(events).Select(RevisionOf).DefaultIfEmpty(0).Max();
            if (candidates.Length == 0)
            {
                // Не пересоздаём мир поверх существующего журнала без исходного снимка.
                if (events.Length > 0) throw new InvalidDataException("Нет исходного снимка. Существующий прогресс сохранён для восстановления.");
                rules.Validate(initial); SaveSnapshot(initial); return initial.Copy();
            }
            Exception last = null;
            foreach (string path in candidates)
            {
                try
                {
                    var state = codec.Decode<InventoryState>(ReadEnvelope(path));
                    SaveMigrations.ToCurrent(state);
                    rules.Validate(state);
                    if (state.worldId != initial.worldId || state.revision != RevisionOf(path)) throw new InvalidDataException("Неверный мир или ревизия.");
                    foreach (string e in events.Where(e => RevisionOf(e) > state.revision))
                    {
                        var change = codec.Decode<InventoryEvent>(ReadEnvelope(e));
                        if (change.revision != RevisionOf(e)) throw new InvalidDataException("Неверный номер операции.");
                        state = rules.Apply(state, change);
                    }
                    if (state.revision < knownRevision) throw new InvalidDataException("Не хватает операций для восстановления последней известной ревизии.");
                    if (path != candidates[0]) RecoveryMessage = "Основной снимок повреждён. Прогресс восстановлен из резервной копии и журнала.";
                    return state;
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is ArgumentException || ex is NullReferenceException || ex is OverflowException)
                { last = ex; }
            }
            throw new InvalidDataException("Не удалось восстановить цепочку. Файлы не изменены; не создавайте новый мир поверх них.", last);
        }
        public void Append(InventoryEvent change)
        {
            string path = Path.Combine(root, "journal", Number(change.revision) + ".event");
            byte[] bytes = codec.Encode(change);
            if (File.Exists(path))
            {
                if (!ReadEnvelope(path).SequenceEqual(bytes)) throw new InvalidDataException("Ревизия уже занята другой операцией.");
                return;
            }
            WriteEnvelope(path, bytes);
        }
        public void SaveSnapshot(InventoryState state)
        {
            string directory = Path.Combine(root, "snapshots");
            string path = Path.Combine(directory, Number(state.revision) + ".save");
            if (!File.Exists(path)) WriteEnvelope(path, codec.Encode(state));
            // Пять последних + последняя копия каждого из семи предыдущих календарных дней.
            var files = Directory.GetFiles(directory, "*.save").OrderByDescending(RevisionOf).ToArray();
            var keep = new HashSet<string>(files.Take(5), StringComparer.Ordinal);
            for (int day = 1; day <= 7; day++)
            {
                DateTime date = DateTime.UtcNow.Date.AddDays(-day);
                string daily = files.FirstOrDefault(f => File.GetLastWriteTimeUtc(f).Date == date);
                if (daily != null) keep.Add(daily);
            }
            // Журнал не удаляем: он нужен для восстановления повреждённых снимков.
            // Компактация появится после реализации облачных ревизий.
            foreach (string f in files) if (!keep.Contains(f)) File.Delete(f);
        }
        private void WriteEnvelope(string path, byte[] payload)
        {
            if (payload.Length > MaxPayload) throw new InvalidDataException("Превышен размер записи.");
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    writer.Write(Magic); writer.Write(payload.Length);
                    using (var sha = SHA256.Create()) writer.Write(sha.ComputeHash(payload));
                    writer.Write(payload); writer.Flush(); stream.Flush(true);
                }
                ReadEnvelope(temp);
                // temp и финальный файл находятся на одной файловой системе.
                File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        private static byte[] ReadEnvelope(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 40 || reader.ReadInt32() != Magic) throw new InvalidDataException("Неверный заголовок.");
                int length = reader.ReadInt32();
                if (length < 0 || length > MaxPayload || stream.Length != 40L + length) throw new InvalidDataException("Прерванная запись.");
                byte[] hash = reader.ReadBytes(32), payload = reader.ReadBytes(length);
                using (var sha = SHA256.Create())
                    if (!hash.SequenceEqual(sha.ComputeHash(payload))) throw new InvalidDataException("Контрольная сумма не совпадает.");
                return payload;
            }
        }
        private static string Number(long n) => n.ToString("D20", CultureInfo.InvariantCulture);
        private static long RevisionOf(string path) => long.Parse(Path.GetFileNameWithoutExtension(path), CultureInfo.InvariantCulture);
        public void Dispose() { writerLock.Dispose(); }
    }

    public sealed class InventoryEngine : ISaveable<InventoryState>, IDisposable
    {
        private readonly object gate = new object();
        private readonly InventoryRules rules;
        private readonly IInventoryStore store;
        private InventoryState state;
        private bool disposed;
        private bool simulationDirty;
        public string SaveId => "inventory";
        public InventoryEngine(InventoryState initial, ItemCatalog catalog, IInventoryStore store, GameplayCatalog gameplay = null)
        { this.store = store; rules = new InventoryRules(catalog, gameplay); state = store.Load(initial, rules); }
        public InventoryState CaptureState() { lock (gate) { EnsureOpen(); return state.Copy(); } }
        public void RestoreState(InventoryState restored)
        {
            // Восстановление берёт данные с диска, а не доверяет произвольному внешнему DTO.
            lock (gate)
            {
                EnsureOpen(); rules.Validate(restored);
                var durable = store.Load(state, rules);
                if (restored.worldId != durable.worldId || restored.revision != durable.revision)
                    throw new InvalidOperationException("Для загрузки другой ревизии переоткройте хранилище.");
                state = durable;
            }
        }
        public OperationReceipt Execute(InventoryCommand command)
        {
            lock (gate)
            {
                EnsureOpen();
                if (command == null) throw new ArgumentNullException(nameof(command));
                if (command.action == InventoryAction.CombatTick)
                {
                    // Промежуточная симуляция не обещает долговечную квитанцию.
                    var simulated = state.Copy();
                    SurvivalRules.Plan(simulated, command, new List<ContainerState>(), rules.Gameplay, rules.Catalog,
                        (c, id, n) => throw new InvalidOperationException("Симуляция не расходует предметы."),
                        (c, id, n, d) => throw new InvalidOperationException("Симуляция не выдаёт предметы."));
                    rules.Validate(simulated); state = simulated; simulationDirty = true;
                    return new OperationReceipt { operationId = command.operationId, revision = state.revision, fingerprint = "volatile" };
                }
                string fingerprint = Fingerprint(command);
                var old = state.receipts.FirstOrDefault(r => r.operationId == command.operationId);
                if (old != null)
                {
                    if (old.fingerprint != fingerprint) throw new InvalidOperationException("ID операции уже использован для другой команды.");
                    return old.Copy();
                }
                var change = rules.Plan(state, command, fingerprint);
                var next = rules.Apply(state, change);
                store.Append(change); // Сначала долговечная запись; только затем изменение и подтверждение.
                state = next;
                simulationDirty = false;
                return change.receipt.Copy();
            }
        }
        public void SaveSnapshot() { lock (gate) { EnsureOpen(); FlushSimulation(); store.SaveSnapshot(state); } }
        private void FlushSimulation()
        {
            if (!simulationDirty) return;
            var w = state.survival;
            Execute(new InventoryCommand { operationId = Guid.NewGuid().ToString("N"), action = InventoryAction.Checkpoint,
                sourceId = "player", activeSeconds = w.activeSeconds, playerX = w.playerX, playerY = w.playerY, playerZ = w.playerZ, playerYaw = w.playerYaw });
        }
        private static string Fingerprint(InventoryCommand c)
        {
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                w.Write((int)c.action); w.Write(c.sourceId ?? ""); w.Write(c.targetId ?? ""); w.Write(c.itemId ?? "");
                w.Write(c.count); w.Write(c.expectedSourceVersion); w.Write(c.expectedTargetVersion); w.Flush();
                // Старые четыре команды сохраняют прежний fingerprint для повторов после миграции.
                if ((int)c.action >= (int)InventoryAction.Checkpoint)
                {
                    w.Write(c.definitionId ?? ""); w.Write(c.entityId ?? ""); w.Write(c.gridX); w.Write(c.gridZ); w.Write(c.rotation);
                    w.Write(c.activeSeconds); w.Write(c.playerX); w.Write(c.playerY); w.Write(c.playerZ); w.Write(c.playerYaw); w.Flush();
                }
                using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(stream.ToArray()));
            }
        }
        private void EnsureOpen() { if (disposed) throw new ObjectDisposedException(nameof(InventoryEngine)); }
        public void Dispose() { lock (gate) { if (disposed) return; disposed = true; store.Dispose(); } }
    }
}
