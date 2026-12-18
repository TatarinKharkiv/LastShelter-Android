using System;
using System.Linq;

namespace LastShelter
{
    public static class DoorRules
    {
        public static bool IsBarrier(BuildingState b) => b.definitionId == "wall" || b.definitionId == "door";
        public static bool Blocks(BuildingState b) => IsBarrier(b) && b.health > 0 && !(b.definitionId == "door" && b.isOpen);
        // Общая расширенная область для боя и безопасного закрывания вокруг капсулы персонажа.
        public static bool Occupied(BuildingState b, float x, float z)
        {
            float hx = b.rotation == 0 ? 1.25f : .45f, hz = b.rotation == 0 ? .45f : 1.25f;
            return Math.Abs(x - b.gridX * 2) <= hx && Math.Abs(z - b.gridZ * 2) <= hz;
        }
        public static BuildingState Blocking(SurvivalState world, float x, float z, float tx, float tz)
        {
            foreach (var b in world.buildings.Where(Blocks))
            {
                float hx = b.rotation == 0 ? 1.25f : .45f, hz = b.rotation == 0 ? .45f : 1.25f;
                double start = 0, end = 1;
                if (Clip(x, tx - x, b.gridX * 2 - hx, b.gridX * 2 + hx, ref start, ref end) &&
                    Clip(z, tz - z, b.gridZ * 2 - hz, b.gridZ * 2 + hz, ref start, ref end)) return b;
            }
            return null;
        }
        private static bool Clip(double origin, double delta, double minimum, double maximum, ref double start, ref double end)
        {
            if (Math.Abs(delta) < 1e-9) return origin >= minimum && origin <= maximum;
            double a = (minimum - origin) / delta, b = (maximum - origin) / delta;
            if (a > b) { double swap = a; a = b; b = swap; }
            start = Math.Max(start, a); end = Math.Min(end, b); return start <= end;
        }
        public static void Set(SurvivalState world, InventoryCommand command)
        {
            if (world.combat.health == 0 || world.raid.active) throw new InvalidOperationException("Дверь недоступна в рейде или нокдауне.");
            var door = world.buildings.SingleOrDefault(b => b.id == command.entityId && b.definitionId == "door")
                ?? throw new InvalidOperationException("Дверь не найдена.");
            double dx = world.playerX - door.gridX * 2, dz = world.playerZ - door.gridZ * 2;
            if (dx * dx + dz * dz > 9) throw new InvalidOperationException("Подойдите к двери на расстояние до 3 м.");
            if (door.health <= 0) throw new InvalidOperationException("Дверь разрушена.");
            if (command.count < 0 || command.count > 1 || command.definitionId != (door.isOpen ? "open" : "closed"))
                throw new InvalidOperationException("Состояние двери изменилось. Обновите выбор.");
            bool open = command.count == 1;
            if (open == door.isOpen) throw new InvalidOperationException("Дверь уже в этом состоянии.");
            if (!open && (Occupied(door, world.playerX, world.playerZ) || world.combat.enemies.Any(e => Occupied(door, e.x, e.z))))
                throw new InvalidOperationException("Проём занят персонажем или врагом.");
            door.isOpen = open;
        }
    }
}
