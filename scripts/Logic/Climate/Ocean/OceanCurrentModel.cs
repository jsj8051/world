using System;
using System.Threading;
using Godot;
using World.Data;

namespace World.Logic;

/// <summary>
/// 表层洋流：流函数法 + 多因素驱动（风应力旋度、科里奥利 β、热成风、海岸边界）。
/// <para>解一次球面泊松方程 <c>∇²ψ = curl(τ)</c>（陆地 ψ=0 作为绕流边界），ψ 的等值线就是流线：
/// 信风带推出副热带环流（gyre），大陆边界让洋流绕行，西边界自然强化。
/// 方向 = ψ 梯度旋转 90°，冷暖 = 经向热输送（向极暖流 / 向赤道寒流，∝ 经向温度梯度），强度随 |∇ψ| 增大。</para>
/// <para>这是诊断法：没有时间步进、没有盐度 / 温跃层，只回答"表层水往哪流、冷暖如何"。</para>
/// <para>用法：<c>new OceanCurrentModel().Compute(grid, spec, PrevailingWind.BuildAll(grid.Dirs, 1f, true))</c>；
/// <c>Direction[i]</c> 只有海格有值，陆地为零。</para>
/// </summary>
public sealed class OceanCurrentModel
{
	/// <summary>按原格序提取参与求解的海格，供同一次气候重建的两遍洋流共用。</summary>
	internal static int[] BuildRelaxationCells(ClimateGrid grid)
	{
		int count = 0;
		for (int i = 0; i < grid.Count; i++)
			if (!grid.Land[i] && grid.Neighbors[i] is { Length: >= 3 }) count++;

		var cells = new int[count];
		int next = 0;
		for (int i = 0; i < grid.Count; i++)
			if (!grid.Land[i] && grid.Neighbors[i] is { Length: >= 3 }) cells[next++] = i;
		return cells;
	}

	/// <summary>逐格洋流方向（单位切向量；陆地 / 涡旋中心为零）。</summary>
	public Vector3[] Direction { get; private set; } = Array.Empty<Vector3>();

	/// <summary>逐格冷暖 ∈ [−1, 1]：+1 向极暖流、−1 向赤道寒流、0 = 陆地或静水。
	/// 幅度已乘经向温度梯度权重（∝ |sin lat|）⇒ 赤道附近恒趋 0（那里"向极"无定义）。</summary>
	public float[] Warmth { get; private set; } = Array.Empty<float>();

	/// <summary>逐格强度 ∈ [0.3, 1]（0 = 陆地 / 无流）：西边界强化流满值，开阔大洋弱流 0.3。</summary>
	public float[] Strength { get; private set; } = Array.Empty<float>();

	/// <summary>流函数 ψ（等值线即流线；诊断 / 显示用，不是温度输入）。</summary>
	public float[] Psi { get; private set; } = Array.Empty<float>();

	/// <summary>SOR 实际用掉的迭代数（未收敛时诊断用）。</summary>
	public int IterationsUsed { get; private set; }

	/// <summary>最后一次求解的残差上界（诊断用；&gt;1e-4 说明 ψ 尚未成形，洋流会偏弱）。</summary>
	public float Residual { get; private set; }

	/// <summary>从已保存的洋流列装配：方向（单位切向量或零）/ 冷暖 / 强度逐位复制，不重算，三列须等长。
	/// <see cref="Psi"/>、<see cref="IterationsUsed"/>、<see cref="Residual"/> 是求解状态而非结果
	///（只有生成路径的热启动读 ψ，显示/查询不读），故保持空白。
	/// 输入为 null、长度不一致或含非有限值时抛 <see cref="ArgumentException"/>。</summary>
	internal static OceanCurrentModel FromSaved(Vector3[] direction, float[] warmth, float[] strength)
	{
		if (direction == null) throw new ArgumentNullException(nameof(direction));
		if (warmth == null) throw new ArgumentNullException(nameof(warmth));
		if (strength == null) throw new ArgumentNullException(nameof(strength));

		int cells = direction.Length;
		if (warmth.Length != cells)
			throw new ArgumentException($"洋流冷暖长度 {warmth.Length} ≠ 格数 {cells}", nameof(warmth));
		if (strength.Length != cells)
			throw new ArgumentException($"洋流强度长度 {strength.Length} ≠ 格数 {cells}", nameof(strength));

		return new OceanCurrentModel
		{
			Direction = CopyDirections(direction),
			Warmth = CopyFinite(warmth, "洋流冷暖"),
			Strength = CopyFinite(strength, "洋流强度"),
		};
	}

	static Vector3[] CopyDirections(Vector3[] source)
	{
		var copy = new Vector3[source.Length];
		for (int i = 0; i < source.Length; i++)
		{
			Vector3 value = source[i];
			if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
				throw new ArgumentException($"洋流方向[{i}] 不是有限数");
			copy[i] = value;
		}
		return copy;
	}

	static float[] CopyFinite(float[] source, string label)
	{
		var copy = new float[source.Length];
		for (int i = 0; i < source.Length; i++)
		{
			if (!float.IsFinite(source[i])) throw new ArgumentException($"{label}[{i}] 不是有限数");
			copy[i] = source[i];
		}
		return copy;
	}

	/// <summary>风应力旋度的降噪遍数（格尺度抖动不是洋流）。</summary>
	const int CurlSmoothPasses = 8;

	/// <summary>流函数的降噪遍数（未收敛残差留在格尺度上）。</summary>
	const int PsiSmoothPasses = 4;

	/// <param name="grid">气候网格视图。</param>
	/// <param name="spec">气候配置（洋流组旋钮）。</param>
	/// <param name="wind">驱动风场（逐格切向向量；null = 用盛行风）。</param>
	/// <param name="oceanTempC">海洋温度场（热成风项；null = 只用风应力）。</param>
	/// <param name="initialPsi">上一次求解的 ψ（热启动：第二遍只改右端项；null = 从零起）。</param>
	/// <param name="iterationCap">SOR 迭代上限（0 = 按 <see cref="ClimateSpec.OceanIterations"/> × √格数 推，封顶 600）。
	/// 显式给值时以它为准（基准解 40 遍、存档场 100 遍）；这是同一雕刻轮内的数值求解遍数，
	/// 不是时间步长，也不是雕刻轮次。</param>
	public void Compute(ClimateGrid grid, ClimateSpec spec, Vector3[] wind, float[] oceanTempC,
		float[] initialPsi = null, int iterationCap = 0)
		=> Compute(grid, spec, wind, oceanTempC, initialPsi, iterationCap, null, CancellationToken.None);

	internal void Compute(ClimateGrid grid, ClimateSpec spec, Vector3[] wind, float[] oceanTempC,
		float[] initialPsi, int iterationCap, int[] relaxationCells, CancellationToken cancellation,
		float[] windCurl = null)
	{
		if (grid == null) throw new ArgumentNullException(nameof(grid));
		if (spec == null) throw new ArgumentNullException(nameof(spec));

		int n = grid.Count;
		Direction = new Vector3[n];
		Warmth = new float[n];
		Strength = new float[n];
		Psi = new float[n];
		var land = grid.Land;
		var neighbors = grid.Neighbors;

		var stress = windCurl == null ? wind ?? PrevailingWind.BuildAll(grid.Dirs, spec.RotationSpeed, spec.Prograde) : null;
		var thermalWind = ThermalWindGradient(grid, oceanTempC, spec.OceanThermalWindWeight);

		if (initialPsi != null && initialPsi.Length == n)
			Array.Copy(initialPsi, Psi, n);

		// 风应力旋度：沿邻居多边形环路积分 ∮ wind·dl，再除以环面积（用邻居数近似）。
		// β 效应（Sverdrup）低纬放大：curl /= cos(lat)^betaScale —— 副热带环流主轴因此偏赤道侧。
		var curl = new float[n];
		for (int i = 0; i < n; i++)
		{
			if (land[i]) continue;
			var nbs = neighbors[i];
			if (nbs == null || nbs.Length < 3) continue;

			float c = 0f;
			for (int j = 0; j < nbs.Length; j++)
			{
				int a = nbs[j];
				int b = nbs[(j + 1) % nbs.Length];
				var local = stress == null ? thermalWind[a] : stress[a] + thermalWind[a];
				c += local.Dot(grid.Dirs[b] - grid.Dirs[a]);
			}
			curl[i] = c / nbs.Length + (windCurl?[i] ?? 0);

			if (spec.OceanBetaScale > 0f)
			{
				float beta = MathF.Max(MathF.Cos(grid.LatRad(i)), 0.15f);
				curl[i] /= MathF.Pow(beta, spec.OceanBetaScale);
			}
		}

		// 降噪：离散环路积分在不规则五/六边形上带格尺度抖动，而洋流是千公里级的场。
		// 不抹掉它，ψ 会解成一堆小涡（粒子图上像一团乱麻）。纯数值处理，不改物理假设。
		SmoothInPlace(curl, grid, land, CurlSmoothPasses);

		// 分辨率越大，一次 SOR 只能把信息推过一格 ⇒ 域直径变大后需要的遍数 ∝ √n。
		// res4（537 跳半径）下 600 遍仍到不了 1e-5（实测残差 ~1e-4），所以 ψ 是准静态近似
		// 而不是收敛解：环流形态与方向可信，强度绝对值偏弱。要精确解须换多重网格。
		int targetIterations = iterationCap > 0
			? iterationCap
			: (int)(spec.OceanIterations * MathF.Sqrt(n / 10242f));
		// 显式给值时尊重调用方的雕刻预算；自动档才用 OceanIterations 作下限。
		targetIterations = Math.Clamp(targetIterations, iterationCap > 0 ? 1 : spec.OceanIterations, 600);

		float omega = spec.OceanSorOmega;
		float maxErr = 0f;
		IterationsUsed = 0;
		relaxationCells ??= BuildRelaxationCells(grid);
		var psi = Psi;
		bool needsInitialLandReset = false;
		if (initialPsi != null)
			for (int i = 0; i < n; i++)
				if (land[i] && psi[i] != 0f) { needsInitialLandReset = true; break; }

		for (int iter = 0; iter < targetIterations; iter++)
		{
			cancellation.ThrowIfCancellationRequested();
			maxErr = 0f;
			// 若热启动给了非零陆格，第一遍按原格序清零。其余遍只访问可求解的海格。
			bool resetLand = iter == 0 && needsInitialLandReset;
			int count = resetLand ? n : relaxationCells.Length;
			for (int row = 0; row < count; row++)
			{
				int i = resetLand ? row : relaxationCells[row];
				if (resetLand && land[i]) { psi[i] = 0f; continue; }
				int[] adjacent = neighbors[i];
				if (resetLand && (adjacent == null || adjacent.Length < 3)) continue;

				float sum = 0f;
				if (adjacent.Length == 6)
				{
					sum += psi[adjacent[0]];
					sum += psi[adjacent[1]];
					sum += psi[adjacent[2]];
					sum += psi[adjacent[3]];
					sum += psi[adjacent[4]];
					sum += psi[adjacent[5]];
				}
				else foreach (int nb in adjacent) sum += psi[nb];
				float old = psi[i];
				float gaussSeidel = (sum - curl[i]) / adjacent.Length;
				float next = old + omega * (gaussSeidel - old);
				float err = MathF.Abs(next - old);
				if (err > maxErr) maxErr = err;
				psi[i] = next;
			}
			IterationsUsed = iter + 1;
			if (maxErr < 1e-5f) break;
		}
		Residual = maxErr;

		// ψ 再降噪：不收敛的残差留在格尺度上，直接求梯度会得到抖动方向。
		SmoothInPlace(Psi, grid, land, PsiSmoothPasses);

		// 方向与强度：ψ 梯度旋转 90°（∇ψ × r）就是等值线切向；|∇ψ| 越大流越强（西边界强化由此涌现）。
		float gridRatio = MathF.Max(0.5f, MathF.Sqrt(n / 10242f));
		for (int i = 0; i < n; i++)
		{
			if (land[i]) continue;
			var nbs = neighbors[i];
			if (nbs == null || nbs.Length < 3) continue;

			var gradient = Vector3.Zero;
			foreach (int nb in nbs)
			{
				var edge = grid.Dirs[nb] - grid.Dirs[i];
				float len = edge.Length();
				if (len < 1e-9f) continue;
				gradient += (Psi[nb] - Psi[i]) * (edge / len);
			}

			var gyre = gradient.Cross(grid.Dirs[i]);
			float gyreWeight = MathF.Min(1f, gradient.Length() * spec.OceanStrengthGain * gridRatio);
			if (gyre.LengthSquared() > 1e-12f)
			{
				Direction[i] = gyre.Normalized();
				Strength[i] = 0.3f + gyreWeight * 0.7f;
			}
		}

		// 冷暖 = 经向热输送：向极流（水来自暖处）= 暖流，向赤道流（水来自冷处）= 寒流。
		// 输送量 ∝ 流速 × 经向温度梯度，而梯度 ∝ |sin lat|（赤道为 0、向极增大）——
		// 所以必须乘这个权重：只取向极的符号会让"向极"在赤道翻转，同一条洋流在两侧
		// 一暖一冷，海温沿赤道整圈出现 ±5 °C 台阶。
		// 归一化到 45°（该纬度冷暖判读最强）⇒ 中高纬读数不变，只收掉热带与赤道的假台阶。
		float gradientNorm = 1f / MathF.Sin(MathF.PI / 4f);
		for (int i = 0; i < n; i++)
		{
			if (land[i] || Direction[i].LengthSquared() < 1e-12f) continue;

			var r = grid.Dirs[i];
			float lat = grid.LatRad(i);
			float lon = MathF.Atan2(r.Z, r.X);
			float sinLat = MathF.Sin(lat), cosLat = MathF.Cos(lat);

			// 北向切向量（解析式；极点处退化成任意水平方向，仍然可用）。
			var north = new Vector3(-sinLat * MathF.Cos(lon), cosLat, -sinLat * MathF.Sin(lon));
			var towardPole = lat >= 0f ? north : -north;

			float transport = MathF.Min(1f, MathF.Abs(sinLat) * gradientNorm);
			float poleComponent = Direction[i].Dot(towardPole);
			Warmth[i] = Math.Clamp(poleComponent * 3f * transport, -1f, 1f);
		}
	}

	/// <summary>
	/// 沿岸冷暖：海格取冷暖乘强度，陆格沿距海递增方向平均传播，e 折 500 km；1500 到 2000 km
	/// 平滑衰减至零，不模拟风向或山脉屏障。用法：<c>ocean.BuildCoastalWarmth(grid)</c>。
	/// </summary>
	public float[] BuildCoastalWarmth(ClimateGrid grid)
	{
		if (grid == null) throw new ArgumentNullException(nameof(grid));
		const double decayKm = 500.0;
		const double taperStartKm = 1500.0;
		const double limitKm = 2000.0;
		int n = grid.Count;
		var warmth = new float[n];
		var queue = new int[n];
		var queued = new bool[n];
		int head = 0, tail = 0;
		double retentionPerHop = Math.Exp(-grid.NeighborKm / decayKm);

		for (int i = 0; i < n; i++)
		{
			if (grid.Land[i]) continue;
			warmth[i] = Warmth[i] * Strength[i];
			queue[tail++] = i;
			queued[i] = true;
		}

		// 多源 FIFO 保证整层先于下一层完成，不能在发现陆格时立即取邻居平均。
		while (head < tail)
		{
			int cell = queue[head++];
			int distanceHops = grid.DistToCoast[cell];
			if (grid.Land[cell])
			{
				double sum = 0.0;
				int count = 0;
				foreach (int neighbor in grid.Neighbors[cell])
				{
					int neighborHops = grid.DistToCoast[neighbor];
					if (neighborHops >= distanceHops || (grid.Land[neighbor] && neighborHops <= 0)) continue;
					sum += warmth[neighbor];
					count++;
				}
				if (count > 0) warmth[cell] = (float)(sum / count * retentionPerHop);
			}

			foreach (int neighbor in grid.Neighbors[cell])
			{
				if (queued[neighbor] || !grid.Land[neighbor]) continue;
				int neighborHops = grid.DistToCoast[neighbor];
				if (neighborHops != distanceHops + 1 || neighborHops * grid.NeighborKm >= limitKm) continue;
				queued[neighbor] = true;
				queue[tail++] = neighbor;
			}
		}

		// 截断窗只作用于输出，不能逐层重复相乘，否则衰减会随网格分辨率变化。
		for (int i = 0; i < n; i++)
		{
			if (!grid.Land[i]) continue;
			double distanceKm = grid.DistToCoast[i] * grid.NeighborKm;
			double taper = Math.Clamp((distanceKm - taperStartKm) / (limitKm - taperStartKm), 0.0, 1.0);
			warmth[i] *= (float)(1.0 - taper * taper * (3.0 - 2.0 * taper));
		}
		return warmth;
	}

	/// <summary>
	/// 采用本轮唯一的沿岸冷暖场作为对外 warmth：让温度、月降水、洋流展示与生物群系同源。
	/// 存档场求解只更新方向 / 强度 / 流函数，不再提供第二份冷暖。
	/// </summary>
	internal void AdoptWarmth(float[] warmth)
	{
		if (warmth == null) throw new ArgumentNullException(nameof(warmth));
		if (warmth.Length != Direction.Length)
			throw new ArgumentException($"冷暖场长度 {warmth.Length} ≠ 格数 {Direction.Length}", nameof(warmth));
		Warmth = CopyFinite(warmth, "洋流冷暖");
	}

	/// <summary>海洋格上的原地邻居平均（陆地保持 0）：给 curl / ψ 降噪用。</summary>
	static void SmoothInPlace(float[] field, ClimateGrid grid, bool[] land, int passes)
	{
		if (passes <= 0) return;
		int n = field.Length;
		var buffer = new float[n];

		for (int pass = 0; pass < passes; pass++)
		{
			for (int i = 0; i < n; i++)
			{
				if (land[i]) { buffer[i] = 0f; continue; }
				var nbs = grid.Neighbors[i];
				if (nbs == null || nbs.Length < 3) { buffer[i] = field[i]; continue; }

				float sum = field[i];
				int count = 1;
				foreach (int nb in nbs) { sum += field[nb]; count++; }
				buffer[i] = sum / count;
			}
			Array.Copy(buffer, field, n);
		}
	}

	static Vector3[] ThermalWindGradient(ClimateGrid grid, float[] oceanTempC, float weight)
	{
		int n = grid.Count;
		var gradient = new Vector3[n];
		if (oceanTempC == null || weight == 0f) return gradient;

		// 温度梯度旋转 90°（∇T × r）= 地转流的切向；只在海格上生效。
		for (int i = 0; i < n; i++)
		{
			if (grid.Land[i] || oceanTempC[i] == 0f) continue;
			var local = Vector3.Zero;
			foreach (int nb in grid.Neighbors[i])
			{
				var edge = grid.Dirs[nb] - grid.Dirs[i];
				float len = edge.Length();
				if (len < 1e-9f) continue;
				local += (oceanTempC[nb] - oceanTempC[i]) * (edge / len);
			}
			if (local.LengthSquared() > 1e-12f)
				gradient[i] = local.Cross(grid.Dirs[i]).Normalized() * weight;
		}
		return gradient;
	}
}
