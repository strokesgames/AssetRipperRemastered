using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Gives the property of an attribute its getter or setter back if the brackets of an attribute set it, as in <c>[Command(Name = "door")]</c>.
/// </summary>
/// <remarks>
/// Nothing in a game calls the getter of most of these properties, so Unity removes it from the build. C# only allows a property in the
/// brackets that can be read and written (CS0617).
/// </remarks>
/// <param name="getAssemblies">Gets the names of the assemblies that may be changed, because the exported project gets them.</param>
/// <param name="readEverything">
/// Reads every assembly of a Mono game too, without asking its files first. Project Repair compares code with assemblies that were read
/// this way, and some of its comparisons come out differently with assemblies that were not.
/// </param>
public sealed class AttributePropertyProcessor(Func<GameData, IReadOnlySet<string>> getAssemblies, bool readEverything = false) : IAssetProcessor
{
	public void Process(GameData gameData)
	{
		IAssemblyManager manager = gameData.AssemblyManager;
		RuntimeContext? context = manager.RuntimeContext;
		HashSet<PropertyDefinition> incomplete = new(ReferenceEqualityComparer.Instance);
		ProjectTypes types = ProjectTypes.Find(manager, getAssemblies(gameData));
		foreach (TypeDefinition type in types.All)
		{
			if (type.Properties.Any(IsIncomplete) && IsAttribute(type, context))
			{
				incomplete.UnionWith(type.Properties.Where(IsIncomplete));
			}
		}
		if (incomplete.Count == 0)
		{
			return;
		}

		HashSet<string> names = incomplete.Select(p => p.Name!.Value).ToHashSet(StringComparer.Ordinal);
		// Most attributes have a property without a setter, so nearly every game comes this far. The search below reads everything of
		// every assembly, which costs seconds and changes how the assemblies of a Mono game are written, so it only starts if the
		// files say that it can find something. Names that were changed after loading are not the ones in the files any more.
		if (!readEverything && manager.ScriptingBackend is ScriptingBackend.Mono && !MemberRenames.WereApplied(manager) && !AttributeNameSearch.MayBeSet(manager, names, GetTypeNames(types, incomplete, context)))
		{
			return;
		}

		HashSet<PropertyDefinition> used = new(ReferenceEqualityComparer.Instance);
		foreach (CustomAttribute attribute in NamedReferences.Find(manager, names).Attributes)
		{
			foreach (CustomAttributeNamedArgument argument in attribute.Signature!.NamedArguments)
			{
				if (AttributeMembers.Find(attribute, argument, context) is PropertyDefinition property && incomplete.Contains(property))
				{
					used.Add(property);
				}
			}
		}
		int count = 0;
		foreach (PropertyDefinition property in used)
		{
			if (TryComplete(property))
			{
				count++;
			}
		}
		if (count > 0)
		{
			manager.ClearStreamCache();
			Logger.Info(LogCategory.Processing, $"{count} properties of attributes got the accessor back that was removed from the game.");
		}
	}

	/// <summary>
	/// The names of the types that have one of the properties, their own or one of a base type.
	/// </summary>
	private static HashSet<string> GetTypeNames(ProjectTypes types, HashSet<PropertyDefinition> properties, RuntimeContext? context)
	{
		HashSet<TypeDefinition> owners = new(properties.Select(property => property.DeclaringType!), ReferenceEqualityComparer.Instance);
		HashSet<string> names = new(StringComparer.Ordinal);
		foreach (TypeDefinition type in types.All)
		{
			HashSet<TypeDefinition> visited = new(ReferenceEqualityComparer.Instance);
			for (TypeDefinition? current = type; current is not null && visited.Add(current);)
			{
				if (owners.Contains(current))
				{
					names.Add(type.Name?.Value ?? "");
					break;
				}
				current = current.BaseType is { } baseType && baseType.TryResolve(context, out TypeDefinition? definition) ? definition : null;
			}
		}
		return names;
	}

	private static bool IsIncomplete(PropertyDefinition property)
	{
		return property.Name is not null
			&& property.Signature is { ParameterTypes.Count: 0 }
			&& (property.GetMethod is null) != (property.SetMethod is null)
			// The missing accessor of an override is the one of the property that it overrides.
			&& (property.GetMethod ?? property.SetMethod) is { IsStatic: false, IsPublic: true } accessor
			&& (!accessor.IsVirtual || accessor.IsNewSlot);
	}

	private static bool IsAttribute(TypeDefinition type, RuntimeContext? context)
	{
		HashSet<TypeDefinition> visited = new(ReferenceEqualityComparer.Instance);
		for (TypeDefinition? current = type; current is not null && visited.Add(current);)
		{
			if (current.BaseType is { Namespace.Value: "System", Name.Value: "Attribute" })
			{
				return true;
			}
			current = current.BaseType is { } baseType && baseType.TryResolve(context, out TypeDefinition? definition) ? definition : null;
		}
		return false;
	}

	/// <returns>False if nobody knows what the missing accessor did.</returns>
	private static bool TryComplete(PropertyDefinition property)
	{
		TypeDefinition type = property.DeclaringType!;
		MethodDefinition present = (property.GetMethod ?? property.SetMethod)!;
		FieldDefinition? field = type.GenericParameters.Count > 0 ? null : FindField(property);
		bool isGetter = property.GetMethod is null;
		if (!isGetter && field is not { IsInitOnly: false })
		{
			// The value would get lost without a word.
			return false;
		}

		TypeSignature valueType = property.Signature!.ReturnType;
		MethodDefinition accessor = isGetter
			? new($"get_{property.Name}", present.Attributes, MethodSignature.CreateInstance(valueType))
			: new($"set_{property.Name}", present.Attributes, MethodSignature.CreateInstance(type.DeclaringModule!.CorLibTypeFactory.Void, [valueType]));
		accessor.ImplAttributes = present.ImplAttributes;
		if (!isGetter)
		{
			accessor.ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));
		}
		foreach (CustomAttribute attribute in present.CustomAttributes.Where(a => a.IsCompilerGeneratedAttribute()))
		{
			accessor.CustomAttributes.Add(new CustomAttribute(attribute.Constructor, attribute.Signature));
		}
		type.Methods.Add(accessor);
		accessor.CilMethodBody = CreateBody(field, isGetter);
		property.SetSemanticMethods(isGetter ? accessor : present, isGetter ? present : accessor);
		return true;
	}

	/// <summary>
	/// The getter returns the field and the setter stores into it. Without the field, the getter throws, because every value would be a guess.
	/// </summary>
	private static CilMethodBody CreateBody(FieldDefinition? field, bool isGetter)
	{
		CilMethodBody body = new();
		if (field is null)
		{
			body.Instructions.Add(CilOpCodes.Ldnull);
			body.Instructions.Add(CilOpCodes.Throw);
			return body;
		}
		body.Instructions.Add(CilOpCodes.Ldarg_0);
		if (isGetter)
		{
			body.Instructions.Add(CilOpCodes.Ldfld, field);
		}
		else
		{
			body.Instructions.Add(CilOpCodes.Ldarg_1);
			body.Instructions.Add(CilOpCodes.Stfld, field);
		}
		body.Instructions.Add(CilOpCodes.Ret);
		return body;
	}

	/// <summary>
	/// Finds the field of the property: the one that its accessor reads or writes and does nothing else, or the one that the compiler made.
	/// </summary>
	private static FieldDefinition? FindField(PropertyDefinition property)
	{
		FieldDefinition? field = GetOnlyField(property.GetMethod, CilCode.Ldfld, 1)
			?? GetOnlyField(property.SetMethod, CilCode.Stfld, 2)
			?? property.DeclaringType!.Fields.FirstOrDefault(f => f.Name == $"<{property.Name}>k__BackingField" || f.Name == $"{property.Name}__BackingField");
		return field is { IsStatic: false } && SignatureComparer.Default.Equals(field.Signature?.FieldType, property.Signature!.ReturnType) ? field : null;
	}

	/// <param name="accessor">The accessor, or null.</param>
	/// <param name="code">What it does with the field.</param>
	/// <param name="arguments">How many arguments it loads before.</param>
	private static FieldDefinition? GetOnlyField(MethodDefinition? accessor, CilCode code, int arguments)
	{
		return accessor?.CilMethodBody?.Instructions is { } instructions
			&& instructions.Count == arguments + 2
			&& instructions.Take(arguments).Select((instruction, i) => instruction.IsLdarg() && instruction.GetParameter(accessor.Parameters).MethodSignatureIndex == i).All(isArgument => isArgument)
			&& instructions[arguments].OpCode.Code == code
			&& instructions[arguments + 1].OpCode.Code == CilCode.Ret
			? instructions[arguments].Operand as FieldDefinition
			: null;
	}
}
