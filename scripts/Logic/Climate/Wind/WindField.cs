using System;
using Godot;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>地面、低空与自由低层的风场视图。</summary>
public enum WindKind
{
	/// <summary>地面风：出图、风丝、风反转验证。地形减速只乘这一套。</summary>
	Surface = 0,

	/// <summary>低空风，显示大尺度风带和季风方向。</summary>
	Low = 1,

	/// <summary>自由低层风，供高空风带显示。</summary>
	Free = 2,
}

internal readonly record struct WindFrame(ReadOnlyColumn<Vector3> Vectors, ReadOnlyColumn<float> AnnualSpeed);

/// <summary>按需生成单个风层的年均场和月场。0 表示全年，1 至 12 表示月份。</summary>
public sealed class WindSet
{
	readonly Lazy<WindFrame>[] _frames = new Lazy<WindFrame>[WindField.MonthsPerYear + 1];

	internal WindSet(WindKind kind, Func<WindKind, int, WindFrame> build)
	{
		Kind = kind;
		for (int i = 0; i < _frames.Length; i++)
		{
			int month = i;
			_frames[i] = new(() => build(kind, month));
		}
	}

	public WindKind Kind { get; }
	public int MonthCount => WindField.MonthsPerYear;
	public ReadOnlyColumn<Vector3> Annual => VectorsAt(0);
	public ReadOnlyColumn<float> AnnualSpeed => _frames[0].Value.AnnualSpeed;
	public ReadOnlyColumn<Vector3> VectorsAt(int month) => _frames[SeasonalCycle.Validate(month)].Value.Vectors;
	public float SpeedAt(int month, int cell)
		=> month == 0 ? AnnualSpeed[cell] : VectorsAt(month)[cell].Length();
}

/// <summary>各风层共用地理输入，读取月份选项不会触发风场计算。</summary>
public sealed class WindField
{
	internal const int MonthsPerYear = SeasonalCycle.Months;
	public int MonthCount => MonthsPerYear;
	public WindSet Surface { get; }
	public WindSet Low { get; }
	public WindSet Free { get; }

	internal WindField(Func<WindKind, int, WindFrame> build)
	{
		Surface = new(WindKind.Surface, build);
		Low = new(WindKind.Low, build);
		Free = new(WindKind.Free, build);
	}

	public WindSet Get(WindKind kind) => kind switch
	{
		WindKind.Surface => Surface,
		WindKind.Low => Low,
		WindKind.Free => Free,
		_ => throw new ArgumentOutOfRangeException(nameof(kind)),
	};
}
