using System;
using Godot;
using World.H3Grid;

namespace World.Logic;

/// <summary>为静态外流区选择汇流点。只在路由计划构造期间运行，径流和季节分量共用最终流向。</summary>
internal static class ValleyConfluence
{
	const double ChannelAreaKm2 = 12_000;
	const float ValleyReliefM = 55;
	const float CoastalReliefM = 120;

	internal static void Connect(Ball ball, ReadOnlySpan<float> elevation, Span<int> next,
		ReadOnlySpan<bool> ocean, ReadOnlySpan<int> order, float sea, double[] upstream)
	{
		var area = ball.ExactCellAreasKm2;
		var drainsToSea = new bool[next.Length];
		var valleySupport = new double[next.Length];
		var principalInflow = PrincipalInflows(ball, next, ocean, upstream);
		var outlet = new int[next.Length];
		Array.Fill(outlet, -1);
		double carry = Math.Exp(-SpatialScale.Of(ball).NeighborCenterKm / 135.0);
		// 先确定下游，再只从已确认有海洋出口的低邻格中选择。内流盆地不参与。
		for (int k = order.Length - 1; k >= 0; k--)
		{
			int cell = order[k];
			int target = next[cell];
			if (target < 0) continue;
			bool coast = ocean[target];
			if (!coast && !drainsToSea[target]) continue;
			drainsToSea[cell] = true;
			outlet[cell] = coast ? cell : outlet[target];
			// 低地沿下游谷道回传汇水优势，约 135 km 衰减一次。高岸和陡坎隔断影响。
			double local = ChannelWeight(upstream[cell]);
			valleySupport[cell] = local;

			// 海岸的可用落差止于海平面，陡岸保留直接入海的路径。
			float floor = coast ? sea : elevation[target];
			if (elevation[cell] - floor > CoastalReliefM) continue;
			if (!coast) valleySupport[cell] = Math.Max(local, carry * valleySupport[target]);
			bool lowland = elevation[cell] - sea <= 180 && carry > 0.45;
			if (!coast && upstream[cell] < ChannelAreaKm2 && !lowland) continue;
			double ownArea = upstream[cell] + area[cell];
			// 比较各河槽从别处获得的汇水面积，扣掉原下游中来自本支流的部分。
			double support = coast ? 0 : Math.Max(0, upstream[target] - ownArea);
			float relief = coast ? CoastalReliefM : ValleyReliefM;
			double best = floor - relief * ChannelWeight(support);
			int incoming = principalInflow[cell];
			if (coast && lowland && upstream[cell] < ChannelAreaKm2) best += 18;
			if (!coast)
				best += TurnCost(ball, incoming, cell, target, next[target])
					- 12 * carry * valleySupport[target];
			foreach (int j in ball.CellNeighbors[cell])
			{
				if (j == target || !drainsToSea[j] || elevation[j] >= elevation[cell]) continue;
				double attraction = ChannelWeight(upstream[j]);
				if (coast)
				{
					// 只能借用直接入海的低岸，禁止沿岸逐格串联。大河口不被同级邻河吸走。
					if (!ocean[next[j]]) continue;
					if (upstream[j] < ownArea && !(lowland && upstream[j] > 0 && upstream[j] >= upstream[cell]
						&& upstream[cell] < ChannelAreaKm2 && elevation[j] - sea < 40)) continue;
				}
				else
				{
					if (next[j] == target) continue;
					int receiver = outlet[j], original = outlet[target];
					// 可沿同侧的低缓支谷提前并口。只允许小流域借道，越过陡坡或分水岭无效。
					bool sharedOutlet = lowland && original != receiver && !ocean[next[j]]
						&& upstream[original] < 60_000 && upstream[receiver] > Math.Max(18_000, 2 * upstream[original])
						&& valleySupport[j] >= 0.28 && elevation[j] - floor <= 24;
					if (sharedOutlet) attraction = Math.Max(attraction, carry * valleySupport[j]);
					else if (upstream[j] < ChannelAreaKm2 && (valleySupport[j] < 0.42 || upstream[j] < ownArea)) continue;
				}
				double score = elevation[j] - relief * attraction;
				if (!coast)
					score += TurnCost(ball, incoming, cell, j, next[j]) - 12 * carry * valleySupport[j];
				if (score >= best) continue;
				best = score;
				next[cell] = j;
			}
			if (next[cell] != target)
			{
				valleySupport[cell] = Math.Max(local, carry * valleySupport[next[cell]]);
				outlet[cell] = outlet[next[cell]];
			}
		}
	}

	static int[] PrincipalInflows(Ball ball, ReadOnlySpan<int> next, ReadOnlySpan<bool> ocean, double[] upstream)
	{
		var area = ball.ExactCellAreasKm2;
		var incoming = new int[upstream.Length];
		Array.Fill(incoming, -1);
		for (int cell = 0; cell < incoming.Length; cell++)
		{
			int target = next[cell];
			if (target < 0 || ocean[target]) continue;
			int other = incoming[target];
			if (other < 0 || upstream[cell] + area[cell] > upstream[other] + area[other])
				incoming[target] = cell;
		}
		return incoming;
	}

	// 只用球面切向比较两段的方向，跨日期线和极区也保持连续。
	static double TurnCost(Ball ball, int incoming, int cell, int next, int after)
	{
		var dirs = ball.CellDirs;
		Vector3 axis = dirs[cell].Cross(dirs[next]).Normalized();
		double turn = incoming < 0 ? 0 : 1 - axis.Dot(dirs[incoming].Cross(dirs[cell]).Normalized());
		if (after >= 0) turn += 1 - axis.Dot(dirs[next].Cross(dirs[after]).Normalized());
		return 7 * turn;
	}

	static double ChannelWeight(double upstreamKm2) => upstreamKm2 / (ChannelAreaKm2 + upstreamKm2);
}
