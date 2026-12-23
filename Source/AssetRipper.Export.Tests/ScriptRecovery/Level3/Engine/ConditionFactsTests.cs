using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

/// <summary>
/// What follows from conditions that do not hold.
/// </summary>
internal class ConditionFactsTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	private Term Array => terms.Argument(0, game.Model.GetArrayType(game.Int32));

	private Term Reference => terms.Argument(1, game.Model.ObjectType);

	[Test]
	public async Task SmallerConstantIndicesAreInRangeToo()
	{
		Term[] refuted = [IsOutOfRange(3)];

		using (Assert.Multiple())
		{
			await Assert.That(IsRefuted(refuted, IsOutOfRange(0))).IsTrue();
			await Assert.That(IsRefuted(refuted, IsOutOfRange(2))).IsTrue();
			await Assert.That(IsRefuted(refuted, IsOutOfRange(3))).IsTrue();
			await Assert.That(IsRefuted(refuted, IsOutOfRange(4))).IsFalse();
			await Assert.That(IsRefuted([IsOutOfRange(0)], IsOutOfRange(1))).IsFalse();
			await Assert.That(IsRefuted(refuted, terms.Not(IsOutOfRange(2)))).IsFalse();
			await Assert.That(IsRefuted(refuted, terms.IsOutOfRange(terms.Argument(2, game.Model.GetArrayType(game.Int32)), terms.Constant(1, 32)))).IsFalse().Because("it is another array");
			await Assert.That(IsRefuted(refuted, terms.IsOutOfRange(Array, terms.Argument(3, game.Int32)))).IsFalse();
		}
	}

	[Test]
	public async Task ACastOfAnObjectThatIsNotNullIsKnown()
	{
		Term isInstance = terms.IsInstance(Reference, game.Unit);
		Term[] refuted = [ConditionFacts.GetMismatch(terms, Reference, isInstance, false)];

		using (Assert.Multiple())
		{
			await Assert.That(IsRefuted(refuted, terms.Not(isInstance))).IsFalse().Because("null passes a cast and no test");
			await Assert.That(ConditionFacts.IsRefuted(refuted, r => r == Reference, terms.Not(isInstance))).IsTrue();
			await Assert.That(IsRefuted(refuted, isInstance)).IsFalse();
			await Assert.That(IsRefuted(refuted, terms.Not(terms.IsInstance(Reference, game.Model.StringType)))).IsFalse();
			await Assert.That(IsRefuted([terms.Not(isInstance)], refuted[0])).IsTrue();
			await Assert.That(ConditionFacts.FindCast(refuted[0], Reference)).IsSameReferenceAs(game.Unit);
			await Assert.That(ConditionFacts.FindCast(terms.Not(isInstance), Reference)).IsSameReferenceAs(game.Unit);
			await Assert.That(ConditionFacts.FindCast(isInstance, Reference)).IsNull();
			await Assert.That(ConditionFacts.FindCast(refuted[0], Array)).IsNull();
		}
	}

	/// <summary>
	/// Only one of the two checks can fail, so their order makes no difference, and the recorder gives both orders the same form.
	/// </summary>
	[Test]
	public async Task ACastAndANullCheckHaveOneOrder()
	{
		EffectRecorder castFirst = new(terms, 0, [], []);
		castFirst.CheckCast(0, Reference, game.Unit);
		castFirst.CheckNotNull(0, Reference);
		EffectRecorder checkFirst = new(terms, 0, [], []);
		checkFirst.CheckNotNull(0, Reference);
		checkFirst.CheckCast(0, Reference, game.Unit);
		EffectRecorder other = new(terms, 0, [], []);
		other.CheckNotNull(0, Reference);
		other.CheckNotNull(0, Array);
		other.CheckCast(0, Reference, game.Unit);

		using (Assert.Multiple())
		{
			await Assert.That(castFirst.Effects.Zip(checkFirst.Effects, (a, b) => a.IsSameAs(b)).All(s => s)).IsTrue();
			await Assert.That(castFirst.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.ThrowIf, EffectKind.NullCheck])).IsTrue();
			await Assert.That(checkFirst.Effects.Count).IsEqualTo(2);
			await Assert.That(other.Effects[2].Arguments[0]).IsSameReferenceAs(terms.Not(terms.IsInstance(Reference, game.Unit))).Because("another check is in between");
		}
	}

	[Test]
	public async Task OnlyTypesWithDerivedOnesNeedACheckForElements()
	{
		ManagedType strings = game.Model.GetArrayType(game.Model.StringType);
		EffectRecorder recorder = new(terms, 0, [], []);
		game.Model.StringType.Definition!.IsSealed = true;
		recorder.CheckElement(0, terms.Argument(2, strings), game.Model.StringType, terms.Argument(3, game.Model.StringType));
		recorder.CheckElement(0, terms.Argument(4, game.Model.GetArrayType(game.Unit)), game.Unit, terms.Null());
		int before = recorder.Effects.Count;
		recorder.CheckElement(0, terms.Argument(4, game.Model.GetArrayType(game.Unit)), game.Unit, terms.Argument(5, game.Unit));

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(0);
			await Assert.That(recorder.Effects.Single().Exception).IsEqualTo(RuntimeException.ArrayTypeMismatch);
			await Assert.That(strings.IsExact).IsTrue();
			await Assert.That(game.Model.GetArrayType(game.Unit).IsExact).IsFalse();
		}
	}

	private static bool IsRefuted(Term[] refuted, Term condition)
	{
		return ConditionFacts.IsRefuted(refuted, r => false, condition);
	}

	private Term IsOutOfRange(int index)
	{
		return terms.IsOutOfRange(Array, terms.Constant((UInt128)index, 32));
	}
}
