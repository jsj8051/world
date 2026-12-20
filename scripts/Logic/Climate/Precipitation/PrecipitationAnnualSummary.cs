namespace World.Logic;

internal static class PrecipitationAnnualSummary
{
	internal static void Compute(float[][] monthlyMm, float[] annualMm, float[] dryMonthMm, int[] dryMonthIndex)
	{
		for (int cell = 0; cell < annualMm.Length; cell++)
		{
			float dry = float.MaxValue, sum = 0f;
			int dryIndex = 0;
			for (int month = 0; month < monthlyMm.Length; month++)
			{
				float precipitation = monthlyMm[month][cell];
				sum += precipitation;
				if (precipitation < dry) { dry = precipitation; dryIndex = month; }
			}
			annualMm[cell] = sum;
			dryMonthMm[cell] = dry;
			dryMonthIndex[cell] = dryIndex;
		}
	}
}
