using Godot;

namespace World.Logic;

internal static class WindAnnualSummary
{
	internal static WindField Create(Vector3[][] surface, Vector3[][] low, Vector3[][] free)
		=> new(Summarize(WindKind.Surface, surface), Summarize(WindKind.Low, low), Summarize(WindKind.Free, free));

	static WindSet Summarize(WindKind kind, Vector3[][] monthly)
	{
		int cells = monthly[0].Length;
		var annual = new Vector3[cells];
		var annualSpeed = new float[cells];
		for (int cell = 0; cell < cells; cell++)
		{
			var sum = Vector3.Zero;
			float speedSum = 0f;
			for (int month = 0; month < monthly.Length; month++)
			{
				var wind = monthly[month][cell];
				sum += wind;
				speedSum += wind.Length();
			}
			annual[cell] = sum / monthly.Length;
			// Scalar mean speed must not be replaced with the magnitude of the mean vector.
			annualSpeed[cell] = speedSum / monthly.Length;
		}
		return new WindSet(kind, monthly, annual, annualSpeed);
	}
}
