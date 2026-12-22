using System;
using System.Collections.Generic;
using World.Utils;
using World.Utils.H3;

namespace World.Data.Maps;

internal sealed class GeographySnapshot
{
	public GeographyManifest Manifest { get; }
	public GridSnapshot Grid { get; }
	public TerrainSnapshot Terrain { get; }
	public SurfaceSnapshot Surface { get; }
	public TectonicsSnapshot Tectonics { get; }
	public EnvironmentSnapshot Environment { get; }
	public HydrologySnapshot Hydrology { get; }
	public QueryIndexSnapshot QueryIndex { get; }

	public GeographySnapshot(GeographyManifest manifest, GridSnapshot grid, TerrainSnapshot terrain,
		SurfaceSnapshot surface, TectonicsSnapshot tectonics, EnvironmentSnapshot environment,
		HydrologySnapshot hydrology, QueryIndexSnapshot queryIndex)
	{
		Manifest = MapStructure.Present(manifest, "manifest");
		Grid = MapStructure.Present(grid, "grid");
		Terrain = MapStructure.Present(terrain, "terrain");
		Surface = MapStructure.Present(surface, "surface");
		Tectonics = MapStructure.Present(tectonics, "tectonics");
		Environment = MapStructure.Present(environment, "environment");
		Hydrology = MapStructure.Present(hydrology, "hydrology");
		QueryIndex = MapStructure.Present(queryIndex, "queryIndex");
		Validate();
		// 文件保留两份距离。通过逐格一致性校验后，只保留地形列。
		if (QueryIndex.NearestLandmassDistHops.Column != Terrain.FinalDistToLand.Column)
			QueryIndex = new QueryIndexSnapshot(QueryIndex.NearestLandmassId, Terrain.FinalDistToLand,
				QueryIndex.NearestRiverCell, QueryIndex.NearestRiverDistHops);
	}

	void Validate()
	{
		int n = Manifest.CellCount;
		Terrain.Validate(n, Manifest.SeaLevelM);
		Tectonics.Validate(n);
		Surface.Validate(n, Tectonics.Plates.Count);
		Hydrology.Validate(n, Manifest.H3Resolution);
		Environment.Validate(Terrain, Hydrology.Basins, Hydrology.Lakes, n);
		MapStructure.Require(Terrain.HeightM.AsSpan().SequenceEqual(Hydrology.Rivers.Routing.RoutingHeightM.AsSpan()),
			"hydrology.rivers.routing.routingHeightM", "The river bed must share the terrain geometry.");
		QueryIndex.Validate(Terrain, Hydrology.Rivers.IsRiver);
		MapStructure.Require(Surface.SurfaceCrustType.AsSpan().SequenceEqual(Tectonics.Crust.Type.AsSpan()),
			"surface.surfaceCrustType", "Static surface crust must match the crust field.");
		for (int i = 0; i < Tectonics.Plates.Count; i++)
			MapStructure.Require(Surface.MotionOmega[i] == Tectonics.Plates[i].Omega, "surface.motionOmega",
				"Static display motion must match its saved plate value.", index: i);

		// 捕获阶段清单只有头信息；完整块目录由打包器生成后再走布局校验。
		if (Manifest.Blocks.Count > 0) Manifest.ValidateLayout(GetDimensions());
		Grid.Validate(Manifest.H3Resolution, n);
		ValidateGeographicReferences();
	}

	// 快照的列在构造时已冻结并通过校验，打包时只需核对实际块目录和维度。
	internal GeographyManifest CreatePackageManifest(IReadOnlyList<MapBlockDescriptor> blocks)
	{
		var manifest = new GeographyManifest(Manifest.Format, Manifest.SchemaVersion, Manifest.MapId, Manifest.Title,
			Manifest.Description, Manifest.CreatedUtc, Manifest.ProducerVersion, Manifest.H3Resolution, Manifest.CellCount,
			Manifest.PhysicalRadiusKm, Manifest.RenderRadius, Manifest.SeaLevelM, Manifest.MonthCount, blocks);
		manifest.ValidateLayout(GetDimensions());
		return manifest;
	}

	Dictionary<string, int> GetDimensions()
	{
		var dimensions = new Dictionary<string, int>(StringComparer.Ordinal)
		{
			["N"] = Manifest.CellCount,
			["P"] = Tectonics.Plates.Count,
			["Q"] = Tectonics.Crust.Provinces.Count,
			["E"] = Tectonics.PlateBoundaries.Edges.Count,
			["B"] = Hydrology.Basins.Kind.Count,
			["L"] = Hydrology.Lakes.SurfaceElevationM.Count,
			["W"] = Hydrology.WaterSystem.KindOf.Count,
			["Sources"] = Hydrology.RiverTopology.Sources.Count,
			["Outlets"] = Hydrology.RiverTopology.Outlets.Count,
			["R"] = Hydrology.RiverLines.LineOutlet.Count,
			["K"] = Hydrology.RiverLines.Cells.Count,
		};
		foreach (TectonicInfluenceSnapshot channel in Tectonics.Channels)
		{
			string name = MapPackageFormat.ChannelNames[MapGeologyWire.ToTectonicChannel(channel.Channel)];
			dimensions.Add("S_" + name, channel.Sources.Count);
			dimensions.Add("C_" + name, channel.DistanceKm.Count);
		}
		return dimensions;
	}

	void ValidateGeographicReferences()
	{
		int n = Manifest.CellCount;
		for (int cell = 0; cell < n; cell++)
		{
			MapStructure.Require(!Hydrology.Rivers.IsRiver[cell] || Terrain.FinalLand[cell],
				"hydrology.rivers.isRiver", "Only land cells may be river cells.", index: cell);
			int next = Hydrology.Rivers.Downstream[cell];
			bool river = Hydrology.Rivers.IsRiver[cell];
			MapStructure.Require(!river || (next >= 0 && Environment.Cells[cell].Terrain != Landform.Lake),
				"hydrology.rivers.isRiver", "A channel needs an outlet and a dry bed.", index: cell);
			MapStructure.Require(next < 0 || Terrain.HeightM[cell] > Terrain.HeightM[next],
				"hydrology.rivers.downstream", "Flow must go downhill.", index: cell);
			int nextRiver = river && next >= 0 && Hydrology.Rivers.IsRiver[next] ? next : -1;
			MapStructure.Require(Hydrology.RiverTopology.DownstreamRiver[cell] == nextRiver,
				"hydrology.riverTopology.downstreamRiver", "Channel and drainage edges disagree.", index: cell);
			if (!Terrain.FinalLand[cell])
				MapStructure.Require(Hydrology.Basins.BasinId[cell] == -1,
					"hydrology.basins", "Sea cells cannot belong to a land basin.",
					MapIssueCode.InvalidReference, cell);
			if (next != -1)
				MapStructure.Require(H3.AreNeighborCells(Grid.CellIds[cell], Grid.CellIds[next]),
					"hydrology.rivers.downstream", "Flow must follow adjacent cells.", MapIssueCode.InvalidReference, cell);
		}
		for (int i = 0; i < Tectonics.PlateBoundaries.Edges.Count; i++)
		{
			BoundaryEdgeSnapshot edge = Tectonics.PlateBoundaries.Edges[i];
			var boundary = Tectonics.FinalBoundary;
			var a = Tectonics.Crust.Type[edge.CellA];
			var b = Tectonics.Crust.Type[edge.CellB];
			MapStructure.Require(boundary.SideTypeA[i] == a && boundary.SideTypeB[i] == b
				&& boundary.ConvergenceKind[i] == FinalBoundarySnapshot.StaticConvergence(Tectonics.BoundaryFields.EdgeKind[i], a, b)
				&& boundary.NormalKmPerMa[i] == null && boundary.ShearKmPerMa[i] == null,
				"tectonics.finalBoundary", "Static boundary must match its crust and edge kind without physical rates.", index: i);
			MapStructure.Require(H3.AreNeighborCells(Grid.CellIds[edge.CellA], Grid.CellIds[edge.CellB]),
				"tectonics.plateBoundaries.edges", "A plate boundary must join adjacent cells.", MapIssueCode.InvalidReference, i);
		}
	}
}
