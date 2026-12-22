using Godot;
using System;
using System.Collections.Generic;
using System.Threading;
using World.H3Grid;
using World.Utils.H3;

namespace World.Render;

/// <summary>相邻格的共享边绕向相反，按端点字典序只保留其中一条。格角与点选描边共用环序。</summary>
internal static class CellBorderGeometry
{
    const int BatchSize = 32768;

    internal static Vector3[][] Build(Ball ball, CancellationToken token)
    {
        var batches = new List<Vector3[]>();
        var batch = new Vector3[BatchSize];
        var vertexIds = new ulong[6];
        Span<Vector3> corners = stackalloc Vector3[6];
        int used = 0;
        for (int cell = 0; cell < ball.CellIds.Length; cell++)
        {
            if ((cell & 255) == 0) token.ThrowIfCancellationRequested();
            var ids = H3.ReadCellVertices(ball.CellIds[cell], vertexIds);
            var ring = corners[..ids.Length];
            CellQuery.OrderRing(ids, ball.CellDirs[cell], ball.Vertices, ring);
            for (int i = 0; i < ring.Length; i++)
            {
                Vector3 a = ring[i], b = ring[(i + 1) % ring.Length];
                if (a >= b) continue;
                batch[used++] = a * ball.Radius;
                batch[used++] = b * ball.Radius;
                if (used < BatchSize) continue;
                batches.Add(batch);
                batch = new Vector3[BatchSize];
                used = 0;
            }
        }
        if (used > 0) batches.Add(batch[..used]);
        return batches.ToArray();
    }
}
