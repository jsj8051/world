using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
		Lazy<NearestCellIndex> _nearestCells;
		BallVertices _vertices;
		Vector3[] _cellCenters;                 // 与 _cellIds 一一对应
		Vector3[] _cellDirs;                    // = 格心归一化，构造期算一次全场共享
		ReadOnlyRow<int>[] _cellNeighbors;
		Dictionary<ulong, int> _cellIdToIndex;

		public ReadOnlyColumn<ulong> CellIds { get; private set; }
		/// <summary>与当前格号顺序一致的 H3 真实面积，仅在物理模块需要时计算一次。</summary>
		internal ReadOnlySpan<double> ExactCellAreasKm2 => _exactAreasKm2.Value;
		/// <summary>顶点侧（角）：唯一顶点表 / 坐标 / id 反查。
		/// 采样器和同分辨率的格面共用这张顶点表。</summary>
		public BallVertices Vertices => _vertices;
		public ReadOnlyColumn<Vector3> CellCenters { get; private set; }
		public ReadOnlyColumn<Vector3> CellDirs { get; private set; }
		public ReadOnlyColumn<ReadOnlyRow<int>> CellNeighbors { get; private set; }
		public BallGeoIndex Geo { get; private set; }   // CellDirs 的纯函数缓存
		internal NearestCellIndex NearestCells => _nearestCells.Value;
		public int Res { get; }
		public float Radius { get; }   // 格心与顶点同尺度

		public Ball(int res, float radius) : this(res, radius, CancellationToken.None) { }

		internal Ball(int res, float radius, CancellationToken cancellation)
		{
			cancellation.ThrowIfCancellationRequested();
			Res = res;
			Radius = radius;
			BuildCellIds(res);
			BuildGeometry(radius, cancellation);
		}

		/// <summary>
		/// 用已保存的格子表重建网格（导入地图用）：保持文件顺序，不重新枚举全球格子。
		/// 只重建几何与查找缓存；地形、气候等内容必须来自调用方。
		/// </summary>
		/// <exception cref="ArgumentException">格子表为空、含重复或分辨率不符。</exception>
		/// <example><code>var ball = new Ball(4, 2f, savedCellIds);</code></example>
		public Ball(int res, float radius, ulong[] cellIds)
			: this(res, radius, cellIds, CancellationToken.None) { }

		internal Ball(int res, float radius, ReadOnlySpan<ulong> cellIds, CancellationToken cancellation)
		{
			cancellation.ThrowIfCancellationRequested();
			if (cellIds.IsEmpty)
				throw new ArgumentException("格子表不能为空", nameof(cellIds));
			Res = res;
			Radius = radius;
			_cellIds = cellIds.ToArray();
			BuildGeometry(radius, cancellation);
		}

		void BuildGeometry(float radius, CancellationToken cancellation)
		{
			_exactAreasKm2 = new Lazy<double[]>(MeasureCellAreas);
			BuildCellIdToIndex();
			BuildCells(radius, cancellation);
			CellIds = ReadOnlyColumn.Own(_cellIds);
			CellCenters = ReadOnlyColumn.Own(_cellCenters);
			CellDirs = ReadOnlyColumn.Own(_cellDirs);
			CellNeighbors = ReadOnlyColumn.Own(_cellNeighbors);
			_vertices = BallVertices.Build(_cellIds, radius, cancellation);
			cancellation.ThrowIfCancellationRequested();
			Geo = new BallGeoIndex(this);   // 依赖 CellDirs，排在它之后
			_nearestCells = new Lazy<NearestCellIndex>(() => new NearestCellIndex(this));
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

		// 反查表已建完，各批只写各自的格子。邻接按格号排序，导入时仍保留文件中的格序。
		void BuildCells(float radius, CancellationToken cancellation)
		{
			_cellCenters = new Vector3[_cellIds.Length];
			_cellDirs = new Vector3[_cellIds.Length];
			_cellNeighbors = new ReadOnlyRow<int>[_cellIds.Length];
			BackgroundParallelism.ForRanges(_cellIds.Length, 4096, cancellation, (start, end) =>
			{
				var disk = new ulong[7];
				for (int i = start; i < end; i++)
				{
					ulong cell = _cellIds[i];
					_cellCenters[i] = CoordUtil.LatLngToSphere(H3.CellToLatLng(cell), radius);
					_cellDirs[i] = _cellCenters[i].Normalized();
					var ids = H3.ReadSortedNeighbors(cell, disk);
					var neighbors = new int[ids.Length];
					for (int j = 0; j < ids.Length; j++) neighbors[j] = _cellIdToIndex[ids[j]];
					_cellNeighbors[i] = new ReadOnlyRow<int>(neighbors);
				}
			});
		}

		// 格 id → 格下标映射。
		void BuildCellIdToIndex()
		{
			_cellIdToIndex = new Dictionary<ulong, int>(_cellIds.Length);
			for (int i = 0; i < _cellIds.Length; i++)
				if (!_cellIdToIndex.TryAdd(_cellIds[i], i))
					throw new ArgumentException($"格子 {H3.H3ToString(_cellIds[i])} 重复", "cellIds");
		}

		public bool TryGetCellIndex(ulong cellId, out int index) => _cellIdToIndex.TryGetValue(cellId, out index);

		/// <summary>格 id → 格数组下标（显示层按 cell id 查内容场用；查不到即抛）。</summary>
		public int CellIndexOf(ulong cellId)
		{
			if (TryGetCellIndex(cellId, out int idx)) return idx;
			throw new InvalidOperationException($"格子 {H3.H3ToString(cellId)} 不在格子表");
		}
	}
}
