using System;
using System.Collections.Generic;
using System.Linq;

namespace LastShelter
{
    [Serializable] public sealed class ItemDefinition
    {
        public string id;
        public string displayName;
        public int maxStack;
        public int weightGrams;
        public ItemDefinition(string id, string name, int stack, int grams)
        { this.id = id; displayName = name; maxStack = stack; weightGrams = grams; }
    }

    public sealed class ItemCatalog
    {
        private readonly Dictionary<string, ItemDefinition> items;
        public ItemCatalog(IEnumerable<ItemDefinition> definitions)
        {
            items = new Dictionary<string, ItemDefinition>(StringComparer.Ordinal);
            foreach (var d in definitions)
            {
                if (d == null || string.IsNullOrWhiteSpace(d.id) || d.maxStack < 1 || d.weightGrams < 0)
                    throw new ArgumentException("Некорректное определение предмета.");
                // Каталог не принимает изменяемые ссылки из редактора.
                items.Add(d.id, new ItemDefinition(d.id, d.displayName, d.maxStack, d.weightGrams));
            }
        }
        public ItemDefinition Get(string id)
        {
            if (!items.TryGetValue(id ?? "", out var d)) throw new InvalidOperationException("Неизвестный предмет: " + id);
            return new ItemDefinition(d.id, d.displayName, d.maxStack, d.weightGrams);
        }
    }

    [Serializable] public sealed class ItemStack
    {
        public string instanceId;
        public string itemId;
        public int count;
        public int durability;
        public ItemStack Copy() => new ItemStack { instanceId = instanceId, itemId = itemId, count = count, durability = durability };
    }

    [Serializable] public sealed class ContainerState
    {
        public string id;
        public int slotLimit;
        public int weightLimitGrams;
        public long version;
        public List<ItemStack> stacks = new List<ItemStack>();
        public ContainerState Copy() => new ContainerState
        {
            id = id, slotLimit = slotLimit, weightLimitGrams = weightLimitGrams,
            version = version, stacks = stacks.Select(s => s.Copy()).ToList()
        };
    }

    [Serializable] public sealed class OperationReceipt
    {
        public string operationId;
        public string fingerprint;
        public long revision;
        public OperationReceipt Copy() => new OperationReceipt
        { operationId = operationId, fingerprint = fingerprint, revision = revision };
    }

    [Serializable] public sealed class InventoryState
    {
        public int schemaVersion = 8;
        public string worldId;
        public long revision;
        public List<ContainerState> containers = new List<ContainerState>();
        public List<OperationReceipt> receipts = new List<OperationReceipt>();
        public SurvivalState survival = WorldFactory.Create();
        public InventoryState Copy() => new InventoryState
        {
            schemaVersion = schemaVersion, worldId = worldId, revision = revision,
            containers = containers.Select(c => c.Copy()).ToList(),
            receipts = receipts.Select(r => r.Copy()).ToList(),
            survival = survival?.Copy()
        };
    }

    public enum InventoryAction { Transfer, TransferAll, Consume, Sort, Checkpoint, Harvest, Craft, Build, Dismantle, Repair, CombatTick, Attack, StartHorde, Heal, Respawn, ClaimReward, StartRaid, RaidCheckpoint, Evacuate, AbortRaid, AssignQuickSlot, UpgradeBuilding, SetDoor, UpgradeStorage, RepairTool }

    // Клиент указывает намерение. Выдачи предметов в этом API нет.
    public sealed class InventoryCommand
    {
        public string operationId;
        public InventoryAction action;
        public string sourceId;
        public string targetId;
        public string itemId;
        public int count;
        public long expectedSourceVersion = -1;
        public long expectedTargetVersion = -1;
        public string definitionId;
        public string entityId;
        public int gridX;
        public int gridZ;
        public int rotation;
        public double activeSeconds;
        public float playerX;
        public float playerY;
        public float playerZ;
        public float playerYaw;
    }

    [Serializable] public sealed class InventoryEvent
    {
        public int schemaVersion = 8;
        public string worldId;
        public long revision;
        public List<ContainerState> replacements = new List<ContainerState>();
        public OperationReceipt receipt;
        public SurvivalState survivalReplacement;
    }

    public sealed class InventoryRules
    {
        private readonly ItemCatalog catalog;
        private readonly GameplayCatalog gameplay;
        internal GameplayCatalog Gameplay => gameplay;
        internal ItemCatalog Catalog => catalog;
        public InventoryRules(ItemCatalog catalog, GameplayCatalog gameplay = null)
        { this.catalog = catalog; this.gameplay = gameplay ?? GameplayCatalog.CreateDefault(); if (gameplay != null) gameplay.Validate(catalog); }
        public long Weight(ContainerState c) => c.stacks.Sum(s => (long)catalog.Get(s.itemId).weightGrams * s.count);

        public void Validate(InventoryState state)
        {
            if (state.schemaVersion != 8 || string.IsNullOrWhiteSpace(state.worldId) || state.revision < 0)
                throw new InvalidOperationException("Неверная версия или метаданные мира.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var stackIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in state.containers)
            {
                if (string.IsNullOrWhiteSpace(c.id) || !ids.Add(c.id) || c.slotLimit < 1 || c.weightLimitGrams < 0 || c.version < 0)
                    throw new InvalidOperationException("Некорректный контейнер.");
                if (c.stacks.Count > c.slotLimit || Weight(c) > c.weightLimitGrams)
                    throw new InvalidOperationException("Превышена вместимость.");
                foreach (var s in c.stacks)
                    if (string.IsNullOrWhiteSpace(s.instanceId) || !stackIds.Add(s.instanceId) || s.count < 1 || s.count > catalog.Get(s.itemId).maxStack || s.durability < 0 || s.durability > 100)
                        throw new InvalidOperationException("Некорректный стек.");
            }
            var operations = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in state.receipts)
                if (r == null || string.IsNullOrWhiteSpace(r.operationId) || !operations.Add(r.operationId) ||
                    r.revision < 1 || r.revision > state.revision || string.IsNullOrWhiteSpace(r.fingerprint))
                    throw new InvalidOperationException("Некорректная квитанция операции.");
            SurvivalRules.Validate(state.survival, gameplay);
        }

        public InventoryEvent Plan(InventoryState original, InventoryCommand command, string fingerprint)
        {
            if (string.IsNullOrWhiteSpace(command.operationId) || command.operationId.Length > 128)
                throw new InvalidOperationException("Нужен устойчивый ID операции.");
            var copy = original.Copy();
            var source = Find(copy, command.sourceId);
            CheckVersion(source, command.expectedSourceVersion);
            var changed = new List<ContainerState> { source };
            bool worldChange = (int)command.action >= (int)InventoryAction.Checkpoint;
            if (worldChange)
                SurvivalRules.Plan(copy, command, changed, gameplay, catalog, Remove, Add);
            else
            switch (command.action)
            {
                case InventoryAction.Transfer:
                case InventoryAction.TransferAll:
                    var target = Find(copy, command.targetId);
                    if (source.id == target.id) throw new InvalidOperationException("Выберите другой контейнер.");
                    CheckVersion(target, command.expectedTargetVersion);
                    changed.Add(target);
                    if (command.action == InventoryAction.Transfer)
                    {
                        if (command.count < 1) throw new InvalidOperationException("Количество должно быть положительным.");
                        Move(source, target, command.itemId, command.count);
                    }
                    else
                    {
                        // Частичная разгрузка, но единая транзакция. Порядок устойчивый.
                        int total = 0;
                        foreach (var item in source.stacks.Select(s => s.itemId).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray())
                        {
                            int available = source.stacks.Where(s => s.itemId == item).Sum(s => s.count);
                            int amount = Math.Min(available, Capacity(target, item));
                            if (amount > 0) { Move(source, target, item, amount); total += amount; }
                        }
                        if (total == 0) throw new InvalidOperationException("Нет места или источник пуст.");
                    }
                    break;
                case InventoryAction.Consume:
                    if (command.count < 1) throw new InvalidOperationException("Количество должно быть положительным.");
                    Remove(source, command.itemId, command.count);
                    break;
                case InventoryAction.Sort:
                    source.stacks = source.stacks.OrderBy(s => s.itemId, StringComparer.Ordinal)
                        .ThenByDescending(s => s.count).ThenBy(s => s.instanceId, StringComparer.Ordinal).ToList();
                    break;
                default: throw new InvalidOperationException("Неизвестная команда.");
            }
            PlayerHudRules.Observe(copy, command);
            foreach (var c in changed) c.version = checked(c.version + 1);
            copy.revision = checked(original.revision + 1);
            var receipt = new OperationReceipt { operationId = command.operationId, fingerprint = fingerprint, revision = copy.revision };
            copy.receipts.Add(receipt);
            Validate(copy);
            return new InventoryEvent { worldId = original.worldId, revision = copy.revision, replacements = changed, receipt = receipt,
                survivalReplacement = copy.survival.Copy() };
        }

        public InventoryState Apply(InventoryState state, InventoryEvent change)
        {
            if ((change.schemaVersion < 1 || change.schemaVersion > 8) || change.worldId != state.worldId || change.revision != state.revision + 1 ||
                change.receipt == null || change.receipt.revision != change.revision)
                throw new InvalidOperationException("Разрыв последовательности журнала.");
            var copy = state.Copy();
            var replaced = new HashSet<string>(StringComparer.Ordinal);
            bool storageUpgrade = change.schemaVersion >= 8 && change.survivalReplacement != null &&
                change.survivalReplacement.storageLevel == state.survival.storageLevel + 1 && state.survival.storageLevel < 3;
            bool capacityChanged = false;
            foreach (var c in change.replacements)
            {
                var old = Find(copy, c.id);
                bool capacity = c.slotLimit != old.slotLimit || c.weightLimitGrams != old.weightLimitGrams;
                if (capacity && (!storageUpgrade || c.id != "storage" || (long)c.slotLimit != (long)old.slotLimit + 20 ||
                    (long)c.weightLimitGrams != (long)old.weightLimitGrams + 50000)) throw new InvalidOperationException("Неверное расширение склада.");
                capacityChanged |= capacity;
                if (!replaced.Add(c.id) || c.version != old.version + 1)
                    throw new InvalidOperationException("Неверная версия контейнера.");
                copy.containers[copy.containers.IndexOf(old)] = c.Copy();
            }
            if (change.schemaVersion >= 8 && change.survivalReplacement != null &&
                (change.survivalReplacement.storageLevel != state.survival.storageLevel) && (!storageUpgrade || !capacityChanged))
                throw new InvalidOperationException("Уровень склада не соответствует вместимости.");
            copy.revision = change.revision;
            copy.receipts.Add(change.receipt.Copy());
            if (change.survivalReplacement != null) copy.survival = change.survivalReplacement.Copy();
            if (copy.survival.combat == null) copy.survival.combat = new CombatState();
            if (copy.survival.raid == null) copy.survival.raid = new RaidState();
            if (change.schemaVersion < 5) copy.survival.hud = new PlayerHudState();
            if (change.schemaVersion < 6) BaseBuildingRules.MigrateLegacy(copy.survival);
            if (change.schemaVersion < 7) foreach (var building in copy.survival.buildings) building.isOpen = false;
            if (change.schemaVersion < 8) copy.survival.storageLevel = 1;
            Validate(copy);
            return copy;
        }

        private static ContainerState Find(InventoryState s, string id) => s.containers.SingleOrDefault(c => c.id == id)
            ?? throw new InvalidOperationException("Контейнер не найден: " + id);
        private static void CheckVersion(ContainerState c, long expected)
        { if (expected >= 0 && expected != c.version) throw new InvalidOperationException("Содержимое изменилось. Обновите инвентарь."); }
        private int Capacity(ContainerState c, string id)
        {
            var d = catalog.Get(id);
            long slots = (long)(c.slotLimit - c.stacks.Count) * d.maxStack + c.stacks.Where(s => s.itemId == id).Sum(s => (long)d.maxStack - s.count);
            long byWeight = d.weightGrams == 0 ? int.MaxValue : (c.weightLimitGrams - Weight(c)) / d.weightGrams;
            return (int)Math.Min(int.MaxValue, Math.Min(slots, byWeight));
        }
        private void Move(ContainerState source, ContainerState target, string id, int amount)
        {
            if (Capacity(target, id) < amount) throw new InvalidOperationException("Не хватает места или допустимого веса.");
            // При переносе целого стека его ID сохраняется; при объединении выживает ID целевого стека.
            var pieces = Remove(source, id, amount);
            int max = catalog.Get(id).maxStack;
            foreach (var piece in pieces)
            {
                foreach (var stack in target.stacks.Where(s => s.itemId == id && s.count < max))
                { int n = Math.Min(piece.count, max - stack.count); stack.count += n; piece.count -= n; if (piece.count == 0) break; }
                if (piece.count > 0) target.stacks.Add(piece);
            }
        }
        private List<ItemStack> Remove(ContainerState source, string id, int amount)
        {
            catalog.Get(id);
            if (source.stacks.Where(s => s.itemId == id).Sum(s => (long)s.count) < amount)
                throw new InvalidOperationException("Недостаточно предметов.");
            var result = new List<ItemStack>();
            foreach (var s in source.stacks.Where(s => s.itemId == id).ToArray())
            {
                int n = Math.Min(amount, s.count);
                result.Add(new ItemStack { instanceId = n == s.count ? s.instanceId : Guid.NewGuid().ToString("N"), itemId = id, count = n, durability = s.durability });
                s.count -= n; amount -= n;
                if (s.count == 0) source.stacks.Remove(s);
                if (amount == 0) break;
            }
            return result;
        }

        private void Add(ContainerState target, string itemId, int count, int durability)
        {
            if (count < 1 || Capacity(target, itemId) < count) throw new InvalidOperationException("Нет места для результата.");
            int max = catalog.Get(itemId).maxStack;
            foreach (var stack in target.stacks.Where(s => s.itemId == itemId && s.durability == durability))
            { int n = Math.Min(count, max - stack.count); stack.count += n; count -= n; if (count == 0) return; }
            while (count > 0)
            {
                int n = Math.Min(count, max); count -= n;
                target.stacks.Add(new ItemStack { instanceId = Guid.NewGuid().ToString("N"), itemId = itemId, count = n, durability = durability });
            }
        }
    }
}
