using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Marks <c>in</c> parameters and <c>ref readonly</c> results in the signatures of an IL2CPP game again.
/// </summary>
/// <remarks>
/// The C# compiler puts <c>modreq(InAttribute)</c> into the signature of a virtual method with an <c>in</c> parameter, which includes every
/// method of an interface or a delegate, and into the signature of everything that returns <c>ref readonly</c>. IL2CPP drops it and only keeps
/// the attribute. The compiler refuses such a library: CS0570 for a call, CS0535 for a class that implements the interface.
/// It also has no place for the attribute of a result, so the accessor of a property gets it from the property.
/// </remarks>
public sealed class InModifierProcessor : IAssetProcessor
{
	private const string CompilerServices = "System.Runtime.CompilerServices";
	private const string IsReadOnlyAttribute = "IsReadOnlyAttribute";

	/// <summary>
	/// Every signature that has to change, once, because references can share the signature of the method.
	/// </summary>
	private readonly Dictionary<MethodSignature, Change> changes = new(ReferenceEqualityComparer.Instance);

	/// <param name="Positions">The parameters that are read only.</param>
	/// <param name="Result">Whether the result is read only.</param>
	/// <param name="Module">The module that has the signature.</param>
	private readonly record struct Change(IReadOnlyList<int> Positions, bool Result, ModuleDefinition Module);

	public void Process(GameData gameData) => Process(gameData.AssemblyManager);

	private void Process(IAssemblyManager manager)
	{
		if (manager.ScriptingBackend != ScriptingBackend.IL2Cpp)
		{
			return;
		}

		// The engine is included. The project does not get its assemblies, but the code of the game refers to its methods.
		// The core library is not, because it would need a definition of the modifier instead of a reference.
		ModuleDefinition? coreLibrary = manager.Mscorlib?.ManifestModule;
		List<ModuleDefinition> modules = [.. manager.GetAllModules().Where(module => module != coreLibrary)];

		changes.Clear();
		Dictionary<MethodDefinition, Change> methods = FindMethods(modules);
		if (methods.Count == 0)
		{
			return;
		}
		// References find their method by its signature, so all of them have to be followed before the first one changes.
		AddReferences(modules, methods, manager.RuntimeContext);

		foreach ((MethodSignature signature, Change change) in changes)
		{
			Apply(signature, change);
		}
		foreach (PropertyDefinition property in methods.Keys.Select(method => method.DeclaringType!).Distinct().SelectMany(type => type.Properties))
		{
			CopyFromAccessors(property);
		}
		changes.Clear();
		manager.ClearStreamCache();
	}

	private Dictionary<MethodDefinition, Change> FindMethods(IEnumerable<ModuleDefinition> modules)
	{
		Dictionary<MethodDefinition, Change> methods = new(ReferenceEqualityComparer.Instance);
		foreach (ModuleDefinition module in modules)
		{
			foreach (MethodDefinition method in module.GetAllTypes().SelectMany(type => type.Methods))
			{
				if (method.Signature is null)
				{
					continue;
				}
				IReadOnlyList<int> positions = method.IsVirtual ? FindReadOnlyParameters(method) : [];
				bool result = method.Signature.ReturnType is ByReferenceTypeSignature && HasReadOnlyResult(method);
				if (positions.Count > 0 || result)
				{
					if (result)
					{
						MarkResult(method);
					}
					Change change = new(positions, result, module);
					methods.Add(method, change);
					changes.TryAdd(method.Signature, change);
				}
			}
		}
		return methods;
	}

	private static IReadOnlyList<int> FindReadOnlyParameters(MethodDefinition method)
	{
		IList<TypeSignature> types = method.Signature!.ParameterTypes;
		List<int> positions = [];
		foreach (ParameterDefinition parameter in method.ParameterDefinitions)
		{
			int position = parameter.Sequence - 1;
			if (position >= 0 && position < types.Count && types[position] is ByReferenceTypeSignature && IsReadOnly(parameter))
			{
				positions.Add(position);
			}
		}
		return positions;
	}

	/// <summary>
	/// The attribute is on the result, and for an accessor also on the property.
	/// </summary>
	private static bool HasReadOnlyResult(MethodDefinition method)
	{
		return method.ParameterDefinitions.Any(parameter => parameter.Sequence == 0 && IsReadOnly(parameter))
			|| (method.IsGetMethod && method.DeclaringType!.Properties.Any(property => property.GetMethod == method && IsReadOnly(property)));
	}

	/// <summary>
	/// The compiler only understands the modifier if the result itself has the attribute.
	/// </summary>
	private static void MarkResult(MethodDefinition method)
	{
		ParameterDefinition? result = method.ParameterDefinitions.FirstOrDefault(parameter => parameter.Sequence == 0);
		if (result is not null && IsReadOnly(result)
			|| method.DeclaringType!.Properties.FirstOrDefault(property => property.GetMethod == method && IsReadOnly(property)) is not { } owner)
		{
			return;
		}
		if (result is null)
		{
			result = new ParameterDefinition(0, null, default);
			method.ParameterDefinitions.Insert(0, result);
		}
		ICustomAttributeType? constructor = owner.CustomAttributes.First(attribute => attribute.Constructor?.DeclaringType is { Namespace.Value: CompilerServices, Name.Value: IsReadOnlyAttribute }).Constructor;
		result.CustomAttributes.Add(new CustomAttribute(constructor, new CustomAttributeSignature()));
	}

	private static bool IsReadOnly(IHasCustomAttribute member)
	{
		return member.HasCustomAttribute(CompilerServices, IsReadOnlyAttribute);
	}

	private void AddReferences(IEnumerable<ModuleDefinition> modules, Dictionary<MethodDefinition, Change> methods, RuntimeContext? context)
	{
		HashSet<string?> names = methods.Keys.Select(method => method.Name?.Value).ToHashSet(StringComparer.Ordinal);
		foreach (ModuleDefinition module in modules)
		{
			foreach (MemberReference reference in FindReferences(module))
			{
				if (names.Contains(reference.Name?.Value)
					&& reference.Signature is MethodSignature signature
					&& !changes.ContainsKey(signature)
					&& reference.TryResolve(context, out IMemberDefinition? definition)
					&& definition is MethodDefinition method
					&& methods.TryGetValue(method, out Change change))
				{
					changes.Add(signature, change with { Module = module });
				}
			}
		}
	}

	private static IEnumerable<MemberReference> FindReferences(ModuleDefinition module)
	{
		foreach (TypeDefinition type in module.GetAllTypes())
		{
			foreach (MethodImplementation implementation in type.MethodImplementations)
			{
				if (implementation.Declaration is MemberReference declaration)
				{
					yield return declaration;
				}
			}
			foreach (CilInstruction instruction in type.Methods.Where(method => method.CilMethodBody is not null).SelectMany(method => method.CilMethodBody!.Instructions))
			{
				object? operand = instruction.Operand is MethodSpecification specification ? specification.Method : instruction.Operand;
				if (operand is MemberReference reference)
				{
					yield return reference;
				}
			}
		}
	}

	private static void Apply(MethodSignature signature, Change change)
	{
		foreach (int position in change.Positions)
		{
			signature.ParameterTypes[position] = AddModifier(signature.ParameterTypes[position], change.Module);
		}
		if (change.Result)
		{
			signature.ReturnType = AddModifier(signature.ReturnType, change.Module);
		}
	}

	private static TypeSignature AddModifier(TypeSignature type, ModuleDefinition module)
	{
		TypeReference modifier = new(module, module.CorLibTypeFactory.CorLibScope, "System.Runtime.InteropServices", "InAttribute");
		return new CustomModifierTypeSignature(modifier, true, type);
	}

	/// <summary>
	/// The compiler ignores a property whose signature is not the one of its accessors.
	/// </summary>
	private static void CopyFromAccessors(PropertyDefinition property)
	{
		if (property.Signature is not { } signature || (property.GetMethod ?? property.SetMethod)?.Signature is not { } accessor)
		{
			return;
		}
		if (signature.ReturnType is ByReferenceTypeSignature && property.GetMethod?.Signature?.ReturnType is CustomModifierTypeSignature result)
		{
			signature.ReturnType = result;
		}
		for (int i = 0; i < signature.ParameterTypes.Count && i < accessor.ParameterTypes.Count; i++)
		{
			if (signature.ParameterTypes[i] is ByReferenceTypeSignature && accessor.ParameterTypes[i] is CustomModifierTypeSignature parameter)
			{
				signature.ParameterTypes[i] = parameter;
			}
		}
	}
}
