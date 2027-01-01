using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Finds everything in the loaded assemblies that refers to a type or a member by one of some names.
/// </summary>
/// <remarks>
/// A module that was read from a file has tables of its references. A module that Cpp2IL built in memory has none, and an attribute
/// stores a type as text in both, so all declarations, method bodies and attributes are searched.
/// </remarks>
internal sealed class NamedReferences
{
	private readonly IReadOnlySet<string> names;
	private readonly HashSet<object> found = new(ReferenceEqualityComparer.Instance);

	private NamedReferences(IReadOnlySet<string> names)
	{
		this.names = names;
	}

	/// <summary>
	/// The references to types with one of the names.
	/// </summary>
	public List<TypeReference> Types { get; } = [];

	/// <summary>
	/// The types with one of the names that an assembly forwards to another one.
	/// </summary>
	public List<ExportedType> ForwardedTypes { get; } = [];

	/// <summary>
	/// The references to methods and fields with one of the names.
	/// </summary>
	public List<MemberReference> Members { get; } = [];

	/// <summary>
	/// The attributes that set a property or a field with one of the names in their brackets.
	/// </summary>
	public List<CustomAttribute> Attributes { get; } = [];

	/// <param name="manager">The loaded assemblies.</param>
	/// <param name="names">The names, without namespaces.</param>
	public static NamedReferences Find(IAssemblyManager manager, IReadOnlySet<string> names)
	{
		NamedReferences references = new(names);
		if (names.Count > 0)
		{
			manager.ForEachAssembly(references.AddAttributes);
			manager.ForEachModule(references.AddModule);
			manager.ForEachType(references.AddType);
			manager.ForEachMethod(references.AddMethod);
		}
		return references;
	}

	private void AddModule(ModuleDefinition module)
	{
		AddAttributes(module);
		foreach (TypeReference reference in module.GetImportedTypeReferences())
		{
			AddType(reference);
		}
		foreach (MemberReference reference in module.GetImportedMemberReferences())
		{
			AddMember(reference);
		}
		foreach (ExportedType exportedType in module.ExportedTypes)
		{
			AddAttributes(exportedType);
			if (IsNamed(exportedType.Name) && found.Add(exportedType))
			{
				ForwardedTypes.Add(exportedType);
			}
		}
	}

	private void AddType(TypeDefinition type)
	{
		AddAttributes(type);
		AddType(type.BaseType);
		AddGenericParameters(type);
		foreach (InterfaceImplementation implementation in type.Interfaces)
		{
			AddAttributes(implementation);
			AddType(implementation.Interface);
		}
		foreach (MethodImplementation implementation in type.MethodImplementations)
		{
			AddOperand(implementation.Declaration);
			AddOperand(implementation.Body);
		}
		foreach (FieldDefinition field in type.Fields)
		{
			AddAttributes(field);
			AddSignature(field.Signature);
		}
		foreach (PropertyDefinition property in type.Properties)
		{
			AddAttributes(property);
			AddSignature(property.Signature);
		}
		foreach (EventDefinition @event in type.Events)
		{
			AddAttributes(@event);
			AddType(@event.EventType);
		}
	}

	private void AddMethod(MethodDefinition method)
	{
		AddAttributes(method);
		AddGenericParameters(method);
		AddSignature(method.Signature);
		foreach (ParameterDefinition parameter in method.ParameterDefinitions)
		{
			AddAttributes(parameter);
		}
		if (method.CilMethodBody is not { } body)
		{
			return;
		}
		foreach (CilLocalVariable variable in body.LocalVariables)
		{
			AddType(variable.VariableType);
		}
		foreach (CilExceptionHandler handler in body.ExceptionHandlers)
		{
			AddType(handler.ExceptionType);
		}
		foreach (CilInstruction instruction in body.Instructions)
		{
			AddOperand(instruction.Operand);
		}
	}

	private void AddGenericParameters(IHasGenericParameters owner)
	{
		foreach (GenericParameter parameter in owner.GenericParameters)
		{
			AddAttributes(parameter);
			foreach (GenericParameterConstraint constraint in parameter.Constraints)
			{
				AddAttributes(constraint);
				AddType(constraint.Constraint);
			}
		}
	}

	private void AddOperand(object? operand)
	{
		switch (operand)
		{
			case ITypeDefOrRef type:
				AddType(type);
				break;
			case MemberReference member:
				AddMember(member);
				break;
			case MethodSpecification method:
				AddOperand(method.Method);
				AddSignature(method.Signature);
				break;
			case StandAloneSignature signature:
				AddSignature(signature.Signature);
				break;
		}
	}

	private void AddMember(MemberReference member)
	{
		if (member.Parent is ITypeDefOrRef parent)
		{
			AddType(parent);
		}
		AddSignature(member.Signature);
		if (IsNamed(member.Name) && found.Add(member))
		{
			Members.Add(member);
		}
	}

	private void AddSignature(BlobSignature? signature)
	{
		switch (signature)
		{
			case FieldSignature field:
				AddType(field.FieldType);
				break;
			case MethodSignature method:
				AddType(method.ReturnType);
				AddTypes(method.ParameterTypes);
				AddTypes(method.SentinelParameterTypes);
				break;
			case MethodSignatureBase property:
				AddType(property.ReturnType);
				AddTypes(property.ParameterTypes);
				break;
			case GenericInstanceMethodSignature method:
				AddTypes(method.TypeArguments);
				break;
			case LocalVariablesSignature locals:
				AddTypes(locals.VariableTypes);
				break;
			case TypeSignature type:
				AddType(type);
				break;
		}
	}

	private void AddTypes(IEnumerable<TypeSignature> types)
	{
		foreach (TypeSignature type in types)
		{
			AddType(type);
		}
	}

	private void AddType(TypeSignature? type)
	{
		switch (type)
		{
			case GenericInstanceTypeSignature generic:
				AddType(generic.GenericType);
				AddTypes(generic.TypeArguments);
				break;
			case CustomModifierTypeSignature modifier:
				AddType(modifier.ModifierType);
				AddType(modifier.BaseType);
				break;
			case TypeSpecificationSignature specification:
				AddType(specification.BaseType);
				break;
			case FunctionPointerTypeSignature pointer:
				AddSignature(pointer.Signature);
				break;
			case TypeDefOrRefSignature reference:
				AddType(reference.Type);
				break;
		}
	}

	private void AddType(ITypeDefOrRef? type)
	{
		switch (type)
		{
			case TypeSpecification specification:
				AddType(specification.Signature);
				break;
			case TypeReference reference:
				// The type around a nested one is a reference of its own.
				AddType(reference.Scope as TypeReference);
				if (IsNamed(reference.Name) && found.Add(reference))
				{
					Types.Add(reference);
				}
				break;
		}
	}

	private void AddAttributes(IHasCustomAttribute owner)
	{
		if (!owner.HasCustomAttributes)
		{
			return;
		}
		foreach (CustomAttribute attribute in owner.CustomAttributes)
		{
			AddOperand(attribute.Constructor);
			if (AttributeMembers.TryRead(attribute) is not { } signature)
			{
				continue;
			}
			foreach (CustomAttributeArgument argument in signature.FixedArguments)
			{
				AddArgument(argument);
			}
			foreach (CustomAttributeNamedArgument argument in signature.NamedArguments)
			{
				AddType(argument.ArgumentType);
				AddArgument(argument.Argument);
				if (IsNamed(argument.MemberName) && found.Add(attribute))
				{
					Attributes.Add(attribute);
				}
			}
		}
	}

	private void AddArgument(CustomAttributeArgument argument)
	{
		AddType(argument.ArgumentType);
		foreach (object? element in argument.Elements)
		{
			AddElement(element);
		}
	}

	private void AddElement(object? element)
	{
		switch (element)
		{
			case TypeSignature type:
				AddType(type);
				break;
			case BoxedArgument boxed:
				AddType(boxed.Type);
				AddElement(boxed.Value);
				break;
			case IEnumerable<object?> array:
				foreach (object? item in array)
				{
					AddElement(item);
				}
				break;
		}
	}

	private bool IsNamed(AsmResolver.Utf8String? name)
	{
		return name is not null && names.Contains(name.Value);
	}
}
