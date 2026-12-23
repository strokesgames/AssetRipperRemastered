using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

/// <summary>
/// Which methods can take the place of the same code in another one. Two methods never do that for each other.
/// </summary>
internal class InliningOrderTests
{
	private const MethodAttributes PublicStatic = MethodAttributes.Public | MethodAttributes.Static;

	private readonly EmissionFixture fixture = new();
	private readonly InliningOrder order;
	private readonly TypeDefinition holder;
	private readonly ManagedField hidden;
	private readonly ManagedField shared;

	/// <summary>
	/// <c>public class Holder { private int hidden; public static int shared; static Holder() { ... } }</c>
	/// </summary>
	public InliningOrderTests()
	{
		order = new InliningOrder(new AccessRules(Game.Model), fixture.Summaries);
		holder = fixture.AddType("Holder", Game.Scripts.CorLibTypeFactory.Object.Type);
		hidden = fixture.AddField(holder, "hidden", Game.Int32, FieldAttributes.Private);
		shared = fixture.AddField(holder, "shared", Game.Int32, FieldAttributes.Public | FieldAttributes.Static);
		fixture.AddMethod(holder, ".cctor", MethodAttributes.Private | MethodAttributes.Static, null);
	}

	private SampleGame Game => fixture.Game;

	private ManagedType Holder => Game.Model.GetManagedType(holder);

	[Test]
	public async Task AMethodThatNeedsNoHelpComesFirst()
	{
		ManagedMethod getter = Define(holder, "GetLarge", (t, r) => t.Add(t.Multiply(Load(t, r, hidden), Load(t, r, hidden)), t.Constant(7, 32)));
		ManagedMethod other = Define(Game.Unit.Definition!, "ReadSmall", (t, r) => Load(t, r, hidden));

		using (Assert.Multiple())
		{
			await Assert.That(IsAllowed(other, getter)).IsTrue();
			await Assert.That(IsAllowed(getter, other)).IsFalse();
		}
	}

	[Test]
	public async Task ASmallerMethodComesBeforeALargerOne()
	{
		ManagedMethod small = Define(holder, "GetSmall", (t, r) => Load(t, r, hidden));
		ManagedMethod large = Define(holder, "GetLarge", (t, r) => t.Add(Load(t, r, hidden), t.Constant(7, 32)));
		ManagedMethod copy = Define(holder, "GetCopy", (t, r) => Load(t, r, hidden));

		using (Assert.Multiple())
		{
			await Assert.That(IsAllowed(large, small)).IsTrue();
			await Assert.That(IsAllowed(small, large)).IsFalse();
			await Assert.That(IsAllowed(small, copy) || IsAllowed(copy, small)).IsFalse().Because("each one could be the other");
			await Assert.That(IsAllowed(small, small)).IsFalse();
		}
	}

	/// <summary>
	/// A class initialization needs the help of another method only if nothing behind it uses the class.
	/// </summary>
	[Test]
	public async Task AnInitializationWithASourceNeedsNoHelp()
	{
		ManagedMethod withSource = Define(Game.Unit.Definition!, "GetShared", (t, r) =>
		{
			r.InitializeClass(0, Holder);
			return t.Add(t.Multiply(r.Load(t.FieldAddress(null, shared), Game.Int32), t.Argument(1, Game.Int32)), t.Constant(7, 32));
		});
		ManagedMethod withoutSource = Define(Game.Unit.Definition!, "GetNumber", (t, r) =>
		{
			r.InitializeClass(0, Holder);
			return t.Argument(1, Game.Int32);
		});

		using (Assert.Multiple())
		{
			await Assert.That(IsAllowed(withoutSource, withSource)).IsTrue();
			await Assert.That(IsAllowed(withSource, withoutSource)).IsFalse();
		}
	}

	/// <summary>
	/// A constructor that does nothing but call the one of its base type has the same code as that one.
	/// </summary>
	[Test]
	public async Task AConstructorComesBehindTheOneOfItsBaseType()
	{
		ManagedMethod entity = Game.FindMethod("Entity", ".ctor");
		ManagedMethod middle = DefineConstructor("Middle", entity.Owner.Definition!);
		ManagedMethod last = DefineConstructor("Last", middle.Owner.Definition!);

		using (Assert.Multiple())
		{
			await Assert.That(IsAllowed(last, middle)).IsTrue();
			await Assert.That(IsAllowed(last, last)).IsFalse();
		}

		ManagedMethod DefineConstructor(string name, TypeDefinition baseType)
		{
			ManagedType type = Game.Model.GetManagedType(fixture.AddType(name, baseType));
			return fixture.Define(type, ".ctor", MethodAttributes.Public, null, [], (t, r) => r.Call(0, entity, [t.Argument(0, type)]));
		}
	}

	/// <summary>
	/// <c>struct S { S(int value) : this((uint)value) }</c> and <c>S(uint value) : this((int)value)</c>, as it was in a real game.
	/// </summary>
	[Test]
	public async Task ConstructorsOfTheSameStructureDoNotCallEachOther()
	{
		ManagedType point = Game.Point;
		ManagedMethod first = fixture.Define(point, ".ctor", MethodAttributes.Public, null, [Game.Int32], (t, r) => null);
		ManagedMethod second = fixture.Define(point, ".ctor", MethodAttributes.Public, null, [Game.Int64], (t, r) => null);
		ManagedMethod user = Define(holder, "Use", (t, r) => t.Constant(1, 32));

		using (Assert.Multiple())
		{
			await Assert.That(IsAllowed(first, second) || IsAllowed(second, first)).IsFalse();
			await Assert.That(IsAllowed(user, first)).IsTrue();
		}
	}

	/// <summary>
	/// <c>TextureId(int index) { this = new TextureId(index); }</c> came out of the engine. Libraries follow the same rules, or running
	/// their recovered bodies says nothing.
	/// </summary>
	[Test]
	public async Task ALibraryDoesNotCallItselfEither()
	{
		ManagedMethod constructor = fixture.Define(Game.Point, ".ctor", MethodAttributes.Public, null, [Game.Int32], (t, r) => null);
		ManagedMethod other = fixture.Define(Game.Point, ".ctor", MethodAttributes.Public, null, [Game.Int64], (t, r) => null);
		ManagedMethod small = Define(holder, "GetSmall", (t, r) => Load(t, r, hidden));
		ManagedMethod large = Define(holder, "GetLarge", (t, r) => t.Add(Load(t, r, hidden), t.Constant(7, 32)));
		Game.Scripts.Assembly!.Name = "UnityEngine.TestModule";

		using (Assert.Multiple())
		{
			await Assert.That(IsAllowed(constructor, constructor)).IsFalse();
			await Assert.That(IsAllowed(constructor, other) || IsAllowed(other, constructor)).IsFalse();
			await Assert.That(IsAllowed(large, small)).IsTrue();
			await Assert.That(IsAllowed(small, large)).IsFalse();
		}
	}

	private bool IsAllowed(ManagedMethod caller, ManagedMethod callee)
	{
		return order.IsAllowed(caller, fixture.Meanings[callee]);
	}

	/// <summary>
	/// Adds a static method that takes a holder and a number.
	/// </summary>
	private ManagedMethod Define(TypeDefinition type, string name, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		return fixture.Define(Game.Model.GetManagedType(type), name, PublicStatic, Game.Int32, [Holder, Game.Int32], lift);
	}

	private Term Load(TermFactory terms, EffectRecorder recorder, ManagedField field)
	{
		return recorder.Load(terms.FieldAddress(terms.Argument(0, Holder), field), Game.Int32);
	}
}
