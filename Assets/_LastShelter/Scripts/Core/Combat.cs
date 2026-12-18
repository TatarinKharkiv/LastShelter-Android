using System;
using System.Collections.Generic;
using System.Linq;

namespace LastShelter
{
    [Serializable] public sealed class EnemyState
    {
        public string id;
        public int kind;
        public float x;
        public float z;
        public int health;
        public double nextAttack;
        public EnemyState Copy() => (EnemyState)MemberwiseClone();
    }
    [Serializable] public sealed class CombatState
    {
        public int health = 100;
        public double downUntil;
        public double nextPlayerAttack;
        public bool hordeActive;
        public int wave;
        public double nextWaveAt;
        public int victories;
        public int pendingRewards;
        public int lastScheduledDay;
        public List<EnemyState> enemies = new List<EnemyState>();
        public CombatState Copy() => new CombatState
        {
            health = health, downUntil = downUntil, nextPlayerAttack = nextPlayerAttack, hordeActive = hordeActive,
            wave = wave, nextWaveAt = nextWaveAt, victories = victories, pendingRewards = pendingRewards,
            lastScheduledDay = lastScheduledDay, enemies = enemies.Select(e => e.Copy()).ToList()
        };
    }
    public static class CombatRules
    {
        public static void Validate(CombatState c)
        {
            if (c == null || c.health < 0 || c.health > 100 || c.wave < 0 || c.wave > 3 || c.victories < 0 || c.pendingRewards < 0 ||
                c.lastScheduledDay < 0 || !Finite(c.downUntil) || !Finite(c.nextPlayerAttack) || !Finite(c.nextWaveAt) || c.enemies == null || c.enemies.Count > 40)
                throw new InvalidOperationException("Неверное состояние боя.");
            var ids = new HashSet<string>();
            foreach (var e in c.enemies)
                if (e == null || string.IsNullOrWhiteSpace(e.id) || !ids.Add(e.id) || e.kind < 0 || e.kind > 2 || e.health < 1 || e.health > 180 ||
                    !Finite(e.x) || !Finite(e.z) || Math.Abs(e.x) > 30 || Math.Abs(e.z) > 30 || !Finite(e.nextAttack))
                    throw new InvalidOperationException("Неверный противник.");
        }
        public static void Plan(InventoryState state, InventoryCommand command, double elapsed,
            Func<ContainerState, string, int, List<ItemStack>> remove, Action<ContainerState, string, int, int> add)
        {
            var w = state.survival; var c = w.combat; var player = state.containers.Single(x => x.id == "player");
            double now = w.activeSeconds;
            switch (command.action)
            {
                case InventoryAction.StartHorde:
                    if (c.hordeActive || c.health == 0 || w.raid.active) throw new InvalidOperationException("Орда уже идёт, рейд активен или персонаж ранен.");
                    Start(c, now); return;
                case InventoryAction.Attack:
                    if (c.health == 0 || now < c.nextPlayerAttack) throw new InvalidOperationException("Атака пока недоступна.");
                    var target = c.enemies.Where(e => Distance(w.playerX, w.playerZ, e.x, e.z) <= 2.6)
                        .OrderBy(e => Distance(w.playerX, w.playerZ, e.x, e.z)).FirstOrDefault();
                    if (target == null) throw new InvalidOperationException("Нет цели в радиусе 2,6 м.");
                    if (BlockingWall(w, w.playerX, w.playerZ, target.x, target.z) != null ||
                        NavigationField.StaticBlocked((w.playerX + target.x) / 2, (w.playerZ + target.z) / 2, w))
                        throw new InvalidOperationException("Между вами препятствие.");
                    var axe = player.stacks.FirstOrDefault(s => s.itemId == "axe" && s.durability > 0);
                    target.health -= axe != null ? 38 : 14; if (axe != null) axe.durability = Math.Max(0, axe.durability - 2);
                    c.nextPlayerAttack = now + .65;
                    if (target.health <= 0) c.enemies.Remove(target);
                    CompleteWave(c, now); return;
                case InventoryAction.Heal:
                    if (c.health == 0 || c.health == 100) throw new InvalidOperationException("Сейчас нельзя использовать бинт.");
                    remove(player, "bandage", 1); c.health = Math.Min(100, c.health + 35); return;
                case InventoryAction.Respawn:
                    if (c.health != 0 || now < c.downUntil) throw new InvalidOperationException("Возрождение доступно через 45 секунд после нокдауна.");
                    c.health = 100; w.playerX = 0; w.playerY = .2f; w.playerZ = -2; c.nextPlayerAttack = now + 2;
                    foreach (var enemy in c.enemies) enemy.nextAttack = now + 5;
                    if (w.raid.active) RaidRules.Finish(w);
                    return; // Прототип использует лёгкую сложность: инвентарь не теряется.
                case InventoryAction.ClaimReward:
                    if (c.health == 0) throw new InvalidOperationException("Награда доступна после возрождения.");
                    if (w.raid.pendingCargo > 0 && !w.raid.active)
                    { add(player, "scrap", 5, 0); w.raid.pendingCargo--; return; }
                    if (c.pendingRewards == 0) throw new InvalidOperationException("Нет награды.");
                    add(player, "scrap", 3, 0); c.pendingRewards--; return;
                case InventoryAction.CombatTick:
                    // Шаг берётся из подтверждённого старого времени, не из запроса клиента.
                    double dt = Math.Min(1, Math.Max(0, elapsed));
                    int day = 1 + (int)(now / 1200);
                    RaidRules.Tick(w);
                    if (!w.raid.active && !c.hordeActive && c.health > 0 && day % 7 == 0 && now % 1200 >= 840 && c.lastScheduledDay != day)
                    { c.lastScheduledDay = day; Start(c, now); }
                    if (c.hordeActive && c.enemies.Count == 0 && now >= c.nextWaveAt) Spawn(c, now);
                    var navigation = c.enemies.Count > 0 ? new NavigationField(w) : null;
                    foreach (var enemy in c.enemies)
                    {
                        if (c.health == 0) continue;
                        double distance = Distance(enemy.x, enemy.z, w.playerX, w.playerZ);
                        float speed = enemy.kind == 1 ? 2.6f : enemy.kind == 2 ? .8f : 1.35f;
                        float amount = (float)Math.Min(Math.Max(0, distance - 1.3), speed * dt);
                        float x = enemy.x, z = enemy.z;
                        navigation.Next(enemy.x, enemy.z, out float goalX, out float goalZ);
                        double route = Distance(x, z, goalX, goalZ);
                        if (route > .01) { float step = (float)Math.Min(route, amount); x += (float)((goalX - enemy.x) / route) * step; z += (float)((goalZ - enemy.z) / route) * step; }
                        var wall = BlockingWall(w, enemy.x, enemy.z, x, z);
                        if (wall != null)
                        {
                            if (now >= enemy.nextAttack)
                            {
                                wall.health = Math.Max(0, wall.health - (enemy.kind == 2 ? 35 : 12)); enemy.nextAttack = now + 1.4;
                                if (wall.health == 0) w.buildings.Remove(wall);
                            }
                        }
                        else
                        {
                            enemy.x = x; enemy.z = z;
                            if (distance <= 1.7 && now >= enemy.nextAttack && !NavigationField.StaticBlocked((enemy.x + w.playerX) / 2, (enemy.z + w.playerZ) / 2, w) && BlockingWall(w, enemy.x, enemy.z, w.playerX, w.playerZ) == null)
                            {
                                c.health = Math.Max(0, c.health - (enemy.kind == 2 ? 18 : 7)); enemy.nextAttack = now + 1.4;
                                if (c.health == 0) c.downUntil = now + 45;
                            }
                        }
                    }
                    CompleteWave(c, now); return;
                default: throw new InvalidOperationException("Неизвестная боевая команда.");
            }
        }
        private static void Start(CombatState c, double now)
        { c.hordeActive = true; c.wave = 0; c.nextWaveAt = now + 8; }
        private static void Spawn(CombatState c, double now)
        {
            if (c.wave >= 3) return;
            c.wave++;
            int count = 2 + c.wave * 2;
            for (int i = 0; i < count; i++)
            {
                double angle = i * Math.PI * 2 / count;
                int kind = c.wave == 3 && i == 0 ? 2 : i % 3 == 0 ? 1 : 0;
                c.enemies.Add(new EnemyState { id = Guid.NewGuid().ToString("N"), kind = kind, health = kind == 2 ? 180 : kind == 1 ? 45 : 60,
                    x = (float)Math.Cos(angle) * 18, z = (float)Math.Sin(angle) * 18, nextAttack = now + 2 });
            }
        }
        private static void CompleteWave(CombatState c, double now)
        {
            if (!c.hordeActive || c.wave == 0 || c.enemies.Count != 0) return;
            if (c.wave == 3) { c.hordeActive = false; c.victories++; c.pendingRewards++; }
            else if (c.nextWaveAt <= now) c.nextWaveAt = now + 8;
        }
        private static BuildingState BlockingWall(SurvivalState w, float x, float z, float tx, float tz)
        {
            return DoorRules.Blocking(w, x, z, tx, tz);
        }
        private static double Distance(float x, float z, float tx, float tz) => Math.Sqrt((x - tx) * (x - tx) + (z - tz) * (z - tz));
        private static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);
    }
}
