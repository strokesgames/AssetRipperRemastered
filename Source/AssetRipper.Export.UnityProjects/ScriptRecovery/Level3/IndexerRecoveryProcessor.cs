using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Processing;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;

/// <summary>
/// Gives types with an indexer their <c>DefaultMemberAttribute</c> back in IL2CPP games. Without it, the decompiler writes
/// <c>list.get_Item(0)</c> instead of <c>list[0]</c>, which does not compile.
/// </summary>
/// <remarks>
/// Before metadata version 29, only the types of the attributes can be read, not their arguments, so an attribute that names a member is
/// missing. The name does not have to be guessed: a property with parameters is an indexer in C#, and the compiler puts the name of the
/// property into the attribute.
/// </remarks>
public sealed class IndexerRecoveryProcessor : IAssetProcessor
{
	private const string AttributeNamespace = "System.Reflection";
	private const string AttributeName = "DefaultMemberAttribute";

	public void Process(GameData gameData) => Process(gameData.AssemblyManager);

	private static void Process(IAssemblyManager manager)
	{
		if (manager.ScriptingBackend is not ScriptingBackend.IL2Cpp || FindConstructor(manager.Mscorlib?.ManifestModule) is not { } constructor)
		{
			return;
		}
		manager.ClearStreamCache();
		foreach (ModuleDefinition module in manager.GetAssemblies().SelectMany(a => a.Modules))
		{
			foreach (TypeDefinition type in module.GetAllTypes())
			{
				foreach (PropertyDefinition property in type.Properties)
				{
					RepairType(property);
				}
				if (FindIndexer(type) is { } name && !HasDefaultMember(type))
				{
					AddDefaultMember(module, type, constructor, name);
				}
			}
		}
	}

	/// <summary>
	/// Corrects the type of an indexer without a getter.
	/// </summary>
	/// <remarks>
	/// The metadata only has the types of the accessors. Cpp2IL takes the first parameter of the setter for the value, which is the index
	/// here. The value is the last one.
	/// </remarks>
	private static void RepairType(PropertyDefinition property)
	{
		if (property is { GetMethod: null, SetMethod: { IsStatic: false, Signature: { ParameterTypes.Count: > 1 } setter } })
		{
			property.Signature = PropertySignature.CreateInstance(setter.ParameterTypes[^1], [.. setter.ParameterTypes.SkipLast(1)]);
		}
	}

	private static MethodDefinition? FindConstructor(ModuleDefinition? mscorlib)
	{
		return mscorlib?.TopLevelTypes
			.FirstOrDefault(t => t.Namespace == AttributeNamespace && t.Name == AttributeName)?.Methods
			.FirstOrDefault(m => m.IsConstructor && !m.IsStatic && m.Signature is { ParameterTypes: [CorLibTypeSignature { ElementType: ElementType.String }] });
	}

	/// <summary>
	/// The name of the indexers of a type, or null if it has none. All of them have the same name in C#.
	/// </summary>
	/// <remarks>
	/// An indexer that implements an interface explicitly does not count, because the attribute never names it.
	/// </remarks>
	private static string? FindIndexer(TypeDefinition type)
	{
		string[] names = [.. type.Properties
			.Where(p => p.Signature is { ParameterTypes.Count: > 0 })
			.Select(p => p.Name?.Value ?? "")
			.Where(n => n.Length > 0 && !n.Contains('.'))
			.Distinct(StringComparer.Ordinal)];
		return names is [string name] ? name : null;
	}

	/// <summary>
	/// Whether the attribute is there and names a member.
	/// </summary>
	private static bool HasDefaultMember(TypeDefinition type)
	{
		return type.CustomAttributes.Any(a => IsDefaultMember(a) && a.Signature is { FixedArguments: [{ Element: not null }] });
	}

	private static void AddDefaultMember(ModuleDefinition module, TypeDefinition type, MethodDefinition constructor, string name)
	{
		for (int i = type.CustomAttributes.Count - 1; i >= 0; i--)
		{
			if (IsDefaultMember(type.CustomAttributes[i]))
			{
				type.CustomAttributes.RemoveAt(i);
			}
		}
		CustomAttributeSignature signature = new(new CustomAttributeArgument(module.CorLibTypeFactory.String, name));
		type.CustomAttributes.Add(new CustomAttribute((ICustomAttributeType)module.DefaultImporter.ImportMethod(constructor), signature));
	}

	private static bool IsDefaultMember(CustomAttribute attribute)
	{
		return attribute.Constructor?.DeclaringType is { Namespace.Value: AttributeNamespace, Name.Value: AttributeName };
	}
}
