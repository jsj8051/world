using System;

namespace World.Data.Maps;

internal enum MapProbeStatus { HeaderReadable, Unsupported, Invalid }

internal sealed class MapProbeResult
{
	public MapProbeStatus Status { get; }
	public Guid? MapId { get; }
	public string Title { get; }
	public string Format { get; }
	public int? SchemaVersion { get; }
	public MapIssue Issue { get; }

	public MapProbeResult(MapProbeStatus status, Guid? mapId, string title, string format,
		int? schemaVersion, MapIssue issue)
	{
		MapStructure.Require(Enum.IsDefined(status), "probe.status", "The probe status is unknown.");
		if (status == MapProbeStatus.HeaderReadable)
		{
			MapStructure.Require(mapId.HasValue && mapId.Value != Guid.Empty, "probe.mapId", "A readable header requires a map ID.");
			MapStructure.Require(title != null && title.Trim().Length is >= 1 and <= 120, "probe.title", "A readable header requires a valid title.");
			MapStructure.Require(format == GeographyManifest.CurrentFormat, "probe.format", "The readable header format is invalid.");
			MapStructure.Require(schemaVersion.HasValue && GeographyManifest.Supported(schemaVersion.Value), "probe.schemaVersion", "The readable header version is invalid.");
			MapStructure.Require(issue == null, "probe.issue", "A readable header cannot contain an issue.");
		}
		else
			MapStructure.Present(issue, "probe.issue");
		(Status, MapId, Title, Format, SchemaVersion, Issue) = (status, mapId, title, format, schemaVersion, issue);
	}
}
