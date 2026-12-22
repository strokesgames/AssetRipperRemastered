using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using GenericParameter = AsmResolver.DotNet.GenericParameter;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Adds types to a <see cref="SampleGame"/> that only a few tests need.
/// </summary>
internal static class SampleTypes
{
	/// <summary>
	/// The module of the core library.
	/// </summary>
	public static ModuleDefinition GetCore(this SampleGame game)
	{
		return game.Model.ObjectType.Definition!.DeclaringModule!;
	}

	/// <summary>
	/// A type of the core library.
	/// </summary>
	public static TypeReference ImportCore(this ModuleDefinition module, string name)
	{
		return new TypeReference(module, module.CorLibTypeFactory.CorLibScope, "System", name);
	}

	/// <summary>
	/// Adds a type. Without a base type it is a class derived from object.
	/// </summary>
	public static TypeDefinition AddType(this ModuleDefinition module, string? @namespace, string name, ITypeDefOrRef? baseType = null)
	{
		TypeDefinition type = new(@namespace, name, TypeAttributes.Public, baseType ?? module.ImportCore("Object"));
		module.TopLevelTypes.Add(type);
		return type;
	}

	/// <summary>
	/// Adds an interface.
	/// </summary>
	public static TypeDefinition AddInterface(this ModuleDefinition module, string name)
	{
		TypeDefinition type = new(null, name, TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
		module.TopLevelTypes.Add(type);
		return type;
	}

	/// <summary>
	/// Adds a structure with fields named after their position: <c>f0</c>, <c>f1</c> and so on.
	/// </summary>
	public static TypeDefinition AddStructure(this ModuleDefinition module, string name, params TypeSignature[] fields)
	{
		TypeDefinition type = module.AddType(null, name, module.ImportCore("ValueType"));
		for (int i = 0; i < fields.Length; i++)
		{
			type.AddField($"f{i}", fields[i]);
		}
		return type;
	}

	/// <summary>
	/// Adds an enum over a type.
	/// </summary>
	public static TypeDefinition AddEnum(this ModuleDefinition module, string? @namespace, string name, TypeSignature underlying)
	{
		TypeDefinition type = module.AddType(@namespace, name, module.ImportCore("Enum"));
		type.AddField("value__", underlying);
		return type;
	}

	/// <summary>
	/// Adds a field.
	/// </summary>
	public static FieldDefinition AddField(this TypeDefinition type, string name, TypeSignature fieldType, FieldAttributes attributes = 0)
	{
		FieldDefinition field = new(name, FieldAttributes.Public | attributes, new FieldSignature(fieldType));
		type.Fields.Add(field);
		return field;
	}

	/// <summary>
	/// Adds an instance method.
	/// </summary>
	public static MethodDefinition AddMethod(this TypeDefinition type, string name, MethodAttributes attributes, TypeSignature returnType, params TypeSignature[] parameters)
	{
		MethodSignature signature = (attributes & MethodAttributes.Static) != 0
			? MethodSignature.CreateStatic(returnType, parameters)
			: MethodSignature.CreateInstance(returnType, parameters);
		MethodDefinition method = new(name, MethodAttributes.Public | MethodAttributes.HideBySig | attributes, signature);
		type.Methods.Add(method);
		return method;
	}

	/// <summary>
	/// Adds a generic parameter with constraints.
	/// </summary>
	public static void AddGenericParameter(this TypeDefinition type, string name, GenericParameterAttributes attributes = 0, params ITypeDefOrRef[] constraints)
	{
		GenericParameter parameter = new(name, attributes);
		foreach (ITypeDefOrRef constraint in constraints)
		{
			parameter.Constraints.Add(new GenericParameterConstraint(constraint));
		}
		type.GenericParameters.Add(parameter);
	}
}
