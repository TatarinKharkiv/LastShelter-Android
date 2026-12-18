using System;
using System.Collections.Generic;

namespace LastShelter
{
    // Общее поле направлений: один BFS для всех врагов вместо поиска пути каждым врагом.
    // Динамические стены не блокируют поле: орда подойдёт к ним и разрушит.
    public sealed class NavigationField
    {
        private const int Size = 59, Offset = 29;
        private readonly int[,] costs = new int[Size, Size];
        private readonly bool[,] blocked = new bool[Size, Size];
        private readonly float targetX, targetZ;
        private static readonly int[] DX = { 1, -1, 0, 0 }, DZ = { 0, 0, 1, -1 };
        public NavigationField(SurvivalState world)
        {
            targetX = world.playerX; targetZ = world.playerZ;
            for (int x = 0; x < Size; x++) for (int z = 0; z < Size; z++)
            { costs[x,z] = int.MaxValue; blocked[x,z] = StaticBlocked(x - Offset, z - Offset, world); }
            int tx = Cell(targetX), tz = Cell(targetZ);
            if (blocked[tx,tz])
            {
                double best = double.MaxValue;
                for (int x = 0; x < Size; x++) for (int z = 0; z < Size; z++)
                {
                    double d = (x - Cell(targetX)) * (x - Cell(targetX)) + (z - Cell(targetZ)) * (z - Cell(targetZ));
                    if (!blocked[x,z] && d < best) { best = d; tx = x; tz = z; }
                }
            }
            var queue = new Queue<int>(); costs[tx,tz] = 0; queue.Enqueue(tx * Size + tz);
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue(), x = cell / Size, z = cell % Size;
                for (int i = 0; i < 4; i++)
                {
                    int nx = x + DX[i], nz = z + DZ[i];
                    if (nx < 0 || nz < 0 || nx >= Size || nz >= Size || blocked[nx,nz] || costs[nx,nz] != int.MaxValue) continue;
                    costs[nx,nz] = costs[x,z] + 1; queue.Enqueue(nx * Size + nz);
                }
            }
        }
        public void Next(float x, float z, out float nextX, out float nextZ)
        {
            int cx = Cell(x), cz = Cell(z), best = costs[cx,cz]; nextX = x; nextZ = z;
            if (best == 0) { if (!blocked[Cell(targetX),Cell(targetZ)]) { nextX = targetX; nextZ = targetZ; } return; }
            for (int i = 0; i < 4; i++)
            {
                int nx = cx + DX[i], nz = cz + DZ[i];
                if (nx < 0 || nz < 0 || nx >= Size || nz >= Size || costs[nx,nz] >= best) continue;
                best = costs[nx,nz]; nextX = nx - Offset; nextZ = nz - Offset;
            }
        }
        private static int Cell(float n) => Math.Max(0, Math.Min(Size - 1, (int)Math.Round(n) + Offset));
        public static bool StaticBlocked(float x, float z, SurvivalState w)
        {
            if (Math.Abs(z - 3.5f) < .65f && Math.Abs(x) < 4.5f) return true;
            if (Math.Abs(x - 4) < .65f && Math.Abs(z) < 4) return true;
            if (Math.Abs(x - 1) < 1.35f && Math.Abs(z - 1) < 1) return true;
            foreach (var p in new[] { new[] { -9f, 3f }, new[] { 8f, -7f }, new[] { -7f, -10f }, new[] { 0f, -5f } })
                if (Math.Abs(x - p[0]) < 1 && Math.Abs(z - p[1]) < 1) return true;
            if (x > -11.5f && x < -2.5f && Math.Abs(z + 13) < 1) return true;
            foreach (var n in w.nodes) if (n.remaining > 0 && Math.Abs(x - n.x) < 1 && Math.Abs(z - n.z) < 1) return true;
            foreach (var b in w.buildings) if (b.definitionId == "workbench" && Math.Abs(x - b.gridX * 2) < 1 && Math.Abs(z - b.gridZ * 2) < 1) return true;
            return false;
        }
    }
}
