using Godot;
using World.Utils;

namespace World.Logic;

/// <summary>仅供洋流图层使用，海格保存切向流向、冷暖与相对强度。</summary>
internal sealed record OceanCurrentModel(ReadOnlyColumn<Vector3> Direction, ReadOnlyColumn<float> Warmth, ReadOnlyColumn<float> Strength);
