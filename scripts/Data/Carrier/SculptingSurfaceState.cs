using System;
using System.Collections.Generic;
using System.Linq;
using World.Utils;
using World.Utils.H3;

namespace World.Data;

/// <summary>上次地表采样快照；格序固定，采样姿态与当前板块姿态分离，等待搬运模块重采样。</summary>
public sealed class SculptingSurfaceState
{
	public IReadOnlyList<ulong> CellIds { get; }
	public IReadOnlyList<int> PlateOfCell { get; }
	public IReadOnlyList<float> HeightM { get; }
	public IReadOnlyList<CrustType> CrustTypes { get; }
	public IReadOnlyList<int> CrustProvinceIds { get; }
	public IReadOnlyList<CrustProvince> CrustProvinces { get; }
	public IReadOnlyList<RotationD> SampledPlateOrientations { get; }
	public float SeaLevelM { get; }
	public int CellCount => CellIds.Count;
	public int H3Resolution { get; }

	internal IReadOnlyList<ContinentalCrustColumn> ContinentalCrust { get; }
	/// <summary>板块参考高程的回写基底；地表投影另加当前均衡升降、冷却、挠曲和活动弧隆起。</summary>
	internal IReadOnlyList<float> BaseHeightM { get; }

	internal SculptingSurfaceState WithHeights(float[] heights, float[] transientReliefM = null) => new(this, heights, transientReliefM);

	// 剥蚀与沉积已由材料体积和挠曲投影，不能再写一次基底。
	internal SculptingSurfaceState WithRedistributedRock(float[] heights, ContinentalCrustColumn[] columns)
		=> new(this, heights, null, columns);

	internal SculptingSurfaceState WithTopology(int[] owners, IReadOnlyList<SculptingPlateState> plates)
		=> new(this, owners, plates);

	SculptingSurfaceState(SculptingSurfaceState source, int[] owners, IReadOnlyList<SculptingPlateState> plates)
	{
		if (owners.Length != source.CellCount || owners.Any(owner => (uint)owner >= plates.Count || plates[owner].IsExtinct))
			throw new ArgumentException("Invalid surface ownership.", nameof(owners));
		H3Resolution = source.H3Resolution; CellIds = source.CellIds;
		PlateOfCell = Array.AsReadOnly((int[])owners.Clone());
		HeightM = source.HeightM; BaseHeightM = source.BaseHeightM; ContinentalCrust = source.ContinentalCrust;
		CrustTypes = source.CrustTypes; CrustProvinceIds = source.CrustProvinceIds;
		CrustProvinces = Array.AsReadOnly(source.CrustProvinces.Select(province => province.CellCount == 0 ? province
			: new CrustProvince(province.Id, province.Type, province.SeedCell, owners[province.SeedCell], province.CellCount)).ToArray());
		SampledPlateOrientations = Array.AsReadOnly(plates.Select(plate => plate.Orientation).ToArray());
		SeaLevelM = source.SeaLevelM;
	}

	SculptingSurfaceState(SculptingSurfaceState source, float[] heights, float[] transientReliefM,
		ContinentalCrustColumn[] redistributed = null)
	{
		if (heights.Length != source.CellCount || heights.Any(height => !float.IsFinite(height)))
			throw new ArgumentException("雕刻高度必须有限且与格序等长", nameof(heights));
		H3Resolution = source.H3Resolution;
		CellIds = source.CellIds;
		PlateOfCell = source.PlateOfCell;
		HeightM = Array.AsReadOnly((float[])heights.Clone());
		if (redistributed != null && (redistributed.Length != heights.Length || redistributed.Any(c => !ValidInventory(c))))
			throw new ArgumentException("侵蚀后的岩石库存非法", nameof(redistributed));
		ContinentalCrust = redistributed == null ? source.ContinentalCrust : Array.AsReadOnly(redistributed);
		BaseHeightM = redistributed == null ? HeightM : source.BaseHeightM;
		if (redistributed == null && ContinentalCrust != null)
		{
			var baseHeights = new float[heights.Length];
			for (int cell = 0; cell < heights.Length; cell++)
				baseHeights[cell] = source.BaseHeightM[cell] + (heights[cell] - (source.HeightM[cell] + (transientReliefM?[cell] ?? 0)));
			BaseHeightM = Array.AsReadOnly(baseHeights);
		}
		CrustTypes = source.CrustTypes;
		CrustProvinceIds = source.CrustProvinceIds;
		CrustProvinces = source.CrustProvinces;
		SampledPlateOrientations = source.SampledPlateOrientations;
		SeaLevelM = source.SeaLevelM;
	}

	/// <summary>复制输入缓冲；板块号与采样姿态表同域，高度和海平面必须有限。</summary>
	/// <example><code>var surface = new SculptingSurfaceState(res, ids, owners, heights, crust, provinceIds, provinces, poses, 0);</code></example>
	public SculptingSurfaceState(int h3Resolution, IEnumerable<ulong> cellIds, IEnumerable<int> plateOfCell,
		IEnumerable<float> heightM, IEnumerable<CrustType> crustTypes, IEnumerable<int> crustProvinceIds,
		IEnumerable<CrustProvince> crustProvinces, IEnumerable<RotationD> sampledPlateOrientations, float seaLevelM)
		: this(h3Resolution, cellIds, plateOfCell, heightM, crustTypes, crustProvinceIds, crustProvinces,
			sampledPlateOrientations, seaLevelM, null, null) { }

	// 内部搬运模块将新建的基底与材料数组交给候选状态持有。
	internal SculptingSurfaceState(int h3Resolution, IEnumerable<ulong> cellIds, IEnumerable<int> plateOfCell,
		IEnumerable<float> heightM, IEnumerable<CrustType> crustTypes, IEnumerable<int> crustProvinceIds,
		IEnumerable<CrustProvince> crustProvinces, IEnumerable<RotationD> sampledPlateOrientations, float seaLevelM,
		float[] baseHeightM, ContinentalCrustColumn[] continentalCrust)
	{
		if (h3Resolution is < 0 or > 15) throw new ArgumentOutOfRangeException(nameof(h3Resolution));
		if (cellIds == null || plateOfCell == null || heightM == null || crustTypes == null
			|| crustProvinceIds == null || crustProvinces == null || sampledPlateOrientations == null)
			throw new ArgumentNullException("surfaceBuffers");
		ulong[] ids = cellIds.ToArray();
		int[] owners = plateOfCell.ToArray();
		float[] heights = heightM.ToArray();
		CrustType[] crust = crustTypes.ToArray();
		int[] provinceIds = crustProvinceIds.ToArray();
		CrustProvince[] provinces = crustProvinces.ToArray();
		RotationD[] poses = sampledPlateOrientations.ToArray();
		if (ids.Length == 0 || owners.Length != ids.Length || heights.Length != ids.Length
			|| crust.Length != ids.Length || provinceIds.Length != ids.Length)
			throw new ArgumentException("地表各列必须非空且与格序等长");
		if (baseHeightM?.Length != continentalCrust?.Length
			|| continentalCrust != null && continentalCrust.Length != ids.Length)
			throw new ArgumentException("陆壳材料与基底必须同时提供并与格序等长");
		if (poses.Length == 0 || poses.Any(pose => pose == null))
			throw new ArgumentException("地表必须保留每块板块的采样姿态");
		if (!float.IsFinite(seaLevelM)) throw new ArgumentOutOfRangeException(nameof(seaLevelM));
		var unique = new HashSet<ulong>();
		for (int i = 0; i < ids.Length; i++)
		{
			if (!H3.IsValidCell(ids[i]) || H3.GetResolution(ids[i]) != h3Resolution
				|| !unique.Add(ids[i])) throw new ArgumentException($"格 ID 非法、分辨率不符或重复：{i}");
			if ((uint)owners[i] >= (uint)poses.Length) throw new ArgumentException($"地表板块号越界：{i}");
			if (continentalCrust != null)
			{
				var material = continentalCrust[i];
				if (!float.IsFinite(baseHeightM[i]) || !ValidInventory(material)
					|| material.VolumeKm3 > 0 && (uint)material.ProvinceId >= (uint)provinces.Length)
					throw new ArgumentException($"陆壳库存或来源省非法：{i}");
			}
			if (!float.IsFinite(heights[i]) || !Enum.IsDefined(crust[i]))
				throw new ArgumentException($"地表高度或壳型非法：{i}");
		}
		_ = new CrustField(crust, provinceIds, provinces);
		H3Resolution = h3Resolution;
		CellIds = Array.AsReadOnly(ids);
		PlateOfCell = Array.AsReadOnly(owners);
		HeightM = Array.AsReadOnly(heights);
		BaseHeightM = baseHeightM == null ? HeightM : Array.AsReadOnly(baseHeightM);
		ContinentalCrust = continentalCrust == null ? null : Array.AsReadOnly(continentalCrust);
		CrustTypes = Array.AsReadOnly(crust);
		CrustProvinceIds = Array.AsReadOnly(provinceIds);
		CrustProvinces = Array.AsReadOnly(provinces);
		SampledPlateOrientations = Array.AsReadOnly(poses);
		SeaLevelM = seaLevelM;
	}

	static bool ValidInventory(ContinentalCrustColumn material)
		=> double.IsFinite(material.AreaKm2) && material.AreaKm2 >= 0
			&& double.IsFinite(material.VolumeKm3) && material.VolumeKm3 >= 0
			&& double.IsFinite(material.SedimentKm3) && material.SedimentKm3 >= 0
			&& double.IsFinite(material.ErodedBedrockKm3) && material.ErodedBedrockKm3 >= 0;
}
