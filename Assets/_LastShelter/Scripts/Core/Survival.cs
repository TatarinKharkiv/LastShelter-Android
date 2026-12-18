using System;
using System.Collections.Generic;
using System.Linq;

namespace LastShelter
{
    [Serializable] public sealed class ResourceNodeState
    {
        public string id;
        public string itemId;
        public string requiredTool;
        public float x;
        public float z;
        public int capacity;
        public int remaining;
        public double readyAt;
        public double lastHarvestAt = -100;
        public ResourceNodeState Copy() => (ResourceNodeState)MemberwiseClone();
    }
    [Serializable] public sealed class BuildingState
    {
        public string id;
        public string definitionId;
        public int gridX;
        public int gridZ;
        public int rotation;
        public int health;
        public int level = 1;
        public bool isOpen;
        public BuildingState Copy() => (BuildingState)MemberwiseClone();
    }
    [Serializable] public sealed class SurvivalState
    {
        public double activeSeconds;
        public float playerX;
        public float playerY = .2f;
        public float playerZ = -2;
        public float playerYaw;
        public List<ResourceNodeState> nodes = new List<ResourceNodeState>();
        public List<BuildingState> buildings = new List<BuildingState>();
        public CombatState combat = new CombatState();
        public RaidState raid = new RaidState();
        public PlayerHudState hud = new PlayerHudState();
        public int storageLevel = 1;
        public SurvivalState Copy() => new SurvivalState
        {
            activeSeconds = activeSeconds, playerX = playerX, playerY = playerY, playerZ = playerZ, playerYaw = playerYaw, storageLevel = storageLevel,
            nodes = nodes.Select(n => n.Copy()).ToList(), buildings = buildings.Select(b => b.Copy()).ToList(), combat = combat?.Copy(), raid = raid?.Copy(), hud = hud?.Copy()
        };
    }
    [Serializable] public sealed class ResourceCost { public string itemId; public int count; }
    [Serializable] public sealed class RecipeDefinition
    {
        public string id;
        public string displayName;
        public string resultId;
        public int resultCount;
        public int resultDurability;
        public List<ResourceCost> costs;
    }
    [Serializable] public sealed class BuildDefinition
    {
        public string id;
        public string displayName;
        public bool needsFoundation;
        public int maxHealth;
        public List<ResourceCost> costs;
    }
    [Serializable] public sealed class GameplayCatalog
    {
        public List<RecipeDefinition> recipes;
        public List<BuildDefinition> buildings;
        public int buildingLimit = 500;
        public int gridRadius = 7;
        public double resourceRespawnSeconds = 300;
        public double harvestIntervalSeconds = 1.2;
        public RecipeDefinition Recipe(string id) => recipes.SingleOrDefault(r => r.id == id) ?? throw new InvalidOperationException("Рецепт не найден.");
        public BuildDefinition Building(string id) => buildings.SingleOrDefault(r => r.id == id) ?? throw new InvalidOperationException("Постройка не найдена.");
        public void Validate(ItemCatalog items)
        {
            if (buildingLimit < 1 || gridRadius < 1 || resourceRespawnSeconds <= 0 || harvestIntervalSeconds <= 0 ||
                !Finite(resourceRespawnSeconds) || !Finite(harvestIntervalSeconds) || recipes == null || buildings == null)
                throw new InvalidOperationException("Неверный баланс.");
            if (recipes.Select(r => r.id).Distinct().Count() != recipes.Count || buildings.Select(b => b.id).Distinct().Count() != buildings.Count)
                throw new InvalidOperationException("Повтор ID конфигурации.");
            foreach (var r in recipes)
            {
                if (string.IsNullOrWhiteSpace(r.id) || r.resultCount < 1 || r.resultDurability < 0 || r.resultDurability > 100) throw new InvalidOperationException("Неверный рецепт.");
                var item = items.Get(r.resultId);
                if (r.resultDurability > 0 && item.maxStack != 1) throw new InvalidOperationException("Инструменты не должны объединяться в стек.");
                ValidateCosts(r.costs, items);
            }
            foreach (var b in buildings)
            { if (string.IsNullOrWhiteSpace(b.id) || b.maxHealth < 1) throw new InvalidOperationException("Неверная постройка."); ValidateCosts(b.costs, items); }
        }
        private static void ValidateCosts(List<ResourceCost> costs, ItemCatalog items)
        {
            if (costs == null || costs.Count == 0 || costs.Select(c => c.itemId).Distinct().Count() != costs.Count) throw new InvalidOperationException("Неверная стоимость.");
            foreach (var c in costs) { items.Get(c.itemId); if (c.count < 1) throw new InvalidOperationException("Неверная стоимость."); }
        }
        private static bool Finite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);
        public static GameplayCatalog CreateDefault() => new GameplayCatalog
        {
            recipes = new List<RecipeDefinition>
            {
                new RecipeDefinition { id = "axe", displayName = "Каменный топор", resultId = "axe", resultCount = 1, resultDurability = 100, costs = Costs(3, 2) },
                new RecipeDefinition { id = "pickaxe", displayName = "Кирка", resultId = "pickaxe", resultCount = 1, resultDurability = 100, costs = Costs(4, 3) }
            },
            buildings = new List<BuildDefinition>
            {
                new BuildDefinition { id = "foundation", displayName = "Фундамент", maxHealth = 300, costs = Costs(4, 2) },
                new BuildDefinition { id = "wall", displayName = "Деревянная стена", needsFoundation = true, maxHealth = 200, costs = Costs(5, 0) },
                new BuildDefinition { id = "door", displayName = "Дверь базы", needsFoundation = true, maxHealth = 160, costs = Costs(6, 0) },
                new BuildDefinition { id = "workbench", displayName = "Верстак", needsFoundation = true, maxHealth = 200, costs = Costs(8, 4) }
            }
        };
        private static List<ResourceCost> Costs(int wood, int stone)
        {
            var result = new List<ResourceCost> { new ResourceCost { itemId = "wood", count = wood } };
            if (stone > 0) result.Add(new ResourceCost { itemId = "stone", count = stone });
            return result;
        }
    }

    public static class WorldFactory
    {
        public static SurvivalState Create()
        {
            var result = new SurvivalState();
            for (int i = 0; i < 10; i++) result.nodes.Add(new ResourceNodeState
            {
                id = "tree-" + i, itemId = "wood", requiredTool = "axe", x = -10 - (i % 3) * 3,
                z = -3 + (i / 3) * 4, capacity = 12, remaining = 12
            });
            for (int i = 0; i < 6; i++) result.nodes.Add(new ResourceNodeState
            {
                id = "rock-" + i, itemId = "stone", requiredTool = "pickaxe", x = 9 + (i % 3) * 3,
                z = -7 - (i / 3) * 4, capacity = 12, remaining = 12
            });
            return result;
        }
    }
    public static class SaveMigrations
    {
        public static void ToCurrent(InventoryState state)
        {
            if (state == null) throw new InvalidOperationException("Пустое сохранение.");
            if (state.schemaVersion == 1)
            { state.survival = WorldFactory.Create(); state.schemaVersion = 2; }
            if (state.schemaVersion == 2)
            { state.survival.combat = new CombatState(); state.schemaVersion = 3; }
            if (state.schemaVersion == 3) { state.survival.raid = new RaidState(); state.schemaVersion = 4; }
            if (state.schemaVersion == 4) { state.survival.hud = new PlayerHudState(); state.schemaVersion = 5; }
            if (state.schemaVersion == 5) { BaseBuildingRules.MigrateLegacy(state.survival); state.schemaVersion = 6; }
            if (state.schemaVersion == 6)
            { foreach (var building in state.survival.buildings) building.isOpen = false; state.schemaVersion = 7; }
            if (state.schemaVersion == 7) { state.survival.storageLevel = 1; state.schemaVersion = 8; }
            if (state.schemaVersion != 8) throw new InvalidOperationException("Несовместимая версия сохранения.");
        }
    }

    public static class SurvivalRules
    {
        public static void Validate(SurvivalState state, GameplayCatalog config)
        {
            if (state == null || !Finite(state.activeSeconds) || state.activeSeconds < 0 ||
                !PositionValid(state.playerX, state.playerY, state.playerZ, state.playerYaw) || state.nodes == null || state.buildings == null)
                throw new InvalidOperationException("Неверное состояние мира.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            CombatRules.Validate(state.combat);
            RaidRules.Validate(state.raid);
            PlayerHudRules.Validate(state.hud);
            if (state.storageLevel < 1 || state.storageLevel > 3) throw new InvalidOperationException("Неверный уровень склада.");
            foreach (var n in state.nodes)
            {
                if (n == null || string.IsNullOrWhiteSpace(n.id) || !ids.Add(n.id) || n.capacity < 1 || n.remaining < 0 || n.remaining > n.capacity ||
                    !Finite(n.x) || !Finite(n.z) || Math.Abs(n.x) > 30 || Math.Abs(n.z) > 30 || !Finite(n.readyAt) || !Finite(n.lastHarvestAt) || n.readyAt < 0 ||
                    (n.itemId != "wood" && n.itemId != "stone") || n.requiredTool != (n.itemId == "wood" ? "axe" : "pickaxe"))
                    throw new InvalidOperationException("Неверный ресурсный узел.");
            }
            if (state.buildings.Count > config.buildingLimit) throw new InvalidOperationException("Лимит построек.");
            var cells = new HashSet<string>(StringComparer.Ordinal);
            foreach (var b in state.buildings)
            {
                if (b == null || string.IsNullOrWhiteSpace(b.id) || !ids.Add(b.id)) throw new InvalidOperationException("Неверный ID постройки.");
                var definition = config.Building(b.definitionId);
                if (!CellValid(b.gridX, b.gridZ, config) || b.rotation < 0 || b.rotation > 1 || b.health < 0 || b.health > BaseBuildingRules.MaxHealth(b, config) ||
                    !cells.Add(b.gridX + ":" + b.gridZ + ":" + b.definitionId)) throw new InvalidOperationException("Неверная постройка.");
                if (definition.needsFoundation && !state.buildings.Any(f => f.gridX == b.gridX && f.gridZ == b.gridZ && f.definitionId == "foundation"))
                    throw new InvalidOperationException("Нет опоры.");
                if (b.isOpen && b.definitionId != "door") throw new InvalidOperationException("Открытой может быть только дверь.");
                if (b.definitionId == "door" && state.buildings.Any(other => other.definitionId == "wall" && other.gridX == b.gridX && other.gridZ == b.gridZ))
                    throw new InvalidOperationException("Стена и дверь занимают один проём.");
                if (b.definitionId == "workbench" && state.buildings.Any(other => DoorRules.IsBarrier(other) && other.gridX == b.gridX && other.gridZ == b.gridZ))
                    throw new InvalidOperationException("Верстак и барьер занимают одну ячейку.");
            }
        }

        public static void Plan(InventoryState state, InventoryCommand c, List<ContainerState> changed, GameplayCatalog config, ItemCatalog items,
            Func<ContainerState, string, int, List<ItemStack>> remove, Action<ContainerState, string, int, int> add)
        {
            var world = state.survival;
            var player = state.containers.SingleOrDefault(x => x.id == "player");
            if (player == null || c.sourceId != "player") throw new InvalidOperationException("Мировую команду выполняет персонаж.");
            if (!Finite(c.activeSeconds) || c.activeSeconds < world.activeSeconds || c.activeSeconds - world.activeSeconds > 120 ||
                !PositionValid(c.playerX, c.playerY, c.playerZ, c.playerYaw)) throw new InvalidOperationException("Неверная контрольная точка.");
            // В соло координаты берёт адаптер CharacterController. В кооперативе их будет подставлять хост.
            double elapsed = c.activeSeconds - world.activeSeconds;
            world.activeSeconds = c.activeSeconds; world.playerX = c.playerX; world.playerY = c.playerY; world.playerZ = c.playerZ; world.playerYaw = c.playerYaw;
            if (c.action == InventoryAction.AssignQuickSlot)
            { PlayerHudRules.Assign(world.hud, c.count, c.itemId); return; }
            if (c.action == InventoryAction.UpgradeStorage || c.action == InventoryAction.RepairTool)
            { WorkshopRules.Plan(state, c, changed, costs => Spend(state, world, player, costs, changed, remove)); return; }
            if (c.action == InventoryAction.SetDoor)
            { DoorRules.Set(world, c); return; }
            if (c.action == InventoryAction.UpgradeBuilding)
            {
                if (world.combat.health == 0 || world.raid.active) throw new InvalidOperationException("Улучшение недоступно в нокдауне или рейде.");
                var upgrade = world.buildings.SingleOrDefault(b => b.id == c.entityId) ?? throw new InvalidOperationException("Постройка не найдена.");
                Near(world, upgrade.gridX * 2, upgrade.gridZ * 2, 4);
                if (c.count != upgrade.level) throw new InvalidOperationException("Уровень изменился. Обновите выбор постройки.");
                var costs = BaseBuildingRules.UpgradeCosts(upgrade);
                BaseBuildingRules.Upgrade(upgrade, config);
                Spend(state, world, player, costs, changed, remove); return;
            }
            if ((int)c.action >= (int)InventoryAction.StartRaid)
            { RaidRules.Plan(state, c, add); return; }
            if ((int)c.action >= (int)InventoryAction.CombatTick)
            { CombatRules.Plan(state, c, elapsed, remove, add); return; }
            if (world.combat.health == 0 && c.action != InventoryAction.Checkpoint)
                throw new InvalidOperationException("Персонаж в нокдауне.");
            if (world.raid.active && (c.action == InventoryAction.Build || c.action == InventoryAction.Dismantle || c.action == InventoryAction.Repair || c.action == InventoryAction.Craft))
                throw new InvalidOperationException("Завершите рейд перед строительством и крафтом.");
            foreach (var node in world.nodes)
                if (node.remaining == 0 && world.activeSeconds >= node.readyAt) node.remaining = node.capacity;
            switch (c.action)
            {
                case InventoryAction.Checkpoint: return;
                case InventoryAction.Harvest:
                    var n = world.nodes.SingleOrDefault(x => x.id == c.entityId) ?? throw new InvalidOperationException("Ресурс не найден.");
                    Near(world, n.x, n.z, 2.8f);
                    if (n.remaining < 1) throw new InvalidOperationException("Ресурс восстанавливается.");
                    if (world.activeSeconds - n.lastHarvestAt < config.harvestIntervalSeconds) throw new InvalidOperationException("Слишком частая добыча.");
                    var tool = player.stacks.FirstOrDefault(s => s.itemId == n.requiredTool && s.durability > 0);
                    if (tool == null) throw new InvalidOperationException("Нужен исправный инструмент: " + n.requiredTool);
                    int amount = Math.Min(3, n.remaining);
                    add(player, n.itemId, amount, 0); tool.durability = Math.Max(0, tool.durability - 5);
                    n.remaining -= amount; n.lastHarvestAt = world.activeSeconds;
                    if (n.remaining == 0) n.readyAt = world.activeSeconds + config.resourceRespawnSeconds;
                    return;
                case InventoryAction.Craft:
                    var recipe = config.Recipe(c.definitionId);
                    Spend(state, world, player, recipe.costs, changed, remove);
                    add(player, recipe.resultId, recipe.resultCount, recipe.resultDurability); return;
                case InventoryAction.Build:
                    var definition = config.Building(c.definitionId);
                    string reason = PlacementError(world, config, c.definitionId, c.gridX, c.gridZ, c.rotation);
                    if (reason != "") throw new InvalidOperationException(reason);
                    Spend(state, world, player, definition.costs, changed, remove);
                    world.buildings.Add(new BuildingState { id = c.operationId, definitionId = definition.id, gridX = c.gridX, gridZ = c.gridZ, rotation = c.rotation, health = definition.maxHealth }); return;
                case InventoryAction.Dismantle:
                case InventoryAction.Repair:
                    var building = world.buildings.SingleOrDefault(b => b.id == c.entityId) ?? throw new InvalidOperationException("Постройка не найдена.");
                    Near(world, building.gridX * 2, building.gridZ * 2, 4);
                    if (c.action == InventoryAction.Dismantle)
                    {
                        if (building.definitionId == "foundation" && world.buildings.Any(b => b.id != building.id && b.gridX == building.gridX && b.gridZ == building.gridZ && config.Building(b.definitionId).needsFoundation))
                            throw new InvalidOperationException("Сначала разберите стену.");
                        foreach (var cost in BaseBuildingRules.InvestedCosts(building, config))
                            if (cost.count / 2 > 0) add(player, cost.itemId, cost.count / 2, 0);
                        world.buildings.Remove(building);
                    }
                    else
                    {
                        var repair = BaseBuildingRules.RepairCosts(building, config);
                        if (repair.Count == 0) throw new InvalidOperationException("Ремонт не требуется.");
                        Spend(state, world, player, repair, changed, remove); building.health = BaseBuildingRules.MaxHealth(building, config);
                    }
                    return;
                default: throw new InvalidOperationException("Неизвестная мировая команда.");
            }
        }

        public static string PlacementError(SurvivalState world, GameplayCatalog config, string definitionId, int x, int z, int rotation)
        {
            var d = config.Building(definitionId);
            if (!CellValid(x, z, config)) return "Вне территории строительства или внутри стартового дома.";
            if (rotation < 0 || rotation > 1) return "Неверный поворот.";
            if (Distance(world.playerX, world.playerZ, x * 2, z * 2) > 6) return "Подойдите ближе (до 6 м).";
            if (world.buildings.Count >= config.buildingLimit) return "Достигнут лимит построек.";
            if (world.buildings.Any(b => b.gridX == x && b.gridZ == z && b.definitionId == definitionId)) return "Ячейка уже занята.";
            if ((definitionId == "door" || definitionId == "wall") && world.buildings.Any(b => b.gridX == x && b.gridZ == z && DoorRules.IsBarrier(b)))
                return "Проём уже занят стеной или дверью.";
            if (definitionId != "foundation" && world.buildings.Any(b => b.gridX == x && b.gridZ == z && b.definitionId != "foundation" &&
                (definitionId == "workbench" || b.definitionId == "workbench"))) return "Ячейка занята верстаком или барьером.";
            if (d.needsFoundation && !world.buildings.Any(b => b.gridX == x && b.gridZ == z && b.definitionId == "foundation")) return "Сначала поставьте фундамент.";
            if (world.nodes.Any(n => Distance(n.x, n.z, x * 2, z * 2) < 2)) return "Мешает ресурсный узел.";
            if (WorldObstacle(x * 2, z * 2)) return "Мешает ящик или руины.";
            if (d.needsFoundation && (rotation == 0 ? Math.Abs(world.playerZ - z * 2) < .6 && Math.Abs(world.playerX - x * 2) < 1.4 : Math.Abs(world.playerX - x * 2) < .6 && Math.Abs(world.playerZ - z * 2) < 1.4))
                return "Персонаж мешает размещению.";
            return "";
        }
        private static bool WorldObstacle(float x, float z)
        {
            foreach (var p in new[] { new[] { -9f, 3f }, new[] { 8f, -7f }, new[] { -7f, -10f }, new[] { 0f, -5f } })
                if (Math.Abs(x - p[0]) < 1.8f && Math.Abs(z - p[1]) < 1.8f) return true;
            return x >= -12 && x <= -2 && z >= -15 && z <= -11;
        }
        private static void Spend(InventoryState state, SurvivalState world, ContainerState player, List<ResourceCost> costs,
            List<ContainerState> changed, Func<ContainerState, string, int, List<ItemStack>> remove)
        {
            var storage = state.containers.SingleOrDefault(x => x.id == "storage");
            bool canUseStorage = storage != null && Distance(world.playerX, world.playerZ, 1, 1) <= 8;
            foreach (var cost in costs)
            {
                int stored = canUseStorage ? (int)Math.Min(cost.count, storage.stacks.Where(s => s.itemId == cost.itemId).Sum(s => (long)s.count)) : 0;
                if (stored > 0)
                {
                    remove(storage, cost.itemId, stored);
                    if (!changed.Contains(storage)) changed.Add(storage);
                }
                if (cost.count > stored) remove(player, cost.itemId, cost.count - stored);
            }
        }
        private static bool CellValid(int x, int z, GameplayCatalog config) => Math.Abs((long)x) <= config.gridRadius && Math.Abs((long)z) <= config.gridRadius && !(Math.Abs((long)x) <= 2 && Math.Abs((long)z) <= 2);
        private static void Near(SurvivalState w, float x, float z, float radius)
        { if (Distance(w.playerX, w.playerZ, x, z) > radius) throw new InvalidOperationException("Подойдите ближе."); }
        private static double Distance(float x, float z, float tx, float tz) => Math.Sqrt((double)(x - tx) * (x - tx) + (double)(z - tz) * (z - tz));
        private static bool PositionValid(float x, float y, float z, float yaw) => Finite(x) && Finite(y) && Finite(z) && Finite(yaw) && Math.Abs(x) <= 30 && Math.Abs(z) <= 30 && y >= -.5 && y <= 5 && yaw >= 0 && yaw <= 360;
        private static bool Finite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);
    }
}
