using System;
using System.Collections.Generic;
using System.Linq;

namespace LastShelter
{
    public static class WorkshopRules
    {
        public static List<ResourceCost> StorageCosts(int level)
        {
            if (level < 1 || level >= 3) throw new InvalidOperationException("Склад уже максимального уровня.");
            return new List<ResourceCost> { new ResourceCost { itemId = "wood", count = level == 1 ? 12 : 20 },
                new ResourceCost { itemId = "scrap", count = level == 1 ? 4 : 8 } };
        }
        public static List<ResourceCost> ToolCosts(ItemStack tool)
        {
            if ((tool.itemId != "axe" && tool.itemId != "pickaxe") || tool.durability >= 100)
                throw new InvalidOperationException("Выберите повреждённый топор или кирку в рюкзаке.");
            return new List<ResourceCost> { new ResourceCost { itemId = "wood", count = Math.Max(1, (int)Math.Ceiling((100 - tool.durability) / 25d)) },
                new ResourceCost { itemId = "stone", count = Math.Max(1, (int)Math.Ceiling((100 - tool.durability) / 35d)) } };
        }
        public static void Plan(InventoryState state, InventoryCommand c, List<ContainerState> changed,
            Action<List<ResourceCost>> spend)
        {
            var w = state.survival;
            if (w.combat.health == 0 || w.raid.active) throw new InvalidOperationException("Работы недоступны в рейде или нокдауне.");
            if (c.action == InventoryAction.UpgradeStorage)
            {
                double dx = w.playerX - 1, dz = w.playerZ - 1;
                if (dx * dx + dz * dz > 9) throw new InvalidOperationException("Подойдите к складу на 3 м.");
                if (c.count != w.storageLevel) throw new InvalidOperationException("Уровень склада изменился.");
                var storage = state.containers.SingleOrDefault(s => s.id == "storage") ?? throw new InvalidOperationException("Склад не найден.");
                spend(StorageCosts(w.storageLevel));
                storage.slotLimit = checked(storage.slotLimit + 20);
                storage.weightLimitGrams = checked(storage.weightLimitGrams + 50000);
                if (!changed.Contains(storage)) changed.Add(storage);
                w.storageLevel++; return;
            }
            var bench = w.buildings.SingleOrDefault(b => b.id == c.entityId && b.definitionId == "workbench" && b.health > 0)
                ?? throw new InvalidOperationException("Нужен действующий верстак.");
            double x = w.playerX - bench.gridX * 2, z = w.playerZ - bench.gridZ * 2;
            if (x * x + z * z > 9) throw new InvalidOperationException("Подойдите к верстаку на 3 м.");
            var tool = state.containers.Single(s => s.id == "player").stacks.SingleOrDefault(s => s.instanceId == c.targetId)
                ?? throw new InvalidOperationException("Инструмент не найден в рюкзаке.");
            if (c.count != tool.durability) throw new InvalidOperationException("Прочность инструмента изменилась.");
            spend(ToolCosts(tool)); tool.durability = 100;
        }
    }
}
