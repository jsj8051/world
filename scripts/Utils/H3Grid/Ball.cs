using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using World.Utils;
using World.Utils.H3;
using Godot;

// H3 球面网格数据层（纯数据可单测）：res 网格的静态拓扑与几何，一次构建永久只读。
// 消费方（世界生成 / 表现层）持只读引用，场数组按下标与 CellIds 对齐。
// res 即 H3 res（res0 = 122 个基底格，逐级 CellToChildren 展开）；格子总数 = 2 + 120·7^res。
namespace World.H3Grid
{
	public class Ball
	{
		// 全部 private：构建期写入，之后只读
		ulong[] _cellIds;
		Lazy<double[]> _exactAreasKm2;
		BallVertices _vertices;
		Vector3[] _cellCenters;                 // 与 _cellIds 一一对应
		Vector3[] _cellDirs;                    // = 格心归一化，构造期算一次全场共享
		int[][] _cellNeighbors;
		Dictionary<ulong, int> _cellIdToIndex;

		public ulong[] CellIds => _cellIds;
		/// <summary>与当前格号顺序一致的 H3 真实面积，仅在物理模块需要时计算一次。</summary>
		internal ReadOnlySpan<double> ExactCellAreasKm2 => _exactAreasKm2.Value;
		/// <summary>顶点侧（角）：唯一顶点表 / 坐标 / id 反查。
		/// 采样器和同分辨率的格面共用这张顶点表。</summary>
		public BallVertices Vertices => _vertices;
		public Vector3[] CellCenters => _cellCenters;
		public Vector3[] CellDirs => _cellDirs;
		public int[][] CellNeighbors => _cellNeighbors;
		public BallGeoIndex Geo { get; private set; }   // CellDirs 的纯函数缓存
		public int Res { get; }
		public float Radius { get; }   // 格心与顶点同尺度

		public Ball(int res, float radius)
		{
			Res = res;
			Radius = radius;
			BuildCellIds(res);
			BuildGeometry(radius);
		}

		/// <summary>
		/// 用已保存的格子表重建网格（导入地图用）：保持文件顺序，不重新枚举全球格子。
		/// 只重建几何与查找缓存；地形、气候等内容必须来自调用方。
		/// </summary>
		/// <exception cref="ArgumentException">格子表为空、含重复或分辨率不符。</exception>
		/// <example><code>var ball = new Ball(4, 2f, savedCellIds);</code></example>
		public Ball(int res, float radius, ulong[] cellIds)
		{
			if (cellIds == null || cellIds.Length == 0)
				throw new ArgumentException("格子表不能为空", nameof(cellIds));
			var unique = new HashSet<ulong>();
			foreach (ulong id in cellIds)
				if (!unique.Add(id)) throw new ArgumentException($"格子 {H3.H3ToString(id)} 重复", nameof(cellIds));

			Res = res;
			Radius = radius;
			_cellIds = (ulong[])cellIds.Clone();
			BuildGeometry(radius);
		}

		void BuildGeometry(float radius)
		{
			_exactAreasKm2 = new Lazy<double[]>(MeasureCellAreas);
			BuildVertexIds(radius);
			BuildCellCenters(radius);
			BuildCellDirs();
			BuildCellIdToIndex();
			BuildNeighbors();      // 依赖格 id → 下标字典，必须排在它之后
			Geo = new BallGeoIndex(this);   // 依赖 CellDirs，排在它之后
		}

		double[] MeasureCellAreas()
		{
			var area = new double[_cellIds.Length];
			int blocks = Math.Clamp(area.Length / 16384, 1, Math.Min(System.Environment.ProcessorCount, 8));
			if (blocks == 1) Measure(0);
			else Parallel.For(0, blocks, Measure);
			return area;

			void Measure(int block)
			{
				int end = (block + 1) * area.Length / blocks;
				for (int i = block * area.Length / blocks; i < end; i++)
					area[i] = SpatialScale.ExactCellAreaKm2(_cellIds[i]);
			}
		}

		// 全球取格：122 个基底格各自的子孙拼接（总数 = GetNumCells）。
		void BuildCellIds(int res) =>
			_cellIds = H3.GetRes0Cells().SelectMany(b => H3.CellToChildren(b, res)).ToArray();

		// 去重 + 升序排序（保证网格可复现）。
		void BuildVertexIds(float radius) =>
			_vertices = new BallVertices(
				_cellIds.SelectMany(H3.CellToVertexes).Distinct().OrderBy(x => x).ToArray(), radius);

		void BuildCellCenters(float radius) =>
			_cellCenters = _cellIds
				.Select(c => CoordUtil.LatLngToSphere(H3.CellToLatLng(c), radius)).ToArray();

		// 格心归一化是热路径（边界法线 / 平流 / 降水纬度带每格都要），而半径是常量 ⇒ 方向永不变化，
		// 构造期归一一次全场共享（res4 下每步可省 ~2×10⁶ 次 sqrt+除法）。
		void BuildCellDirs()
		{
			_cellDirs = new Vector3[_cellCenters.Length];
			for (int i = 0; i < _cellCenters.Length; i++) _cellDirs[i] = _cellCenters[i].Normalized();
		}

		// 格 id → 格下标映射。
		void BuildCellIdToIndex() =>
			_cellIdToIndex = _cellIds.Select((id, i) => (id, i)).ToDictionary(t => t.id, t => t.i);

		// H3 不保证 GridDisk 的输出顺序，排序保证确定性。
		void BuildNeighbors()
		{
			_cellNeighbors = new int[_cellIds.Length][];
			for (int i = 0; i < _cellIds.Length; i++)
			{
				ulong cell = _cellIds[i];
				_cellNeighbors[i] = H3.GridDisk(cell, 1)
					.Where(n => n != cell)
					.OrderBy(n => n)
					.Select(n => _cellIdToIndex[n])
					.ToArray();
			}
		}

		/// <summary>顶点 id → 顶点数组下标（消费方仍只认 <c>Ball</c>）。</summary>
		public int VertexIndexOf(ulong vertexId) => _vertices.IndexOf(vertexId);

		public bool TryGetCellIndex(ulong cellId, out int index) => _cellIdToIndex.TryGetValue(cellId, out index);

		/// <summary>格 id → 格数组下标（显示层按 cell id 查内容场用；查不到即抛）。</summary>
		public int CellIndexOf(ulong cellId)
		{
			if (TryGetCellIndex(cellId, out int idx)) return idx;
			throw new InvalidOperationException($"格子 {H3.H3ToString(cellId)} 不在格子表");
		}
	}
}
