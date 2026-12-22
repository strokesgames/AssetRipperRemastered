using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

internal class ValueRulesTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	private Term Reference => terms.Argument(0, game.Unit);

	[Test]
	public async Task AReferenceIsNoNumberAndANumberNoReference()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason(Reference, game.Unit)).IsNull();
			await Assert.That(FindReason(terms.Null(), game.Unit)).IsNull();
			await Assert.That(FindReason(terms.StringLiteral("a"), game.Model.StringType)).IsNull();
			await Assert.That(FindReason(terms.Constant(5, 64), game.Int64)).IsNull();
			await Assert.That(FindReason(Reference, game.Int64)).IsEqualTo(StubReason.ReferenceUsedAsInteger);
			await Assert.That(FindReason(terms.Constant(5, 64), game.Unit)).IsEqualTo(StubReason.UntypedMemory);
			await Assert.That(FindReason(terms.Add(Reference, terms.Constant(8, 64)), game.Unit)).IsEqualTo(StubReason.ReferenceUsedAsInteger);
			await Assert.That(FindReason(terms.IfThenElse(terms.IsZero(terms.Unknown(32)), Reference, terms.Null()), game.Unit)).IsNull();
		}
	}

	[Test]
	public async Task HandlesAreNoObjects()
	{
		Term method = terms.MethodHandle(game.FindMethod("Unit", "Tick"));

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(method, game.Int64)).IsNull().Because("IL has an instruction for the address of a method");
			await Assert.That(FindReason(method, game.Unit)).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(FindReason(terms.TypeHandle(game.Unit), game.Unit)).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(FindReason(terms.TypeHandle(game.Unit), game.Int64)).IsEqualTo(StubReason.ReferenceUsedAsInteger);
		}
	}

	[Test]
	public async Task TypesThatAreNotEnabledAreRefused()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason(terms.Constant(0, 64), game.Model.GetManagedType(game.Int32.Signature.MakePointerType()))).IsEqualTo(StubReason.UnsafeCode);
			await Assert.That(FindReason(Reference, game.Model.GetByReferenceType(game.Int32))).IsEqualTo(StubReason.ByReference);
		}
	}

	[Test]
	public async Task TheMostTellingReasonIsGiven()
	{
		Term undefined = terms.Undefined(64);
		Term runtime = terms.Runtime(new RuntimeValue(RuntimeValueKind.StaticFields, 1), 64);

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(undefined, game.Int64)).IsEqualTo(StubReason.UndefinedValue);
			await Assert.That(FindReason(terms.Add(undefined, terms.StackPointer()), game.Int64)).IsEqualTo(StubReason.StackAddressEscapes);
			await Assert.That(FindReason(terms.Add(terms.Multiply(undefined, runtime), terms.StackPointer()), game.Int64)).IsEqualTo(StubReason.ByReference);
		}
	}

	private static StubReason? FindReason(Term value, ManagedType type)
	{
		try
		{
			ValueRules.Check(value, type);
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}
}
