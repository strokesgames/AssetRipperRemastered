using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace AssetRipper.Export.UnityProjects.Scripts.AssemblyDefinitions;

/// <summary>
/// Finds the assemblies that the arguments of custom attributes refer to, for example with <c>typeof</c>.
/// </summary>
/// <remarks>
/// Metadata stores such a type as a string with its assembly name. If nothing else uses that assembly, the written module does not
/// reference it, but the decompiled source still names the type and needs the assembly to compile.
/// </remarks>
public static class AttributeArgumentReferences
{
	/// <summary>
	/// The names of the other assemblies that the custom attributes of an assembly and its members refer to in their arguments.
	/// </summary>
	public static IReadOnlySet<string> Find(AssemblyDefinition assembly)
	{
		HashSet<string> names = new(StringComparer.Ordinal);
		AddAttributes(assembly, names);
		foreach (ModuleDefinition module in assembly.Modules)
		{
			AddAttributes(module, names);
			foreach (TypeDefinition type in module.GetAllTypes())
			{
				AddType(type, names);
			}
		}
		if (assembly.Name is not null)
		{
			names.Remove(assembly.Name);
		}
		return names;
	}

	private static void AddType(TypeDefinition type, HashSet<string> names)
	{
		AddAttributes(type, names);
		AddAttributes(type.GenericParameters, names);
		AddAttributes(type.Fields, names);
		AddAttributes(type.Properties, names);
		AddAttributes(type.Events, names);
		foreach (MethodDefinition method in type.Methods)
		{
			AddAttributes(method, names);
			AddAttributes(method.GenericParameters, names);
			AddAttributes(method.ParameterDefinitions, names);
		}
	}

	private static void AddAttributes(IEnumerable<IHasCustomAttribute> members, HashSet<string> names)
	{
		foreach (IHasCustomAttribute member in members)
		{
			AddAttributes(member, names);
		}
	}

	private static void AddAttributes(IHasCustomAttribute member, HashSet<string> names)
	{
		if (!member.HasCustomAttributes)
		{
			return;
		}
		foreach (CustomAttribute attribute in member.CustomAttributes)
		{
			if (attribute.Signature is null)
			{
				continue;
			}
			foreach (CustomAttributeArgument argument in attribute.Signature.FixedArguments)
			{
				AddArgument(argument, names);
			}
			foreach (CustomAttributeNamedArgument argument in attribute.Signature.NamedArguments)
			{
				AddArgument(argument.Argument, names);
			}
		}
	}

	private static void AddArgument(CustomAttributeArgument argument, HashSet<string> names)
	{
		// The argument type matters for an enum, whose element is only its number.
		AddSignature(argument.ArgumentType, names);
		foreach (object? element in argument.Elements)
		{
			AddElement(element, names);
		}
	}

	private static void AddElement(object? element, HashSet<string> names)
	{
		switch (element)
		{
			case TypeSignature type:
				AddSignature(type, names);
				break;
			case BoxedArgument boxed:
				AddSignature(boxed.Type, names);
				AddElement(boxed.Value, names);
				break;
			case IEnumerable<object?> array:
				foreach (object? item in array)
				{
					AddElement(item, names);
				}
				break;
		}
	}

	private static void AddSignature(TypeSignature signature, HashSet<string> names)
	{
		switch (signature)
		{
			case GenericInstanceTypeSignature generic:
				AddScope(generic.GenericType, names);
				foreach (TypeSignature argument in generic.TypeArguments)
				{
					AddSignature(argument, names);
				}
				break;
			case TypeSpecificationSignature specification:
				AddSignature(specification.BaseType, names);
				break;
			default:
				AddScope(signature, names);
				break;
		}
	}

	private static void AddScope(ITypeDescriptor type, HashSet<string> names)
	{
		string? name = type.Scope?.GetAssembly()?.Name;
		if (name is not null)
		{
			names.Add(name);
		}
	}
}
