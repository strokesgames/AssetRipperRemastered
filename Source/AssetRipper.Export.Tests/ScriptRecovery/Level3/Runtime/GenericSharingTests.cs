using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class GenericSharingTests
{
	private readonly SampleGame game = new();

	private ManagedType Pair(ManagedType argument)
	{
		TypeDefinition pair = game.Scripts.TopLevelTypes.Single(t => t.Name == "Pair`1");
		return game.Model.GetManagedType(pair.MakeGenericInstanceType(true, [argument.Signature]));
	}

	private void AddPair()
	{
		GenericParameterSignature parameter = new(GenericParameterType.Type, 0);
		game.Scripts.AddStructure("Pair`1", parameter, parameter).AddGenericParameter("T");
	}

	[Test]
	public async Task ReferencesShareTheInstanceOfObject()
	{
		AddPair();
		GenericSharing sharing = new(game.Model);
		ManagedType anyObject = game.Model.ObjectType;

		using (Assert.Multiple())
		{
			await Assert.That(sharing.GetSharedArguments([game.Unit, game.Int32, game.Model.GetArrayType(game.Int32)]).SequenceEqual([anyObject, game.Int32, anyObject])).IsTrue();
			await Assert.That(sharing.GetSharedArguments([Pair(game.Model.StringType)]).Single()).IsEqualTo(Pair(anyObject));
			await Assert.That(sharing.GetSharedArguments([Pair(Pair(game.Unit))]).Single()).IsEqualTo(Pair(Pair(anyObject)));
			await Assert.That(sharing.GetSharedArguments([game.Point]).Single()).IsEqualTo(game.Point);
		}
	}

	[Test]
	public async Task EnumsShareAnInstanceBySizeAndSign()
	{
		AddPair();
		ManagedType mode = game.FindType("Mode");
		ManagedType unshared = new GenericSharing(game.Model).GetSharedArguments([mode]).Single();
		game.GetCore().AddEnum("System", "SByteEnum", game.GetCore().CorLibTypeFactory.SByte);
		TypeDefinition byteEnum = game.GetCore().AddEnum("System", "ByteEnum", game.GetCore().CorLibTypeFactory.Byte);
		GenericSharing sharing = new(game.Model);
		ManagedType expected = game.Model.GetManagedType(byteEnum);

		using (Assert.Multiple())
		{
			await Assert.That(unshared).IsEqualTo(mode).Because("the game has no type that stands for them");
			await Assert.That(sharing.GetSharedArguments([mode]).Single()).IsEqualTo(expected);
			await Assert.That(sharing.GetSharedArguments([Pair(mode)]).Single()).IsEqualTo(Pair(expected));
			await Assert.That(sharing.GetSharedArguments([game.Byte]).Single()).IsEqualTo(game.Byte).Because("a number is no enum");
		}
	}

	[Test]
	public async Task ConstraintsDecideAboutTheInstanceForAllTypes()
	{
		TypeDefinition type = game.Scripts.AddType(null, "Many`7");
		type.AddGenericParameter("Free");
		type.AddGenericParameter("Class", GenericParameterAttributes.ReferenceTypeConstraint);
		type.AddGenericParameter("Struct", GenericParameterAttributes.NotNullableValueTypeConstraint);
		type.AddGenericParameter("Interface", 0, game.Scripts.AddInterface("IThing"));
		type.AddGenericParameter("Unit", 0, game.Unit.Definition!);
		type.AddGenericParameter("Enum", 0, game.Scripts.ImportCore("Enum"));
		type.AddGenericParameter("ValueType", 0, game.Scripts.ImportCore("ValueType"));

		bool isMissing = new GenericSharing(game.Model).GetFullySharedArguments(type.GenericParameters) is null;
		ManagedType anyType = game.Model.GetManagedType(game.GetCore().AddType("Unity.IL2CPP.Metadata", "__Il2CppFullySharedGenericType"));
		ManagedType anyStructure = game.Model.GetManagedType(game.GetCore().AddType("Unity.IL2CPP.Metadata", "__Il2CppFullySharedGenericStructType"));
		ManagedType anyObject = game.Model.ObjectType;

		using (Assert.Multiple())
		{
			await Assert.That(isMissing).IsTrue();
			await Assert.That(new GenericSharing(game.Model).GetFullySharedArguments(type.GenericParameters)!.Value
				.SequenceEqual([anyType, anyObject, anyStructure, anyType, anyObject, anyStructure, anyType])).IsTrue();
		}
	}

	/// <summary>
	/// The type for all types is in an assembly of its own. What stands for a generic parameter in shared code is found like a real type.
	/// </summary>
	[Test]
	public async Task WhatStandsForAParameterUsesTheSameCode()
	{
		ManagedType anyType = game.Model.GetManagedType(game.Scripts.AddType("Unity.IL2CPP.Metadata", "__Il2CppFullySharedGenericType"));
		ManagedType anyStructure = game.Model.GetManagedType(game.Scripts.AddType("Unity.IL2CPP.Metadata", "__Il2CppFullySharedGenericStructType"));
		TypeDefinition type = game.Scripts.AddType(null, "Pair`2");
		type.AddGenericParameter("Free");
		type.AddGenericParameter("Struct", GenericParameterAttributes.NotNullableValueTypeConstraint);
		GenericSharing sharing = new(game.Model, game.Scripts);

		using (Assert.Multiple())
		{
			await Assert.That(new GenericSharing(game.Model).GetFullySharedArguments(type.GenericParameters)).IsNull();
			await Assert.That(sharing.GetFullySharedArguments(type.GenericParameters)!.Value.SequenceEqual([anyType, anyStructure])).IsTrue();
			await Assert.That(sharing.GetSharedArguments([.. type.GenericParameters.Select(game.Model.GetUnknownType)]).SequenceEqual([anyType, anyStructure])).IsTrue();
			await Assert.That(sharing.GetSharedArguments([.. type.GenericParameters.Select(game.Model.GetSharedReference)]).All(t => t == game.Model.ObjectType)).IsTrue();
			await Assert.That(game.Model.GetSharedReference(type.GenericParameters[0])).IsSameReferenceAs(game.Model.GetSharedReference(type.GenericParameters[0]));
			await Assert.That(new TypeLayout(game.Model, new HandmadeFieldTables(), false).GetSize(game.Model.GetUnknownType(type.GenericParameters[0]))).IsNull();
		}
	}

	[Test]
	public async Task OnlyAnInstanceOfTheSpecialTypesIsForAllTypes()
	{
		ManagedType anyType = game.Model.GetManagedType(game.GetCore().AddType("Unity.IL2CPP.Metadata", "__Il2CppFullySharedGenericType"));
		game.GetCore().AddType("Unity.IL2CPP.Metadata", "__Il2CppFullySharedGenericStructType");
		GenericSharing sharing = new(game.Model);

		using (Assert.Multiple())
		{
			await Assert.That(sharing.IsForAllTypes(GetInstance(anyType))).IsTrue();
			await Assert.That(sharing.IsForAllTypes(GetInstance(game.Model.ObjectType))).IsFalse();
			await Assert.That(sharing.IsForAllTypes(game.FindMethod("Unit", "GetHealth"))).IsFalse();
		}

		ManagedMethod GetInstance(ManagedType argument)
		{
			MethodDefinition get = game.FindMethod("Box`1", "Get").Definition;
			return game.Model.GetManagedMethod(game.Model.GetManagedType(get.DeclaringType!.MakeGenericInstanceType(false, [argument.Signature])), get, []);
		}
	}
}
