using System;
using System.Collections.Generic;
using System.Linq;
using World.H3Grid;    // Ball（H3 球壳数据层）

namespace World.Logic;

/// <summary>
/// H3 水文（框架版）：单流向 + 汇流累积。输入逐格海拔（米，海平面 0 口径）与 Ball 邻接。
/// <para>流向：海格（elev ≤ seaLevel）= 出口；陆格取严格更低邻居中的最低者（平局取格索引最小 ⇒ 确定性；
/// 等高不走边 ⇒ 链上高程严格递减 ⇒ 无环）；无严格更低邻居 = 内流洼地（Downstream −1）。
/// 汇流：逐格支流按（高程降序、格索引升序）累加，保留浮点加法顺序；海格不传递也不接收累积。</para>
/// </summary>
public sealed class H3Hydrology
{
	/// <summary>下游格索引；−1 = 出口（海格 / 内流洼地）。</summary>
	public int[] Downstream { get; private set; } = Array.Empty<int>();

	/// <summary>汇流累积（上游格数 + 1，含自身）；海格恒 1（不入河流账）。</summary>
	public int[] FlowAccum { get; private set; } = Array.Empty<int>();

	/// <summary>海格掩码（elev ≤ seaLevel）。</summary>
	public bool[] IsOcean { get; private set; } = Array.Empty<bool>();

	/// <summary>内流洼地格数（陆格中无严格更低邻居者；湖泊/内流河语义的候选集，框架期只计数）。</summary>
	public int SinkCount { get; private set; }

	/// <summary>径流加权累积（权重 = 逐格年降水 mm；null = 未启用）。</summary>
	public float[] WeightedAccum { get; private set; } = Array.Empty<float>();

	/// <summary>水文（单流向 + 汇流累积）。cellWeight = 逐格径流权重（年降水 mm）；
	/// null = 均匀（每格 1，纯格数累积）。</summary>
	public void Generate(Ball ball, float[] elevationM, float seaLevelM, float[] cellWeight = null)
		=> Generate(new HydrologyFlowTopology(ball, elevationM, seaLevelM), cellWeight);

	internal void Generate(HydrologyFlowTopology topology, float[] cellWeight, int[] upstreamFirst = null)
	{
		int n = topology.Downstream.Length;
		float[] elevationM = topology.ElevationM;
		Downstream = topology.Downstream;
		FlowAccum = new int[n];
		WeightedAccum = new float[n];
		IsOcean = topology.IsOcean;
		SinkCount = topology.SinkCount;

		for (int i = 0; i < n; i++)
		{
			FlowAccum[i] = 1;
			WeightedAccum[i] = cellWeight != null ? cellWeight[i] : 1f;
		}

		if (upstreamFirst != null || topology.HasUnorderedHeight)
		{
			// A shared sorted traversal retains tributary addition order without rebuilding adjacency.
			// NaN also keeps the historical global sort behavior.
			IEnumerable<int> traversal = upstreamFirst;
			traversal ??= Enumerable.Range(0, n).OrderByDescending(i => elevationM[i]);
			foreach (int cell in traversal)
			{
				int target = Downstream[cell];
				if (target < 0 || IsOcean[target]) continue;
				FlowAccum[target] += FlowAccum[cell];
				WeightedAccum[target] += WeightedAccum[cell];
			}
			return;
		}

		AccumulateTributaries(elevationM);
	}

	void AccumulateTributaries(float[] elevationM)
	{
		int n = Downstream.Length;
		var firstUpstream = new int[n];
		var nextUpstream = new int[n];
		var pending = new int[n];
		Array.Fill(firstUpstream, -1);
		for (int source = 0; source < n; source++)
		{
			int target = Downstream[source];
			if (target < 0 || IsOcean[target]) continue;
			pending[target]++;
			// H3 bounds this insertion by the local degree. Equal heights retain source index order.
			ref int link = ref firstUpstream[target];
			while (link >= 0 && elevationM[link] >= elevationM[source]) link = ref nextUpstream[link];
			nextUpstream[source] = link;
			link = source;
		}

		var ready = new Queue<int>();
		for (int cell = 0; cell < n; cell++)
		{
			int target = Downstream[cell];
			if (pending[cell] == 0 && target >= 0 && !IsOcean[target]) ready.Enqueue(cell);
		}
		while (ready.TryDequeue(out int cell))
		{
			for (int source = firstUpstream[cell]; source >= 0; source = nextUpstream[source])
			{
				FlowAccum[cell] += FlowAccum[source];
				WeightedAccum[cell] += WeightedAccum[source];
			}
			int target = Downstream[cell];
			if (target >= 0 && !IsOcean[target] && --pending[target] == 0) ready.Enqueue(target);
		}
	}
}
