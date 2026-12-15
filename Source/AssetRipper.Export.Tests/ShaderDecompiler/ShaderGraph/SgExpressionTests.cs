using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Graph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Programs;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for the canonical expression graph and the regrouping of its lanes into vectors.
/// </summary>
internal class SgExpressionTests
{
	private static SgExpression Property(SgExpressionFactory factory, string name, int component)
	{
		return factory.Source(new SgSource(SgSourceKind.Property, name, component));
	}

	[Test]
	public async Task SumsAndProductsAreFlattenedSortedAndShared()
	{
		SgExpressionFactory factory = new();
		SgExpression a = Property(factory, "_A", 0);
		SgExpression b = Property(factory, "_B", 0);
		SgExpression c = Property(factory, "_C", 0);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Add(a, factory.Add(b, c))).IsSameReferenceAs(factory.Add(c, b, a));
			await Assert.That(factory.Multiply(factory.Negate(a), b)).IsSameReferenceAs(factory.Negate(factory.Multiply(a, b)));
			await Assert.That(factory.Negate(factory.Multiply(a, factory.Constant(2)))).IsSameReferenceAs(factory.Multiply(a, factory.Constant(-2)));
			await Assert.That(factory.Multiply(a, factory.Constant(2), factory.Constant(3)).Children.Single(x => x.Op == SgOp.Constant).Value).IsEqualTo(6f);
			await Assert.That(factory.Add(a, factory.Constant(0))).IsSameReferenceAs(a);
			await Assert.That(factory.Unknown("x")).IsNotSameReferenceAs(factory.Unknown("x"));
		}
	}

	[Test]
	public async Task NumericEquivalenceSeesThroughDifferentFormsOfTheSameValue()
	{
		SgExpressionFactory factory = new();
		SgExpression x = Property(factory, "_X", 0);
		SgExpression expanded = factory.Add(factory.Multiply(x, factory.Constant(10.2f)), factory.Multiply(x, x, factory.Constant(-4.2f)));
		SgExpression factored = factory.Multiply(factory.Constant(6), x, factory.Add(factory.Constant(1.7f), factory.Multiply(factory.Constant(-0.7f), x)));

		using (Assert.Multiple())
		{
			await Assert.That(SgNumericEvaluator.AreEquivalent(expanded, factored)).IsTrue();
			await Assert.That(SgNumericEvaluator.AreEquivalent(expanded, x)).IsFalse();
		}
	}

	[Test]
	public async Task ComponentWiseLanesBecomeOneVectorOperation()
	{
		SgExpressionFactory factory = new();
		SgExpression[] lanes = [.. Enumerable.Range(0, 3).Select(c => factory.Multiply(Property(factory, "_A", c), Property(factory, "_B", c)))];

		VectorExpression vector = new Vectorizer(factory).Vectorize(lanes);

		using (Assert.Multiple())
		{
			await Assert.That(vector.Kind).IsEqualTo(VectorKind.Operation);
			await Assert.That(vector.Op).IsEqualTo(SgOp.Multiply);
			await Assert.That(vector.Children.All(c => c.Kind == VectorKind.Source && c.Components.SequenceEqual([0, 1, 2]))).IsTrue();
		}
	}

	[Test]
	public async Task SumsOfComponentProductsBecomeDotAndScaledVectorsBecomeNormalize()
	{
		SgExpressionFactory factory = new();
		SgExpression[] v = [.. Enumerable.Range(0, 3).Select(c => Property(factory, "_V", c))];
		SgExpression dot = factory.Add(v.Select(x => factory.Multiply(x, x)));
		SgExpression scale = factory.Unary(SgOp.ReciprocalSquareRoot, dot);
		Vectorizer vectorizer = new(factory);

		using (Assert.Multiple())
		{
			await Assert.That(vectorizer.Scalar(dot).Kind).IsEqualTo(VectorKind.Dot);
			await Assert.That(vectorizer.Vectorize([.. v.Select(x => factory.Multiply(x, scale))]).Kind).IsEqualTo(VectorKind.Normalize);
		}
	}

	[Test]
	public async Task NormalizeOfALengthTooDeepForTheStackThrowsACatchableException()
	{
		SgExpressionFactory factory = new();
		SgExpression length = Property(factory, "_B", 0);
		for (int i = 0; i < 200_000; i++)
		{
			length = factory.MinMax(i % 2 == 0, length, factory.Constant(i));
		}
		SgExpression scale = factory.Unary(SgOp.ReciprocalSquareRoot, length);
		SgExpression[] lanes = [.. Enumerable.Range(0, 3).Select(c => factory.Multiply(Property(factory, "_A", c), scale))];

		// Matching the normalize evaluates the length numerically. The reconstruction turns this exception into a failed graph;
		// a stack overflow would end the whole export.
		await Assert.That(() => SgExpressionQueries.TryMatchNormalize(lanes, factory, out _)).Throws<InsufficientExecutionStackException>();
	}

	[Test]
	public async Task TransformLanesSplitIntoTheTransformedVector()
	{
		SgExpressionFactory factory = new();
		SgExpression[] position = [.. Enumerable.Range(0, 3).Select(c => factory.Source(new SgSource(SgSourceKind.Attribute, "POSITION", c)))];
		SgExpression M(int row, int column)
		{
			return factory.Source(new SgSource(SgSourceKind.Global, "unity_ObjectToWorld", row * 4 + column));
		}

		SgExpression lane = factory.Add(factory.Multiply(M(1, 0), position[0]), factory.Multiply(M(1, 1), position[1]), factory.Multiply(M(1, 2), position[2]), M(1, 3));

		bool decomposed = SgExpressionQueries.TryDecomposeTransform(lane, "unity_ObjectToWorld", 1, false, factory, out SgExpression[]? vector, out bool translated);
		bool wrongRow = SgExpressionQueries.TryDecomposeTransform(lane, "unity_ObjectToWorld", 0, false, factory, out _, out _);

		using (Assert.Multiple())
		{
			await Assert.That(decomposed).IsTrue();
			await Assert.That(translated).IsTrue();
			await Assert.That(vector!.SequenceEqual(position)).IsTrue();
			await Assert.That(wrongRow).IsFalse();
		}
	}

	[Test]
	public async Task UrpViewDirectionBecomesTheViewDirectionInput()
	{
		SgExpressionFactory factory = new();
		SgExpression[] vector = [.. Enumerable.Range(0, 3).Select(c => factory.Subtract(
			factory.Source(new SgSource(SgSourceKind.Global, "_WorldSpaceCameraPos", c)),
			factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.PositionWorld, c))))];
		SgExpression scale = factory.Unary(SgOp.ReciprocalSquareRoot, factory.Add(vector.Select(v => factory.Multiply(v, v))));
		SgExpression perspective = factory.Compare(SgCompare.Equal, factory.Source(new SgSource(SgSourceKind.Global, "unity_OrthoParams", 3)), factory.Constant(0), false);
		SgExpression[] lanes = [.. Enumerable.Range(0, 3).Select(c => factory.Select(perspective, factory.Multiply(vector[c], scale),
			factory.Source(new SgSource(SgSourceKind.Global, "unity_MatrixV", 8 + c))))];
		SgExpression rim = factory.Add(lanes.Select((l, c) => factory.Multiply(l, factory.Source(new SgSource(SgSourceKind.Semantic, SgSource.NormalWorld, c)))));
		ProgramEvaluation evaluation = GraphTestPrograms.Synthetic([rim, rim, rim, factory.Constant(1)]);

		GraphInputRecognizer.Apply(evaluation, factory);
		HashSet<SgSource> sources = SgExpressionQueries.Sources(evaluation.Outputs[0][0]!);

		using (Assert.Multiple())
		{
			await Assert.That(sources).Contains(new SgSource(SgSourceKind.Semantic, SgSource.ViewDirectionWorld, 2));
			await Assert.That(sources.Any(s => s.Name is "unity_OrthoParams" or "unity_MatrixV" or "_WorldSpaceCameraPos")).IsFalse();
		}
	}
}
