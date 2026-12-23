using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// The source code for methods that use structures.
/// </summary>
internal class StructureTests
{
	private readonly EmissionFixture fixture = new();

	private SampleGame Game => fixture.Game;

	private ManagedType Spot => Game.FindType("Spot");

	private ManagedField Position => Game.FindField("Unit", "position");

	private ManagedField X => Game.FindField("Point", "X");

	private ManagedField Y => Game.FindField("Point", "Y");

	[Test]
	public async Task AWholeStructureIsPassedOn()
	{
		string source = Print(fixture.AddMethod("Run", null, Game.Point), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			recorder.Call(0, Game.FindMethod("Unit", "MoveTo"), [self, terms.Argument(1, Game.Point)]);
			recorder.Call(0, Game.FindMethod("Unit", "MoveTo"), [self, LoadPoint(terms, recorder, terms.FieldAddress(self, Position))]);
			Term place = recorder.Call(0, Game.FindMethod("Unit", "Locate"), [self])!;
			recorder.Call(0, Game.FindMethod("Unit", "MoveTo"), [self, place]);
			return null;
		});

		await Assert.That(source).IsEqualTo("MoveTo(P_0);\nMoveTo(position);\nMoveTo(Locate());");
	}

	[Test]
	public async Task AWholeStructureIsStored()
	{
		string source = Print(fixture.AddMethod("Run", null), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term place = recorder.Call(0, Game.FindMethod("Unit", "Locate"), [self])!;
			StorePoint(terms, recorder, terms.FieldAddress(self, Position), place);
			return null;
		});

		await Assert.That(source).IsEqualTo("position = Locate();");
	}

	[Test]
	public async Task PartsOfStructuresAreFields()
	{
		ManagedType int32 = Game.Int32;
		string source = Print(fixture.AddMethod("Run", int32, Spot), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term spot = terms.Argument(1, Spot);
			recorder.Call(0, Game.FindMethod("Unit", "MoveTo"), [self, terms.Aggregate(Game.Point, [terms.Member(spot, 0, int32), terms.Member(spot, 1, int32)])]);
			Term place = recorder.Call(0, Game.FindMethod("Unit", "Locate"), [self])!;
			return terms.Subtract(terms.Member(place, 1, int32), terms.Member(spot, 0, int32));
		});

		await Assert.That(source).IsEqualTo("MoveTo(P_0.place);\nreturn Locate().Y - P_0.place.X;");
	}

	[Test]
	public async Task AResultOfWhichSeveralPartsAreUsedGetsALocal()
	{
		string source = Print(fixture.AddMethod("Run", Game.Int32), (terms, recorder) =>
		{
			Term place = recorder.Call(0, Game.FindMethod("Unit", "Locate"), [terms.Argument(0, Game.Unit)])!;
			return terms.Subtract(terms.Member(place, 0, Game.Int32), terms.Member(place, 1, Game.Int32));
		});

		await Assert.That(source).IsEqualTo("Point point = Locate();\nreturn point.X - point.Y;");
	}

	[Test]
	public async Task AStructureIsFilledFieldByField()
	{
		string source = Print(fixture.AddMethod("Run", null, Game.Int32), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term place = LoadPoint(terms, recorder, terms.FieldAddress(self, Position));
			Term moved = terms.Aggregate(Game.Point, [terms.Add(place.Arguments[0], terms.Argument(1, Game.Int32)), terms.Constant(0, 32)]);
			StorePoint(terms, recorder, terms.FieldAddress(self, Position), moved);
			return null;
		});

		await Assert.That(source).IsEqualTo("position = new Point\n{\nX = position.X + P_0\n};");
	}

	[Test]
	public async Task AnEmptyStructureIsTheDefault()
	{
		string source = Print(fixture.AddMethod("Run", Spot), (terms, recorder) =>
			terms.Aggregate(Spot, [terms.Constant(0, 32), terms.Constant(0, 32), terms.Constant(0, 32), terms.Null()]));

		await Assert.That(source).IsEqualTo("return default;");
	}

	[Test]
	public async Task AStructureInAStructureIsUsedAsAWhole()
	{
		string source = Print(fixture.AddMethod("Run", Spot, Game.Point), (terms, recorder) =>
		{
			Term point = terms.Argument(1, Game.Point);
			return terms.Aggregate(Spot, [terms.Member(point, 0, Game.Int32), terms.Member(point, 1, Game.Int32), terms.Constant(0x3F800000, 32), terms.Argument(0, Game.Unit)]);
		});

		await Assert.That(source).IsEqualTo("return new Spot\n{\nplace = P_0,\nangle = 1f,\nowner = this\n};");
	}

	/// <summary>
	/// Every part would need a local otherwise, and the source could not even name those of most structures of the class library.
	/// </summary>
	[Test]
	public async Task AStructureThatChangesIsSavedAsAWhole()
	{
		string source = Print(fixture.AddMethod("Run", Game.Point), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term before = LoadPoint(terms, recorder, terms.FieldAddress(self, Position));
			recorder.Call(0, Game.FindMethod("Unit", "Enlist"), [self]);
			return before;
		});

		await Assert.That(source).IsEqualTo("Point result = position;\nEnlist();\nreturn result;");
	}

	/// <summary>
	/// The number in it is the same as the structure in memory, but not in the source.
	/// </summary>
	[Test]
	[Arguments(false, "Key key = Game.key;\nUse(key);\nUse(key);")]
	[Arguments(true, "Key key = Game.key;\nSetHealth(key.id);\nUse(key);")]
	public async Task AStructureWithOnePartIsSavedAsAWhole(bool isPartUsed, string expected)
	{
		TypeDefinition definition = fixture.AddType("Key", Game.Point.Definition!.BaseType!, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout);
		ManagedField id = fixture.AddField(definition, "id", Game.Int32);
		ManagedType key = id.Owner;
		ManagedField shared = fixture.AddField(fixture.AddType("Game", Game.Model.ObjectType.Definition!), "key", key, FieldAttributes.Public | FieldAttributes.Static);
		ManagedMethod use = fixture.AddMethod("Use", null, key);
		string source = Print(fixture.AddMethod("Run", null), (terms, recorder) =>
		{
			Term self = terms.Argument(0, Game.Unit);
			Term value = recorder.Load(terms.FieldAddress(terms.FieldAddress(null, shared), id), Game.Int32);
			if (isPartUsed)
			{
				recorder.Call(0, Game.FindMethod("Unit", "SetHealth"), [self, value]);
			}
			else
			{
				recorder.Call(0, use, [self, terms.Aggregate(key, [value])]);
			}
			recorder.Call(0, use, [self, terms.Aggregate(key, [value])]);
			return null;
		});

		await Assert.That(source).IsEqualTo(expected);
	}

	[Test]
	public async Task OnePartOfAStructureCanBeStored()
	{
		string source = Print(fixture.AddMethod("Run", null), (terms, recorder) =>
		{
			recorder.Store(0, terms.FieldAddress(terms.FieldAddress(terms.Argument(0, Game.Unit), Position), Y), Game.Int32, terms.Constant(3, 32));
			return null;
		});

		await Assert.That(source).IsEqualTo("position.Y = 3;");
	}

	[Test]
	public async Task FieldsThatCannotBeNamedAreNotUsed()
	{
		TypeDefinition time = fixture.AddType("Time", new TypeReference(Game.Scripts, Game.Scripts.CorLibTypeFactory.CorLibScope, "System", "ValueType"));
		ManagedType timeType = fixture.AddField(time, "ticks", Game.Int64, FieldAttributes.Private).Owner;

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(fixture.AddMethod("Run", timeType), (terms, recorder) => terms.Aggregate(timeType, [terms.Constant(5, 64)]))).IsEqualTo(StubReason.InaccessibleMember);
			await Assert.That(FindReason(fixture.AddMethod("Run2", Game.Int64, timeType), (terms, recorder) => terms.Member(terms.Argument(1, timeType), 0, Game.Int64))).IsEqualTo(StubReason.InaccessibleMember);
			await Assert.That(FindReason(fixture.AddMethod("Run3", timeType, timeType), (terms, recorder) => terms.Argument(1, timeType))).IsNull();
		}
	}

	private Term LoadPoint(TermFactory terms, EffectRecorder recorder, Term address)
	{
		return terms.Aggregate(Game.Point, [recorder.Load(terms.FieldAddress(address, X), Game.Int32), recorder.Load(terms.FieldAddress(address, Y), Game.Int32)]);
	}

	private void StorePoint(TermFactory terms, EffectRecorder recorder, Term address, Term value)
	{
		recorder.Store(0, terms.FieldAddress(address, X), Game.Int32, terms.Member(value, 0, Game.Int32));
		recorder.Store(0, terms.FieldAddress(address, Y), Game.Int32, terms.Member(value, 1, Game.Int32));
	}

	private StubReason? FindReason(ManagedMethod method, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		return fixture.FindReason(EmissionFixture.Lift(method, lift, null, new SampleTypeLayout(Game.Model)));
	}

	/// <summary>
	/// Generates a body, proves it, and returns the lines that the decompiler prints for it.
	/// </summary>
	private string Print(ManagedMethod method, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		SampleTypeLayout layout = new(Game.Model);
		LiftedMethod lifted = EmissionFixture.Lift(method, lift, null, layout);
		GeneratedBody body = fixture.Generate(lifted);
		CheckResult result = new BodyChecker(Game.Model, layout, new AccessRules(Game.Model), new FixedSummaries()).Check(lifted, body);
		if (!result.IsAccepted)
		{
			throw new InvalidOperationException($"{result.Obligation}: {result.Detail}");
		}
		new GeneratedBodyImporter().Attach(method.Definition, body);
		return fixture.PrintType(method.Owner, method.Name);
	}
}
