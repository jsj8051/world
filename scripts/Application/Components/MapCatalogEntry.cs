using World.Data.Maps;

namespace World.Application.Components;

internal readonly record struct MapCatalogEntry(
	string FilePath, string Title, string DisplayName, MapProbeStatus Status, string Detail);
