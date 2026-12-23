using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// The fields of auto-properties, which the machine code uses after the native compiler has put the accessors into their callers.
/// </summary>
internal class AutoPropertyTests
{
	private readonly EmissionFixture fixture = new();

	private SampleGame Game => fixture.Game;

	private TypeDefinition Unit => Game.Unit.Definition!;

	[Test]
	public async Task AFieldIsReadThroughItsProperty()
	{
		ManagedField rank = fixture.AddProperty(Unit, "Rank", Game.Int32);
		string own = fixture.Print(fixture.AddMethod("Run", Game.Int32), (t, r) => t.Add(Load(r, t, Self(t), rank), t.Constant(1, 32)));
		string other = fixture.Print(fixture.AddMethod("RunOther", Game.Int32, Game.Unit), (t, r) =>
		{
			r.CheckNotNull(0, Other(t));
			return Load(r, t, Other(t), rank);
		});

		using (Assert.Multiple())
		{
			await Assert.That(own).IsEqualTo("return Rank + 1;");
			await Assert.That(other).IsEqualTo("return P_0.Rank;");
		}
	}

	[Test]
	public async Task AFieldIsWrittenThroughItsProperty()
	{
		ManagedField rank = fixture.AddProperty(Unit, "Rank", Game.Int32);
		string source = fixture.Print(fixture.AddMethod("Run", null, Game.Unit), (t, r) =>
		{
			r.Store(0, t.FieldAddress(Self(t), rank), Game.Int32, t.Constant(3, 32));
			r.CheckNotNull(0, Other(t));
			r.Store(0, t.FieldAddress(Other(t), rank), Game.Int32, t.Add(Load(r, t, Other(t), rank), t.Constant(1, 32)));
			return null;
		});

		await Assert.That(source).IsEqualTo("Rank = 3;\nP_0.Rank++;");
	}

	[Test]
	public async Task AStaticPropertyInitializesItsClass()
	{
		ManagedField limit = fixture.AddProperty(Game.Registry.Definition!, "Limit", Game.Int32, MethodAttributes.Public | MethodAttributes.Static);
		string source = fixture.Print(fixture.AddMethod("Run", null), (t, r) =>
		{
			r.InitializeClass(0, Game.Registry);
			Term address = t.FieldAddress(null, limit);
			r.Store(0, address, Game.Int32, t.Add(r.Load(address, Game.Int32), t.Constant(2, 32)));
			return null;
		});

		await Assert.That(source).IsEqualTo("Registry.Limit += 2;");
	}

	[Test]
	public async Task APartOfAStructureIsReadFromTheProperty()
	{
		ManagedField spot = fixture.AddProperty(Unit, "Spot", Game.Point);
		ManagedField y = Game.FindField("Point", "Y");
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32), (t, r) => r.Load(t.FieldAddress(t.FieldAddress(Self(t), spot), y), Game.Int32));
		StubReason? written = fixture.FindReason(fixture.AddMethod("Move", null), (t, r) =>
		{
			r.Store(0, t.FieldAddress(t.FieldAddress(Self(t), spot), y), Game.Int32, t.Constant(1, 32));
			return null;
		});

		using (Assert.Multiple())
		{
			await Assert.That(source).IsEqualTo("return Spot.Y;");
			await Assert.That(written).IsEqualTo(StubReason.CompilerGeneratedMember).Because("a property returns a copy, so C# cannot change a part of it");
		}
	}

	/// <summary>
	/// <c>public int Rank { get; private set; }</c> and <c>public int Level { get; }</c>
	/// </summary>
	[Test]
	public async Task APropertyIsOnlyUsedAsTheSourceCould()
	{
		TypeDefinition entity = Game.FindType("Entity").Definition!;
		ManagedField rank = fixture.AddProperty(entity, "Rank", Game.Int32);
		entity.Methods.Single(m => m.Name == "set_Rank").Attributes = MethodAttributes.Private | MethodAttributes.SpecialName;
		ManagedField level = fixture.AddProperty(entity, "Tier", Game.Int32, hasSetter: false);
		ManagedField size = fixture.AddProperty(entity, "Size", Game.Int32, MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot);

		using (Assert.Multiple())
		{
			await Assert.That(Write(rank)).IsEqualTo(StubReason.InaccessibleMember);
			await Assert.That(Write(level)).IsEqualTo(StubReason.CompilerGeneratedMember);
			await Assert.That(Write(size)).IsNull().Because("that is base.Size");
			await Assert.That(fixture.FindReason(fixture.AddMethod("Read", Game.Int32, Game.Unit), (t, r) =>
			{
				r.CheckNotNull(0, Other(t));
				return Load(r, t, Other(t), size);
			})).IsEqualTo(StubReason.DirectCallToOverridableMethod).Because("another type can have another accessor");
		}

		StubReason? Write(ManagedField field)
		{
			return fixture.FindReason(fixture.AddMethod($"Write{field.Definition.MetadataToken}", null), (t, r) =>
			{
				r.Store(0, t.FieldAddress(Self(t), field), Game.Int32, t.Constant(1, 32));
				return null;
			});
		}
	}

	/// <summary>
	/// <c>public int Tier { get; } public int Rank { get; set; } = 7; public Tower(int tier) { Tier = tier; Rank = 8; }</c>
	/// </summary>
	[Test]
	public async Task AConstructorAssignsToAPropertyWithoutASetter()
	{
		TypeDefinition tower = fixture.AddType("Tower", Game.FindType("Entity").Definition!);
		ManagedType type = Game.Model.GetManagedType(tower);
		ManagedField tier = fixture.AddProperty(tower, "Tier", Game.Int32, hasSetter: false);
		ManagedField rank = fixture.AddProperty(tower, "Rank", Game.Int32);
		ManagedField count = fixture.AddProperty(tower, "Count", Game.Int32, hasSetter: false);
		ManagedMethod constructor = fixture.AddMethod(tower, ".ctor", MethodAttributes.Public, null, Game.Int32);
		ManagedMethod entityConstructor = Game.FindMethod("Entity", ".ctor");
		LiftedMethod method = EmissionFixture.Lift(constructor, (t, r) =>
		{
			Term self = t.Argument(0, type);
			r.Store(0, t.FieldAddress(self, rank), Game.Int32, t.Constant(7, 32));
			r.Store(0, t.FieldAddress(self, count), Game.Int32, t.Constant(9, 32));
			r.Call(0, entityConstructor, [self]);
			r.Store(0, t.FieldAddress(self, tier), Game.Int32, t.Argument(1, Game.Int32));
			r.Store(0, t.FieldAddress(self, rank), Game.Int32, t.Constant(8, 32));
			return null;
		});
		GeneratedBody body = fixture.Generate(method);
		CheckResult result = fixture.Check(method, body);
		new GeneratedBodyImporter().Attach(constructor.Definition, body);
		string source = fixture.PrintType(type);

		using (Assert.Multiple())
		{
			await Assert.That(result.IsAccepted).IsTrue().Because($"{result.Obligation} {result.Detail}");
			await Assert.That(source).Contains("set;\n\t} = 7;");
			await Assert.That(source).Contains("get;\n\t} = 9;");
			await Assert.That(source).Contains("\t{\n\t\tTier = P_0;\n\t\tRank = 8;\n\t}");
			await Assert.That(source).DoesNotContain("BackingField");
		}
	}

	/// <summary>
	/// <c>public int Rank { get; set; } = 7; public int Tier { get; } = 9; public Tower(int count) { Count = count; } public Tower() { }</c>.
	/// With two constructors, nothing says that the values come from the declaration, so each constructor assigns them.
	/// </summary>
	[Test]
	public async Task WithTwoConstructorsTheValueOfAPropertyIsAssigned()
	{
		TypeDefinition tower = fixture.AddType("Tower", Game.FindType("Entity").Definition!);
		ManagedType type = Game.Model.GetManagedType(tower);
		ManagedField rank = fixture.AddProperty(tower, "Rank", Game.Int32);
		ManagedField tier = fixture.AddProperty(tower, "Tier", Game.Int32, hasSetter: false);
		ManagedField count = fixture.AddProperty(tower, "Count", Game.Int32);
		ManagedMethod constructor = fixture.AddMethod(tower, ".ctor", MethodAttributes.Public, null, Game.Int32);
		fixture.AddMethod(tower, ".ctor", MethodAttributes.Public, null);
		ManagedMethod entityConstructor = Game.FindMethod("Entity", ".ctor");
		fixture.EmptyMethods.Add(entityConstructor);
		string source = fixture.Print(constructor, "Tower", (t, r) =>
		{
			Term self = t.Argument(0, type);
			r.Store(0, t.FieldAddress(self, rank), Game.Int32, t.Constant(7, 32));
			r.Store(0, t.FieldAddress(self, tier), Game.Int32, t.Constant(9, 32));
			r.Call(0, entityConstructor, [self]);
			r.Store(0, t.FieldAddress(self, count), Game.Int32, t.Argument(1, Game.Int32));
			return null;
		});

		await Assert.That(source).IsEqualTo("Rank = 7;\nTier = 9;\nCount = P_0;");
	}

	/// <summary>
	/// <c>public Slot Place { get; set; } int Run() { return Place.GetNumber() + 1; }</c>, where <c>GetNumber</c> returns a private field of the
	/// structure. <c>int? Place</c> and <c>Place.HasValue</c> are the same.
	/// </summary>
	[Test]
	public async Task AMethodOfAStructureInAPropertyReadsACopy()
	{
		SampleTypeLayout layout = new(Game.Model);
		TypeDefinition definition = fixture.AddType("Slot", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed);
		ManagedType slot = Game.Model.GetManagedType(definition);
		ManagedField number = fixture.AddField(definition, "number", Game.Int32, FieldAttributes.Private);
		ManagedMethod getNumber = fixture.AddMethod(definition, "GetNumber", MethodAttributes.Public, Game.Int32);
		fixture.Meanings[getNumber] = new CalleeMeaning(EmissionFixture.Lift(getNumber, (t, r) => r.Load(t.FieldAddress(t.Argument(0, getNumber.ArgumentTypes[0]), number), Game.Int32), null, layout));
		ManagedField place = fixture.AddProperty(Unit, "Place", slot);
		ManagedMethod getter = Game.FindMethod("Unit", "get_Place");
		fixture.Meanings[getter] = new CalleeMeaning(EmissionFixture.Lift(getter, (t, r) => t.Aggregate(slot, [Read(t, r)]), null, layout));
		LiftedMethod method = EmissionFixture.Lift(fixture.AddMethod("Run", Game.Int32), (t, r) => t.Add(Read(t, r), t.Constant(1, 32)), null, layout);

		await Assert.That(fixture.Print(method)).IsEqualTo("return Place.GetNumber() + 1;");

		Term Read(TermFactory terms, EffectRecorder recorder)
		{
			return recorder.Load(terms.FieldAddress(terms.FieldAddress(Self(terms), place), number), Game.Int32);
		}
	}

	/// <summary>
	/// The checker finds everything itself, whatever the witness says.
	/// </summary>
	[Test]
	public async Task AWrongClaimAboutAnAccessorIsRefused()
	{
		ManagedField rank = fixture.AddProperty(Unit, "Rank", Game.Int32);
		ManagedField level = fixture.AddProperty(Unit, "Tier", Game.Int32);
		ManagedMethod run = fixture.AddMethod("Run", null, Game.Unit);
		LiftedMethod method = EmissionFixture.Lift(run, (t, r) =>
		{
			r.CheckNotNull(0, Other(t));
			r.Store(0, t.FieldAddress(Other(t), rank), Game.Int32, Load(r, t, Self(t), rank));
			return null;
		});
		MethodDefinition getter = Find("get_Rank");
		MethodDefinition setter = Find("set_Rank");
		MethodDefinition otherGetter = Find("get_Tier");

		using (Assert.Multiple())
		{
			await Assert.That(Check([2, 3], new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, getter), new(CilOpCodes.Callvirt, setter), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.None);
			await Assert.That(Check([2], new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, getter), new(CilOpCodes.Callvirt, setter), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.SameEffects).Because("a call that is not claimed stays a call");
			await Assert.That(Check([2, 3], new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, otherGetter), new(CilOpCodes.Callvirt, setter), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.SameEffects).Because("it is another property");
			await Assert.That(Check([2, 3], new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, getter), new(CilOpCodes.Call, setter), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.SameEffects).Because("it is another object");
			await Assert.That(Check([3, 4], new(CilOpCodes.Nop), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, getter), new(CilOpCodes.Call, setter), new(CilOpCodes.Ret))).IsNotEqualTo(ProofObligation.None).Because("nothing checks the object");
			await Assert.That(Check([1, 2], new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, getter), new(CilOpCodes.Callvirt, setter), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.WitnessShape).Because("instruction 1 is no call");
			await Assert.That(Check([], new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, rank.Definition), new(CilOpCodes.Stfld, rank.Definition), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.AccessibleMembers).Because("C# has no name for the field");
			await Assert.That(level.Name).IsEqualTo("<Tier>k__BackingField");
		}

		MethodDefinition Find(string name)
		{
			return Unit.Methods.Single(m => m.Name == name);
		}

		ProofObligation Check(int[] inlined, params CilInstruction[] code)
		{
			CilMethodBody body = new();
			body.Instructions.AddRange(code);
			return fixture.Check(method, new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], [], [.. inlined]))).Obligation;
		}
	}

	private Term Self(TermFactory terms)
	{
		return terms.Argument(0, Game.Unit);
	}

	private Term Other(TermFactory terms)
	{
		return terms.Argument(1, Game.Unit);
	}

	private static Term Load(EffectRecorder recorder, TermFactory terms, Term container, ManagedField field)
	{
		return recorder.Load(terms.FieldAddress(container, field), field.Type);
	}
}
