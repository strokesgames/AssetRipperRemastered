using AsmResolver.DotNet;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Gives the class library of an IL2CPP game the keys of the class library that the editor compiles with.
/// </summary>
/// <remarks>
/// Unity builds IL2CPP players with a class library of its own. Some of its assemblies, such as System and System.Core, are signed with other
/// keys than the ones of the same name that the editor and the compiler use. To them these are other assemblies, so scripts that use a library
/// of the game fail with CS0012 as soon as a type like <c>Queue&lt;T&gt;</c> is in its signatures. System.Net and System.ServiceModel.Web have
/// another key in the editor and are left alone: the first only forwards types, which IL2CPP does not keep, and the second needs
/// System.ServiceModel, which no game was seen to have.
/// </remarks>
public sealed class ClassLibraryKeyProcessor : IAssetProcessor
{
	/// <summary>
	/// The key of ECMA, which all of <see cref="Libraries"/> have in the editor.
	/// </summary>
	private static readonly byte[] EcmaPublicKey = [0, 0, 0, 0, 0, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0];

	/// <summary>
	/// b77a5c561934e089, the short form of <see cref="EcmaPublicKey"/>.
	/// </summary>
	private static readonly byte[] EcmaPublicKeyToken = [0xB7, 0x7A, 0x5C, 0x56, 0x19, 0x34, 0xE0, 0x89];

	/// <summary>
	/// Found by comparing the class libraries of the editors from 2018.4 to 6000.5.
	/// </summary>
	private static readonly HashSet<string> Libraries = new(StringComparer.Ordinal)
	{
		"System",
		"System.Core",
		"System.Runtime.Serialization",
		"System.ServiceModel",
		"System.Xml",
		"System.Xml.Linq",
	};

	public void Process(GameData gameData) => Process(gameData.AssemblyManager);

	private static void Process(IAssemblyManager manager)
	{
		if (manager.ScriptingBackend != ScriptingBackend.IL2Cpp)
		{
			return;
		}

		// The streams are found by the identity of their assembly, so they have to go before it changes.
		manager.ClearStreamCache();

		foreach (AssemblyDefinition assembly in manager.GetAssemblies())
		{
			// The references that are made while an assembly is written take the key from the definition.
			if (HasOtherKey(assembly))
			{
				assembly.PublicKey = EcmaPublicKey;
				assembly.HasPublicKey = true;
			}
			foreach (AssemblyReference reference in assembly.Modules.SelectMany(module => module.AssemblyReferences))
			{
				if (HasOtherKey(reference))
				{
					reference.HasPublicKey = false;
					reference.PublicKeyOrToken = EcmaPublicKeyToken;
				}
			}
		}
	}

	private static bool HasOtherKey(AssemblyDescriptor assembly)
	{
		return assembly.Name?.Value is { } name
			&& Libraries.Contains(name)
			&& assembly.GetPublicKeyToken() is { } token
			&& !token.AsSpan().SequenceEqual(EcmaPublicKeyToken);
	}
}
