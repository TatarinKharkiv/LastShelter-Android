using System;
using System.Linq;

namespace LastShelter
{
    [Serializable] public sealed class PlayerHudState
    {
        public string[] quickSlots = { "axe", "pickaxe", "bandage", "water" };
        public int tutorialFlags;
        public PlayerHudState Copy() => new PlayerHudState
        { quickSlots = quickSlots == null ? null : (string[])quickSlots.Clone(), tutorialFlags = tutorialFlags };
    }

    // HUD хранит только назначения и подтверждённые достижения, а не копии предметов.
    public static class PlayerHudRules
    {
        public const int TutorialComplete = 63;
        public static bool Supported(string id) => id == "" || id == "axe" || id == "pickaxe" || id == "bandage" || id == "water";
        public static void Validate(PlayerHudState state)
        {
            if (state == null || state.quickSlots == null || state.quickSlots.Length != 4 ||
                state.quickSlots.Any(id => !Supported(id)) || state.tutorialFlags < 0 || state.tutorialFlags > TutorialComplete)
                throw new InvalidOperationException("Неверное состояние быстрых слотов или обучения.");
        }
        public static void Assign(PlayerHudState state, int slot, string itemId)
        {
            if (slot < 0 || slot >= 4 || !Supported(itemId)) throw new InvalidOperationException("Выберите слот 1–4 и инструмент, бинт или воду.");
            state.quickSlots[slot] = itemId;
        }
        public static void Observe(InventoryState state, InventoryCommand command)
        {
            int flag = 0;
            if ((command.action == InventoryAction.Transfer || command.action == InventoryAction.TransferAll) &&
                command.targetId == "player" && command.sourceId != "storage") flag = 1;
            if (command.action == InventoryAction.Craft && command.definitionId == "axe") flag = 2;
            if (command.action == InventoryAction.Harvest) flag = 4;
            if (command.action == InventoryAction.Build && command.definitionId == "foundation") flag = 8;
            if (command.action == InventoryAction.RaidCheckpoint) flag = 16;
            if (command.action == InventoryAction.Evacuate && !state.survival.raid.active) flag = 32;
            state.survival.hud.tutorialFlags |= flag;
        }
        public static string Objective(PlayerHudState state)
        {
            string[] objectives = {
                "1/6 · Подойдите к ящику и нажмите «Собрать».",
                "2/6 · Рюкзак → крафт: топор (3 дерева, 2 камня).",
                "3/6 · Подойдите к дереву и используйте топор / «Добыть».",
                "4/6 · У дома: «Строить» → поставьте фундамент.",
                "5/6 · У склада начните рейд и заберите жёлтый груз.",
                "6/6 · Вернитесь к зелёному кругу; эвакуация через 5 секунд." };
            for (int i = 0; i < objectives.Length; i++) if ((state.tutorialFlags & (1 << i)) == 0) return objectives[i];
            return "Обучение завершено · добывайте, укрепляйте дом и переживите орду.";
        }
        public static int Count(ContainerState player, string itemId) => player.stacks.Where(s => s.itemId == itemId).Sum(s => s.count);
        public static InventoryCommand Use(InventoryState state, int slot, InventoryCommand context)
        {
            Validate(state.survival.hud);
            if (slot < 0 || slot >= 4) throw new InvalidOperationException("Нет такого быстрого слота.");
            string item = state.survival.hud.quickSlots[slot];
            var player = state.containers.Single(c => c.id == "player");
            if (item == "" || Count(player, item) == 0) throw new InvalidOperationException("Предмета нет в рюкзаке.");
            if (state.survival.combat.health == 0) throw new InvalidOperationException("Персонаж в нокдауне.");
            context.sourceId = "player";
            if (item == "bandage") context.action = InventoryAction.Heal;
            else if (item == "water")
            { context.action = InventoryAction.Consume; context.itemId = item; context.count = 1; }
            else
            {
                if (!player.stacks.Any(s => s.itemId == item && s.durability > 0)) throw new InvalidOperationException("Инструмент сломан.");
                if (item == "axe" && state.survival.combat.enemies.Any(e => Distance(context.playerX, context.playerZ, e.x, e.z) <= 2.6))
                    context.action = InventoryAction.Attack;
                else
                {
                    var node = state.survival.nodes.Where(n => n.requiredTool == item && n.remaining > 0 &&
                        Distance(context.playerX, context.playerZ, n.x, n.z) <= 2.8)
                        .OrderBy(n => Distance(context.playerX, context.playerZ, n.x, n.z)).ThenBy(n => n.id, StringComparer.Ordinal).FirstOrDefault();
                    if (node == null) throw new InvalidOperationException("Подойдите к подходящему ресурсу.");
                    context.action = InventoryAction.Harvest; context.entityId = node.id;
                }
            }
            return context;
        }
        private static double Distance(float x, float z, float tx, float tz) => Math.Sqrt((x - tx) * (x - tx) + (z - tz) * (z - tz));
    }
}
