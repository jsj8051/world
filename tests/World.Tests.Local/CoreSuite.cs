using System.Collections.Generic;

namespace World.Tests;

internal sealed class CoreSuite : ITestSuite
{
	public string Name => "core";
	public int Order => 10;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("对称矩阵分块乘法与顺序散加逐位一致", SparseQuadraticTests.SymmetricRowsPreserveOrder),
		new TestCase("两种预条件器求解混合符号外积与解析解相符", SparseQuadraticTests.MixedSigns),
		new TestCase("宽行重复贡献及独立矩阵快照", SparseQuadraticTests.WideRowsAndSnapshots),
		new TestCase("导入地图的真实格面积遵循格号顺序", GridAreaTests.ImportedOrder),
		new TestCase("Sparse graph Laplacian matches dense reference", GroundedGraphLaplacianTests.MatchesDenseReferenceAndPreservesResidual),
		new TestCase("Repeated graph interface solve matches the full solution", GroundedGraphLaplacianTests.RepeatedInterfaceSolveMatchesFullSolution),
		new TestCase("Wind flux redistribution matches the analytic minimum", ConservativeFaceTransportTests.RedistributionMatchesAnalyticMinimum),
		new TestCase("Wind pressure stencil matches the original face divergence", ConservativeFaceTransportTests.PressureStencilMatchesFaceDivergence),
	};
}
