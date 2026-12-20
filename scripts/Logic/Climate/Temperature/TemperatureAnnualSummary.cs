namespace World.Logic;

internal static class TemperatureAnnualSummary
{
	internal static void Compute(float[][] monthlyC, float[] annualC, float[] hotMonthC, float[] coldMonthC)
	{
		for (int cell = 0; cell < annualC.Length; cell++)
		{
			float hot = float.MinValue, cold = float.MaxValue, sum = 0f;
			for (int month = 0; month < monthlyC.Length; month++)
			{
				float temperature = monthlyC[month][cell];
				sum += temperature;
				if (temperature > hot) hot = temperature;
				if (temperature < cold) cold = temperature;
			}
			annualC[cell] = sum / monthlyC.Length;
			hotMonthC[cell] = hot;
			coldMonthC[cell] = cold;
		}
	}
}
