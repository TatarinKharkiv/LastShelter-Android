using System;
using System.Linq;

namespace LastShelter
{
    [Serializable] public sealed class RaidState
    {
        public bool active;
        public bool checkpoint;
        public double deadline;
        public double extractAt;
        public int completions;
        public int pendingCargo;
        public RaidState Copy() => (RaidState)MemberwiseClone();
    }
    public static class RaidRules
    {
        public static void Validate(RaidState r)
        {
            if (r == null || double.IsNaN(r.deadline) || double.IsInfinity(r.deadline) || r.deadline < 0 ||
                double.IsNaN(r.extractAt) || double.IsInfinity(r.extractAt) || r.extractAt < 0 || r.completions < 0 || r.pendingCargo < 0)
                throw new InvalidOperationException("Неверное состояние рейда.");
        }
        public static void Plan(InventoryState s, InventoryCommand c, Action<ContainerState, string, int, int> add)
        {
            var w = s.survival; var r = w.raid;
            if (r.active && Distance(w, 18, -20) > 2.5) r.extractAt = 0;
            if (w.combat.health == 0) throw new InvalidOperationException("Персонаж в нокдауне.");
            switch (c.action)
            {
                case InventoryAction.StartRaid:
                    if (r.active || w.combat.hordeActive || w.combat.enemies.Count > 0 || Distance(w, 1, 1) > 5)
                        throw new InvalidOperationException("Начните рейд возле склада, вне боя.");
                    r.active = true; r.checkpoint = false; r.deadline = w.activeSeconds + 300; r.extractAt = 0;
                    w.playerX = 18; w.playerZ = -20;
                    for (int i = 0; i < 5; i++) w.combat.enemies.Add(new EnemyState
                    { id = Guid.NewGuid().ToString("N"), x = 17 + i * 1.6f, z = -15 + i % 2 * 3, health = i == 4 ? 100 : 45, kind = i == 4 ? 2 : 0, nextAttack = w.activeSeconds + 4 });
                    return;
                case InventoryAction.RaidCheckpoint:
                    if (!r.active || r.checkpoint || w.activeSeconds > r.deadline || Distance(w, 23, -12) > 2.5)
                        throw new InvalidOperationException("Подойдите к грузу (23, −12) до конца таймера.");
                    r.checkpoint = true; r.pendingCargo++; return;
                case InventoryAction.Evacuate:
                    if (!r.active || !r.checkpoint || Distance(w, 18, -20) > 2.5 || w.activeSeconds > r.deadline)
                        throw new InvalidOperationException("Нужен груз и точка эвакуации (18, −20).");
                    if (r.extractAt == 0) { r.extractAt = w.activeSeconds + 5; return; }
                    if (w.activeSeconds < r.extractAt) throw new InvalidOperationException("Удерживайтесь в зоне эвакуации 5 секунд.");
                    r.completions++; Finish(w); return;
                case InventoryAction.AbortRaid:
                    if (!r.active) throw new InvalidOperationException("Рейд не запущен.");
                    Finish(w); return; // Защищённый груз остаётся ожидающей наградой.
                default: throw new InvalidOperationException("Неизвестная команда рейда.");
            }
        }
        public static void Tick(SurvivalState w)
        {
            var r = w.raid;
            if (!r.active) return;
            if (Distance(w, 18, -20) > 2.5) r.extractAt = 0;
            if (w.activeSeconds > r.deadline) Finish(w);
        }
        public static void Finish(SurvivalState w)
        { w.raid.active = false; w.raid.extractAt = 0; w.combat.enemies.Clear(); w.playerX = 0; w.playerY = .2f; w.playerZ = -2; }
        private static double Distance(SurvivalState w, float x, float z) => Math.Sqrt((w.playerX - x) * (w.playerX - x) + (w.playerZ - z) * (w.playerZ - z));
    }
}
