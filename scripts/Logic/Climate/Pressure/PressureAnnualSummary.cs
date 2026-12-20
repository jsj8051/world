namespace World.Logic;

internal static class PressureAnnualSummary
{
	internal static void Compute(float[][] monthlyHpa, float[] annualHpa)
	{
		for (int cell = 0; cell < annualHpa.Length; cell++)
		{
			float sum = 0f;
			for (int month = 0; month < monthlyHpa.Length; month++) sum += monthlyHpa[month][cell];
			annualHpa[cell] = sum / monthlyHpa.Length;
		}
	}
}
