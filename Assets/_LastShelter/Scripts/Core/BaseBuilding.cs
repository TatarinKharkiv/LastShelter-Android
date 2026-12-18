using System;
using System.Collections.Generic;
using System.Linq;

namespace LastShelter
{
    // Прототипный баланс: одинаковые множители для фундамента и стены.
    public static class BaseBuildingRules
    {
        public const int MaxLevel = 3;
        public static string LevelName(int level) => level == 1 ? "Базовый" : level == 2 ? "Каменный" : "Усиленный";
        public static int MaxHealth(BuildingState building, GameplayCatalog config)
        {
            if (building.level < 1 || building.level > MaxLevel) throw new InvalidOperationException("Неверный уровень постройки.");
            return checked(config.Building(building.definitionId).maxHealth * (building.level == 1 ? 1 : building.level == 2 ? 2 : 4));
        }
        public static List<ResourceCost> UpgradeCosts(BuildingState building)
        {
            if (building.level < 1 || building.level >= MaxLevel) throw new InvalidOperationException("Достигнут максимальный уровень.");
            bool wall = DoorRules.IsBarrier(building);
            return building.level == 1
                ? new List<ResourceCost> { Cost("wood", wall ? 3 : 4), Cost("stone", wall ? 8 : 10) }
                : new List<ResourceCost> { Cost("stone", wall ? 12 : 15), Cost("scrap", wall ? 4 : 5) };
        }
        public static List<ResourceCost> InvestedCosts(BuildingState building, GameplayCatalog config)
        {
            var result = config.Building(building.definitionId).costs.Select(c => Cost(c.itemId, c.count)).ToList();
            for (int level = 1; level < building.level; level++)
                foreach (var cost in UpgradeCosts(new BuildingState { definitionId = building.definitionId, level = level }))
                {
                    var existing = result.FirstOrDefault(c => c.itemId == cost.itemId);
                    if (existing == null) result.Add(Cost(cost.itemId, cost.count)); else existing.count = checked(existing.count + cost.count);
                }
            return result;
        }
        public static List<ResourceCost> RepairCosts(BuildingState building, GameplayCatalog config)
        {
            int maximum = MaxHealth(building, config);
            if (building.health >= maximum) return new List<ResourceCost>();
            return InvestedCosts(building, config).Select(c => Cost(c.itemId,
                Math.Max(1, (int)Math.Ceiling(c.count * (1 - building.health / (double)maximum) * .5)))).ToList();
        }
        public static void Upgrade(BuildingState building, GameplayCatalog config)
        {
            int previousMaximum = MaxHealth(building, config);
            if (building.level >= MaxLevel) throw new InvalidOperationException("Достигнут максимальный уровень.");
            if (building.health <= 0) throw new InvalidOperationException("Сначала отремонтируйте постройку.");
            building.level++;
            // Сохраняем абсолютный урон: улучшение не заменяет ремонт.
            building.health = MaxHealth(building, config) - (previousMaximum - building.health);
        }
        public static void MigrateLegacy(SurvivalState world)
        { foreach (var building in world.buildings) building.level = 1; }
        private static ResourceCost Cost(string item, int count) => new ResourceCost { itemId = item, count = count };
    }
}
