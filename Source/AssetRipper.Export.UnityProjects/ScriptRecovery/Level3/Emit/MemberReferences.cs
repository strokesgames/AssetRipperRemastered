using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Makes operands of IL instructions out of members, and imports them into the module that uses them.
/// </summary>
internal static class MemberReferences
{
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
	public static object? Import(ReferenceImporter importer, object? operand)
	{
		return operand switch
		{
			ITypeDefOrRef type => importer.ImportType(type),
			IFieldDescriptor { Signature: not null } field and not MemberReference { IsMethod: true } => importer.ImportField(field),
			IMethodDescriptor method => importer.ImportMethod(method),
			_ => operand,
		};
	}
}
