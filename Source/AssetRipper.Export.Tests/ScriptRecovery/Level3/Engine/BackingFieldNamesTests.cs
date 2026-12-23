using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

/// <summary>
/// An obfuscator gives an auto-property and its field names that have nothing in common.
/// </summary>
internal class BackingFieldNamesTests
{
	private const string Obfuscated = "<QXV>k__BackingField";
	private readonly EmissionFixture fixture = new();

	private SampleGame Game => fixture.Game;

	private TypeDefinition Unit => Game.Unit.Definition!;

	[Test]
	public async Task AFieldGetsTheNameOfThePropertyThatUsesIt()
	{
		ManagedField field = AddField(Obfuscated, Game.Int32);
		AddProperty("ABC", Game.Int32, Read(field), Write(field));

		int count = Restore();
		string source = fixture.Print(fixture.AddMethod("Run", Game.Int32), (t, r) => r.Load(t.FieldAddress(Self(t), field), Game.Int32));

		using (Assert.Multiple())
		{
			await Assert.That(count).IsEqualTo(1);
			await Assert.That(field.Definition.Name!.Value).IsEqualTo("<ABC>k__BackingField");
			await Assert.That(source).IsEqualTo("return ABC;");
		}
	}

	/// <summary>
	/// The accessors have obfuscated names, too, so only the property says that they are the accessors.
	/// </summary>
	[Test]
	public async Task TheAccessorsCanUseTheField()
	{
		ManagedField field = AddField(Obfuscated, Game.Int32);
		PropertyDefinition property = AddProperty("ABC", Game.Int32, Read(field), Write(field));
		AccessRules access = new(Game.Model);
		ManagedMethod getter = Game.Model.GetManagedMethod(property.GetMethod!);
		bool before = access.IsCompilerGenerated(getter, field);

		Restore();

		using (Assert.Multiple())
		{
			await Assert.That(before).IsTrue();
			await Assert.That(access.IsCompilerGenerated(getter, field)).IsFalse();
			await Assert.That(access.IsCompilerGenerated(Game.Model.GetManagedMethod(property.SetMethod!), field)).IsFalse();
			await Assert.That(access.IsCompilerGenerated(fixture.AddMethod("Run", null), field)).IsTrue();
		}
	}

	[Test]
	public async Task AllPartsOfAStructureBelongToTheProperty()
	{
		ManagedField field = AddField(Obfuscated, Game.Point);
		SampleTypeLayout layout = new(Game.Model);
		Term[] ReadParts(TermFactory t, EffectRecorder r)
		{
			return [.. layout.GetLeaves(Game.Point)!.Value.Select(l => r.Load(l.Path.Aggregate(t.FieldAddress(Self(t), field), t.FieldAddress), l.Type))];
		}

		PropertyDefinition swapped = AddProperty("DEF", Game.Point, (t, r) => t.Aggregate(Game.Point, [.. ReadParts(t, r).Reverse()]), null);
		int wrong = Restore();
		Unit.Properties.Remove(swapped);
		AddProperty("ABC", Game.Point, (t, r) => t.Aggregate(Game.Point, [.. ReadParts(t, r)]), null);
		int right = Restore();

		using (Assert.Multiple())
		{
			await Assert.That(wrong).IsEqualTo(0).Because("the parts are in the wrong order");
			await Assert.That(right).IsEqualTo(1);
		}
	}

	/// <summary>
	/// <c>int ABC { get; set; } int DEF => ABC;</c>
	/// </summary>
	[Test]
	[Arguments(true, false, "<ABC>k__BackingField")]
	[Arguments(false, true, "<DEF>k__BackingField")]
	[Arguments(true, true, Obfuscated)]
	[Arguments(false, false, Obfuscated)]
	public async Task OfTwoPropertiesTheOneOfTheCompilerHasTheField(bool isFirstGenerated, bool isSecondGenerated, string expected)
	{
		ManagedField field = AddField(Obfuscated, Game.Int32);
		AddProperty("ABC", Game.Int32, Read(field), null, isFirstGenerated);
		AddProperty("DEF", Game.Int32, Read(field), null, isSecondGenerated);

		Restore();

		await Assert.That(field.Definition.Name!.Value).IsEqualTo(expected);
	}

	[Test]
	public async Task OnlyAccessorsThatDoNothingElseShowThePair()
	{
		ManagedField field = AddField(Obfuscated, Game.Int32);
		ManagedField other = AddField("other", Game.Int32);
		(string Because, Func<TermFactory, EffectRecorder, Term?>? Read, Func<TermFactory, EffectRecorder, Term?>? Write)[] cases =
		[
			("it returns something else", (t, r) => t.Add(Read(field)(t, r)!, t.Constant(1, 32)), Write(field)),
			("it returns another field", Read(other), Write(field)),
			("it stores another field", Read(field), Write(other)),
			("it stores something else", Read(field), (t, r) =>
			{
				r.Store(0, t.FieldAddress(Self(t), field), Game.Int32, t.Constant(1, 32));
				return null;
			}),
			("it does more", Read(field), (t, r) =>
			{
				Write(field)(t, r);
				return Write(other)(t, r);
			}),
			("it does nothing", Read(field), (_, _) => null),
			("there is no code", null, null),
		];
		foreach ((string because, Func<TermFactory, EffectRecorder, Term?>? read, Func<TermFactory, EffectRecorder, Term?>? write) in cases)
		{
			PropertyDefinition property = AddProperty("ABC", Game.Int32, read, write);

			int count = Restore();
			Unit.Properties.Remove(property);

			await Assert.That(count).IsEqualTo(0).Because(because);
		}
		await Assert.That(field.Definition.Name!.Value).IsEqualTo(Obfuscated);
	}

	[Test]
	public async Task ANameThatMeansSomethingStays()
	{
		ManagedField serialized = AddField(Obfuscated, Game.Int32);
		TypeReference attribute = new(Game.Scripts, Game.Scripts.CorLibTypeFactory.CorLibScope, "UnityEngine", "SerializeField");
		serialized.Definition.CustomAttributes.Add(new CustomAttribute(new MemberReference(attribute, ".ctor", MethodSignature.CreateInstance(Game.Scripts.CorLibTypeFactory.Void)), new CustomAttributeSignature()));
		AddProperty("ABC", Game.Int32, Read(serialized), Write(serialized));
		ManagedField ordinary = AddField("rank", Game.Int32);
		AddProperty("Rank", Game.Int32, Read(ordinary), Write(ordinary));
		ManagedField known = fixture.AddProperty(Unit, "Tier", Game.Int32);
		AddProperty("GHI", Game.Int32, Read(known), Write(known));

		int count = Restore();

		using (Assert.Multiple())
		{
			await Assert.That(count).IsEqualTo(0);
			await Assert.That(serialized.Definition.Name!.Value).IsEqualTo(Obfuscated).Because("the assets of the game contain this name");
			await Assert.That(ordinary.Definition.Name!.Value).IsEqualTo("rank").Because("source code can use this field");
			await Assert.That(known.Definition.Name!.Value).IsEqualTo("<Tier>k__BackingField").Because("this field has a property already");
		}
	}

	private int Restore()
	{
		return new BackingFieldNames(Game.Model, fixture.Summaries).Restore([Unit]);
	}

	private ManagedField AddField(string name, ManagedType type)
	{
		return fixture.AddField(Unit, name, type, FieldAttributes.Private);
	}

	/// <summary>
	/// Adds a property whose accessors have names that say nothing.
	/// </summary>
	private PropertyDefinition AddProperty(string name, ManagedType type, Func<TermFactory, EffectRecorder, Term?>? read, Func<TermFactory, EffectRecorder, Term?>? write, bool isGenerated = true)
	{
		ManagedMethod getter = Add($"{name}1", type, [], read);
		ManagedMethod? setter = write is null ? null : Add($"{name}2", null, [type], write);
		if (isGenerated)
		{
			fixture.MarkAsGenerated(getter.Definition);
		}
		PropertyDefinition property = new(name, PropertyAttributes.None, PropertySignature.CreateInstance(type.Signature));
		property.SetSemanticMethods(getter.Definition, setter?.Definition);
		Unit.Properties.Add(property);
		return property;
	}

	private ManagedMethod Add(string name, ManagedType? returnType, ManagedType[] parameters, Func<TermFactory, EffectRecorder, Term?>? lift)
	{
		ManagedMethod method = fixture.AddMethod(name, returnType, parameters);
		if (lift is not null)
		{
			CalleeMeaning meaning = new(EmissionFixture.Lift(method, lift, null, new SampleTypeLayout(Game.Model)));
			// The engine does this with every meaning, so nobody can create terms for it any more.
			meaning.Trim();
			fixture.Meanings[method] = meaning;
		}
		return method;
	}

	private static Func<TermFactory, EffectRecorder, Term?> Read(ManagedField field)
	{
		return (t, r) => r.Load(t.FieldAddress(t.Argument(0, field.Owner), field), field.Type);
	}

	private static Func<TermFactory, EffectRecorder, Term?> Write(ManagedField field)
	{
		return (t, r) =>
		{
			r.Store(0, t.FieldAddress(t.Argument(0, field.Owner), field), field.Type, t.Argument(1, field.Type));
			return null;
		};
	}

	private Term Self(TermFactory terms)
	{
		return terms.Argument(0, Game.Unit);
	}
}
