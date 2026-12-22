using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Makes operands of IL instructions out of members, and imports them into the module that uses them.
/// </summary>
internal static class MemberReferences
{
	/// <summary>
	/// The definition of a type, or a specification if it has generic arguments. Nothing is added to a module.
	/// </summary>
	public static ITypeDefOrRef GetOperand(ManagedType type)
	{
		return type.Definition is { } definition && type.GenericArguments.IsEmpty ? definition : type.Signature.ToTypeDefOrRef();
	}

	/// <summary>
	/// The definition of a field, or a reference to it if its type has generic arguments. Nothing is added to a module.
	/// </summary>
	public static IFieldDescriptor GetOperand(ManagedField field)
	{
		return field.Owner.GenericArguments.IsEmpty
			? field.Definition
			: new MemberReference(field.Owner.Signature.ToTypeDefOrRef(), field.Definition.Name, field.Definition.Signature);
	}

	/// <summary>
	/// The definition of a method, or a reference to it if it or its type has generic arguments. Nothing is added to a module.
	/// </summary>
	public static IMethodDescriptor GetOperand(ManagedMethod method)
	{
		IMethodDefOrRef operand = method.Owner.GenericArguments.IsEmpty
			? method.Definition
			: new MemberReference(method.Owner.Signature.ToTypeDefOrRef(), method.Definition.Name, method.Definition.Signature);
		return method.GenericArguments.IsEmpty
			? operand
			: operand.MakeGenericInstanceMethod(method.GenericArguments.Select(a => a.Signature).ToArray());
	}

	/// <summary>
	/// An operand as the module of an importer refers to it. Operands that are not metadata stay as they are.
	/// </summary>
	/// <remarks>
	/// The fields of the module itself stay definitions, as its types and methods do. The importer would make references out of them,
	/// which have a copy of the name, and an export still renames fields behind properties and events after the bodies are recovered.
	/// </remarks>
	public static object? Import(ReferenceImporter importer, object? operand)
	{
		return operand switch
		{
			FieldDefinition field when field.DeclaringModule == importer.TargetModule => field,
			ITypeDefOrRef type => importer.ImportType(type),
			IFieldDescriptor { Signature: not null } field and not MemberReference { IsMethod: true } => importer.ImportField(field),
			IMethodDescriptor method => importer.ImportMethod(method),
			_ => operand,
		};
	}
}
