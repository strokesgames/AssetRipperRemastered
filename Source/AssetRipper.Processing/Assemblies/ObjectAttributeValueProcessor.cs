using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Corrects the values of attributes that are declared as <see langword="object"/> in an IL2CPP game.
/// </summary>
/// <remarks>
/// Such a value has its own type in front of it. For a field or a property, such as in <c>[InputControl(minValue = -1f)]</c>, Cpp2IL says that
/// the member has the type of the value, and nobody can read the attribute after that: Unity's updater for old libraries gives up on all
/// libraries of the project, and looking for the attribute throws. For a <c>typeof</c> in a constructor, it leaves out the type.
/// </remarks>
public sealed class ObjectAttributeValueProcessor : IAssetProcessor
{
	public void Process(GameData gameData) => Process(gameData.AssemblyManager);

	private static void Process(IAssemblyManager manager)
	{
		if (manager.ScriptingBackend != ScriptingBackend.IL2Cpp)
		{
			return;
		}

		bool changed = false;
		foreach (CustomAttribute attribute in manager.GetAllModules().SelectMany(GetAttributes))
		{
			if (attribute.Signature is { } signature)
			{
				changed |= CorrectNamedArguments(signature);
				changed |= CorrectFixedArguments(signature, attribute.Constructor?.Signature?.ParameterTypes);
			}
		}
		if (changed)
		{
			manager.ClearStreamCache();
		}
	}

	private static bool CorrectNamedArguments(CustomAttributeSignature signature)
	{
		bool changed = false;
		foreach (CustomAttributeNamedArgument argument in signature.NamedArguments)
		{
			if (IsObject(argument.Argument.ArgumentType) && !IsObject(argument.ArgumentType))
			{
				argument.ArgumentType = argument.Argument.ArgumentType;
				changed = true;
			}
		}
		return changed;
	}

	private static bool CorrectFixedArguments(CustomAttributeSignature signature, IList<TypeSignature>? parameters)
	{
		bool changed = false;
		for (int i = 0; i < signature.FixedArguments.Count && i < parameters?.Count; i++)
		{
			CustomAttributeArgument argument = signature.FixedArguments[i];
			if (IsObject(parameters[i]) && argument.ArgumentType is { Namespace: "System", Name: "Type" } type)
			{
				signature.FixedArguments[i] = new CustomAttributeArgument(parameters[i], new BoxedArgument(type, argument.Element));
				changed = true;
			}
		}
		return changed;
	}

	private static bool IsObject(TypeSignature type)
	{
		return type is CorLibTypeSignature { ElementType: ElementType.Object };
	}

	private static IEnumerable<CustomAttribute> GetAttributes(ModuleDefinition module)
	{
		List<IHasCustomAttribute> members = [module, .. module.GetAllTypes().SelectMany(GetMembers)];
		if (module.Assembly is { } assembly)
		{
			members.Add(assembly);
		}
		return members.SelectMany(member => member.CustomAttributes);
	}

	private static IEnumerable<IHasCustomAttribute> GetMembers(TypeDefinition type)
	{
		return [type, .. type.Fields, .. type.Properties, .. type.Events, .. type.Methods, .. type.Methods.SelectMany(method => method.ParameterDefinitions)];
	}
}
