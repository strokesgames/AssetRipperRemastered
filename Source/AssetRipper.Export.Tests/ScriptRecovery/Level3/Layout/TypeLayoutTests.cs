using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Layout;

internal class TypeLayoutTests
{
	private readonly SampleGame game = new();
	private readonly HandmadeFieldTables tables = new();

	private CorLibTypeFactory Types => game.Scripts.CorLibTypeFactory;

	private TypeLayout Layout => new(game.Model, tables, false);

	private ManagedType GetManaged(TypeDefinition type)
	{
		return game.Model.GetManagedType(type);
	}

	/// <summary>
	/// The leaves as text, for example <c>position.X@24</c>.
	/// </summary>
	private static string? Describe(ImmutableArray<LayoutLeaf>? leaves)
	{
		return leaves is { } known ? string.Join(" ", known.Select(l => $"{string.Join(".", l.Path.Select(f => f.Name))}@{l.Offset}")) : null;
	}

	/// <summary>
	/// Gives <c>Unit</c> the layout of a real game: 16 bytes of header, a hole after <c>alive</c> and one after <c>level</c>.
	/// </summary>
	private void SetUnit()
	{
		tables.Set(game.Unit.Definition!, 16, 20, 22, 24, 32, 40, 48, 4).Set(game.Point.Definition!, 0, 4).SetSize(game.Point.Definition!, 8);
	}

	[Test]
	public async Task AnObjectHasTheFieldsOfItsClassAndItsBases()
	{
		TypeDefinition boss = game.Scripts.AddType(null, "Boss", game.Unit.Definition);
		boss.AddField("armor", Types.Int32);
		SetUnit();
		tables.Set(boss, 56);
		TypeLayout layout = Layout;

		using (Assert.Multiple())
		{
			await Assert.That(Describe(layout.FindInstanceLeaves(game.Unit, 16, 4))).IsEqualTo("health@16");
			await Assert.That(Describe(layout.FindInstanceLeaves(GetManaged(boss), 16, 4))).IsEqualTo("health@16");
			await Assert.That(Describe(layout.FindInstanceLeaves(GetManaged(boss), 56, 4))).IsEqualTo("armor@56");
			await Assert.That(Describe(layout.FindInstanceLeaves(game.Unit, 48, 8))).IsEqualTo("position.X@48 position.Y@52");
			await Assert.That(Describe(layout.FindInstanceLeaves(game.Unit, 52, 4))).IsEqualTo("position.Y@52");
			await Assert.That(Describe(layout.FindInstanceLeaves(game.Unit, 17, 1))).IsEqualTo("health@16").Because("a part of a field is still that field");
			await Assert.That(Describe(layout.FindInstanceLeaves(game.Unit, 16, 8))).IsEqualTo("health@16 alive@20 level@22").Because("the rest is padding");
		}
	}

	/// <summary>
	/// A structure is copied with its padding, also at the end of an object, where nothing else is known.
	/// </summary>
	[Test]
	public async Task ThePaddingOfAStructureBelongsToIt()
	{
		TypeDefinition pair = game.Scripts.AddStructure("Pair", Types.Int64, Types.Int32);
		TypeDefinition holder = game.Scripts.AddType(null, "Holder");
		holder.AddField("pair", GetManaged(pair).Signature);
		tables.Set(pair, 0, 8).SetSize(pair, 16).Set(holder, 16);
		TypeLayout layout = Layout;

		using (Assert.Multiple())
		{
			await Assert.That(Describe(layout.FindInstanceLeaves(GetManaged(holder), 24, 8))).IsEqualTo("pair.f1@24");
			await Assert.That(Describe(layout.FindInstanceLeaves(GetManaged(holder), 16, 16))).IsEqualTo("pair.f0@16 pair.f1@24");
			await Assert.That(layout.FindInstanceLeaves(GetManaged(holder), 24, 16)).IsNull();
			await Assert.That(layout.FindInstanceLeaves(GetManaged(holder), 28, 4)).IsNull().Because("no field is there");
		}
	}

	[Test]
	public async Task WhatIsNotCertainlyInTheObjectIsNotKnown()
	{
		SetUnit();
		TypeLayout layout = Layout;

		using (Assert.Multiple())
		{
			await Assert.That(layout.FindInstanceLeaves(game.Unit, 56, 4)).IsNull().Because("a derived class can have a field there");
			await Assert.That(layout.FindInstanceLeaves(game.Unit, 52, 8)).IsNull();
			await Assert.That(layout.FindInstanceLeaves(game.Unit, 0, 8)).IsNull().Because("the header is no field");
			await Assert.That(layout.FindInstanceLeaves(game.Unit, 12, 8)).IsNull();
			await Assert.That(layout.FindInstanceLeaves(game.Unit, 21, 1)).IsNull().Because("no field is there");
			await Assert.That(layout.FindInstanceLeaves(game.Unit, -4, 4)).IsNull();
			await Assert.That(layout.FindInstanceLeaves(game.Unit, 16, 0)).IsNull();
			await Assert.That(layout.FindInstanceLeaves(game.Model.ObjectType, 16, 4)).IsNull();
			await Assert.That(layout.FindInstanceLeaves(game.Point, 0, 4)).IsNull().Because("a structure is no object");
			await Assert.That(layout.FindInstanceLeaves(game.Model.GetArrayType(game.Int32), 32, 4)).IsNull();
		}
	}

	[Test]
	public async Task AFieldWithoutAnOffsetLeavesAHole()
	{
		TypeDefinition type = game.Scripts.AddType(null, "Partial");
		type.AddField("first", Types.Int32);
		type.AddField("missing", Types.Int32);
		type.AddField("last", Types.Int64);
		tables.Set(type, 16, -1, 24);
		TypeLayout layout = Layout;

		using (Assert.Multiple())
		{
			await Assert.That(Describe(layout.FindInstanceLeaves(GetManaged(type), 16, 4))).IsEqualTo("first@16");
			await Assert.That(layout.FindInstanceLeaves(GetManaged(type), 16, 8)).IsNull().Because("the bytes after the first field are not padding");
		}
	}

	/// <summary>
	/// The binary only has a table for the derived class. What the base class adds depends on its generic argument.
	/// </summary>
	[Test]
	public async Task FieldsOfAGenericBaseAreComputed()
	{
		TypeDefinition derived = game.Scripts.AddType(null, "Numbers", game.FindType("Box`1").Definition!.MakeGenericInstanceType(false, [game.Int32.Signature]).ToTypeDefOrRef());
		derived.AddField("small", Types.Byte);
		derived.AddField("own", Types.Int32);
		tables.Set(game.FindType("Box`1").Definition!, 16).Set(derived, 20, 24);
		TypeLayout layout = Layout;

		using (Assert.Multiple())
		{
			await Assert.That(Describe(layout.FindInstanceLeaves(GetManaged(derived), 24, 4))).IsEqualTo("own@24");
			await Assert.That(Describe(layout.FindInstanceLeaves(GetManaged(derived), 16, 4))).IsEqualTo("value@16");
			await Assert.That(Describe(layout.FindInstanceLeaves(GetManaged(derived), 20, 8))).IsEqualTo("small@20 own@24");
		}
	}

	/// <summary>
	/// <c>class Cache&lt;T&gt; { byte state; T value; int count; static T last; static int total; [ThreadStatic] static int own; }</c>
	/// </summary>
	[Test]
	public async Task AnInstanceOfAGenericTypeFollowsItsArguments()
	{
		SetUnit();
		TypeDefinition cache = game.Scripts.AddType(null, "Cache`1");
		cache.AddGenericParameter("T");
		GenericParameterSignature parameter = new(GenericParameterType.Type, 0);
		cache.AddField("state", Types.Byte);
		cache.AddField("value", parameter);
		cache.AddField("count", Types.Int32);
		cache.AddField("own", Types.Int32, FieldAttributes.Static);
		cache.AddField("last", parameter, FieldAttributes.Static);
		cache.AddField("total", Types.Int32, FieldAttributes.Static);
		tables.SetThreadLocal(cache.Fields.Single(f => f.Name == "own"));
		TypeLayout layout = Layout;

		using (Assert.Multiple())
		{
			await Assert.That(Describe(layout.FindInstanceLeaves(GetInstance(game.Byte), 16, 8))).IsEqualTo("state@16 value@17 count@20");
			await Assert.That(Describe(layout.FindInstanceLeaves(GetInstance(game.Int64), 16, 20))).IsEqualTo("state@16 value@24 count@32");
			await Assert.That(Describe(layout.FindInstanceLeaves(GetInstance(game.Unit), 24, 8))).IsEqualTo("value@24");
			await Assert.That(Describe(layout.FindInstanceLeaves(GetInstance(game.Point), 20, 12))).IsEqualTo("value.X@20 value.Y@24 count@28");
			await Assert.That(Describe(layout.FindStaticLeaves(GetInstance(game.Unit), 0, 12))).IsEqualTo("last@0 total@8");
			await Assert.That(Describe(layout.FindStaticLeaves(GetInstance(game.Byte), 4, 4))).IsEqualTo("total@4");
			await Assert.That(layout.FindInstanceLeaves(GetManaged(cache), 24, 4)).IsNull().Because("the size of T is not known");
		}

		ManagedType GetInstance(ManagedType argument)
		{
			return game.Model.GetManagedType(cache.MakeGenericInstanceType(false, [argument.Signature]));
		}
	}

	/// <summary>
	/// Clang puts the first field of a derived class into the padding of its base class, MSVC does not.
	/// </summary>
	[Test]
	[Arguments(true, 21)]
	[Arguments(false, 24)]
	public async Task ThePaddingOfABaseClassDependsOnTheCompiler(bool reusesPadding, int offset)
	{
		TypeDefinition first = game.Scripts.AddType(null, "First");
		first.AddField("number", Types.Int32);
		first.AddField("flag", Types.Byte);
		TypeDefinition second = game.Scripts.AddType(null, "Second`1", first);
		second.AddGenericParameter("T");
		second.AddField("value", new GenericParameterSignature(GenericParameterType.Type, 0));
		tables.Set(first, 16, 20);
		TypeLayout layout = new(game.Model, tables, reusesPadding);

		await Assert.That(Describe(layout.FindInstanceLeaves(game.Model.GetManagedType(second.MakeGenericInstanceType(false, [game.Byte.Signature])), offset, 1))).IsEqualTo($"value@{offset}");
	}

	[Test]
	public async Task OverlappingFieldsAreNotKnown()
	{
		TypeDefinition type = game.Scripts.AddType(null, "Broken");
		type.AddField("first", Types.Int64);
		type.AddField("second", Types.Int32);
		TypeDefinition explicitType = game.Scripts.AddType(null, "Explicit");
		explicitType.IsExplicitLayout = true;
		explicitType.AddField("first", Types.Int32);
		TypeDefinition holder = game.Scripts.AddType(null, "Holder");
		holder.AddField("overlay", game.FindType("Overlay").Signature);
		holder.AddField("after", Types.Int32);
		tables.Set(type, 16, 20).Set(explicitType, 16).Set(holder, 16, 20).Set(game.FindType("Overlay").Definition!, 0, 0).SetSize(game.FindType("Overlay").Definition!, 4);
		TypeLayout layout = Layout;

		using (Assert.Multiple())
		{
			await Assert.That(layout.FindInstanceLeaves(GetManaged(type), 16, 8)).IsNull();
			await Assert.That(layout.FindInstanceLeaves(GetManaged(explicitType), 16, 4)).IsNull();
			await Assert.That(layout.GetLeaves(game.FindType("Overlay"))).IsNull();
			await Assert.That(layout.GetSize(game.FindType("Overlay"))).IsEqualTo(4);
			await Assert.That(layout.FindInstanceLeaves(GetManaged(holder), 16, 4)).IsNull();
			await Assert.That(Describe(layout.FindInstanceLeaves(GetManaged(holder), 20, 4))).IsEqualTo("after@20");
		}
	}

	[Test]
	public async Task AStructureHasItsLeavesInOrder()
	{
		TypeDefinition line = game.Scripts.AddStructure("Line", Types.Byte, game.Point.Signature, game.Point.Signature, Types.Boolean);
		tables.Set(line, 0, 4, 12, 20).SetSize(line, 24).Set(game.Point.Definition!, 0, 4).SetSize(game.Point.Definition!, 8);
		TypeLayout layout = Layout;

		using (Assert.Multiple())
		{
			await Assert.That(Describe(layout.GetLeaves(GetManaged(line)))).IsEqualTo("f0@0 f1.X@4 f1.Y@8 f2.X@12 f2.Y@16 f3@20");
			await Assert.That(layout.GetSize(GetManaged(line))).IsEqualTo(24);
			await Assert.That(Describe(layout.GetLeaves(game.Int32))).IsEqualTo("@0");
			await Assert.That(layout.GetSize(game.Unit)).IsEqualTo(8);
			await Assert.That(layout.GetSize(game.FindType("Mode"))).IsEqualTo(1);
			await Assert.That(layout.GetSize(game.Model.GetManagedType(Types.Void))).IsNull();
			await Assert.That(layout.GetLeaves(game.Model.GetManagedType(Types.Void))).IsNull();
		}
	}

	[Test]
	[Arguments(12, true)]
	[Arguments(8, false)]
	[Arguments(16, false)]
	[Arguments(64, false)]
	public async Task AStructureWhoseSizeDoesNotFitItsFieldsIsNotKnown(int size, bool isKnown)
	{
		// A buffer of fixed size is a structure with one element and the size of all of them.
		TypeDefinition type = game.Scripts.AddStructure("Buffer", Types.Int32, Types.Int32, Types.Byte);
		tables.Set(type, 0, 4, 8).SetSize(type, size);
		TypeLayout layout = Layout;

		using (Assert.Multiple())
		{
			await Assert.That(layout.GetLeaves(GetManaged(type)) is not null).IsEqualTo(isKnown);
			await Assert.That(layout.GetSize(GetManaged(type))).IsEqualTo(size);
		}
	}

	[Test]
	public async Task AStructureWithoutFieldsOrInformation()
	{
		TypeDefinition empty = game.Scripts.AddStructure("Empty");
		TypeDefinition unknown = game.Scripts.AddStructure("Unknown", Types.Int32);
		TypeDefinition packed = game.Scripts.AddStructure("Packed", Types.Byte, Types.Int32);
		TypeDefinition generic = game.Scripts.AddStructure("Pair`1", Types.Int32);
		generic.AddGenericParameter("T");
		tables.SetSize(empty, 1).Set(unknown, 0).Set(packed, 0, 1).SetSize(packed, 5).Set(generic, 0).SetSize(generic, 4);
		TypeLayout layout = Layout;
		ManagedType instance = game.Model.GetManagedType(generic.MakeGenericInstanceType(true, [game.Int32.Signature]));

		using (Assert.Multiple())
		{
			await Assert.That(layout.GetLeaves(GetManaged(empty))?.Length).IsEqualTo(0);
			await Assert.That(layout.GetLeaves(GetManaged(unknown))).IsNull();
			await Assert.That(layout.GetSize(GetManaged(unknown))).IsNull();
			await Assert.That(layout.GetLeaves(GetManaged(packed))).IsNull().Because("a number is at an address that no compiler chooses");
			await Assert.That(layout.GetSize(instance)).IsEqualTo(4);
			await Assert.That(layout.GetLeaves(instance)?.Length).IsEqualTo(1);
		}
	}

	[Test]
	public async Task StaticFieldsHaveAStorageOfTheirOwn()
	{
		TypeDefinition type = game.Scripts.AddType(null, "Settings");
		type.AddField("Version", Types.Int32, FieldAttributes.Static | FieldAttributes.Literal);
		type.AddField("volume", Types.Single, FieldAttributes.Static);
		type.AddField("perThread", Types.Int32, FieldAttributes.Static);
		type.AddField("name", Types.String, FieldAttributes.Static);
		type.AddField("instance", Types.Int32);
		tables.Set(type, 0, 0, -1, 8, 16);
		TypeLayout layout = Layout;

		using (Assert.Multiple())
		{
			await Assert.That(Describe(layout.FindStaticLeaves(GetManaged(type), 0, 4))).IsEqualTo("volume@0").Because("a constant has no storage, although it has the offset 0");
			await Assert.That(Describe(layout.FindStaticLeaves(GetManaged(type), 8, 8))).IsEqualTo("name@8");
			await Assert.That(layout.FindStaticLeaves(GetManaged(type), 0, 8)).IsNull().Because("one field has no offset");
			await Assert.That(layout.FindStaticLeaves(GetManaged(type), 16, 4)).IsNull();
			await Assert.That(layout.FindInstanceLeaves(GetManaged(type), 16, 4) is [{ Path: [{ Name: "instance" }] }]).IsTrue();
		}
	}
}
