using AsmResolver.DotNet;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using ICSharpCode.Decompiler.Metadata;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using AssemblyDefinition = AsmResolver.DotNet.AssemblyDefinition;
using MethodDefinition = AsmResolver.DotNet.MethodDefinition;
using TypeDefinition = AsmResolver.DotNet.TypeDefinition;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Knows which methods had no code before the repair already.
/// </summary>
/// <remarks>
/// In the library, such a stub looks like a method that returns 0. Only the loaded game knows better, so its methods are paired with
/// the ones in the library, by the full name of the type and the position in it.
/// </remarks>
/// <param name="manager">The assemblies of the loaded game.</param>
/// <param name="libraries">The same assemblies as files.</param>
/// <param name="isStub">Whether a method of the loaded game has no code of the game.</param>
internal sealed class StubTokens(IAssemblyManager manager, GameLibraries libraries, Func<MethodDefinition, bool> isStub)
{
	private readonly Lock gate = new();
	private readonly Dictionary<string, Methods> assemblies = new(StringComparer.Ordinal);

	/// <summary>
	/// Decides with the settings of the export which methods are stubs.
	/// </summary>
	public static Func<MethodDefinition, bool> CreateRule(IAssemblyManager manager, FullConfiguration settings)
	{
		if (settings.ExportSettings.JustMakeItCompile)
		{
			// All bodies were replaced, except those that the compiler makes by itself.
			return method => !(CompilerPatterns.IsAutoPropertyAccessor(method) || method.IsAddMethod || method.IsRemoveMethod);
		}
		if (settings.ImportSettings.ScriptContentLevel is ScriptContentLevel.Level1)
		{
			return method => true;
		}
		if (manager.ScriptingBackend is ScriptingBackend.IL2Cpp)
		{
			return method => !Level3OutputFormat.TryGetRecoveredBody(method, out _);
		}
		return method => false;
	}

	/// <summary>
	/// The methods of an assembly that have a body without code of the game.
	/// </summary>
	/// <param name="assembly">The name of the assembly.</param>
	/// <returns>Their metadata tokens.</returns>
	public IReadOnlySet<int> Get(string assembly)
	{
		return Find(assembly).Stubs;
	}

	/// <summary>
	/// The full name of a method, as the reports about recovered methods write it.
	/// </summary>
	/// <param name="assembly">The name of the assembly.</param>
	/// <param name="token">The metadata token of the method.</param>
	public string GetName(string assembly, int token)
	{
		return Find(assembly).Definitions.TryGetValue(token, out MethodDefinition? method) ? method.FullName : $"{assembly}: method {token:X8}";
	}

	private Methods Find(string assembly)
	{
		lock (gate)
		{
			if (!assemblies.TryGetValue(assembly, out Methods? methods))
			{
				methods = Read(assembly);
				assemblies.Add(assembly, methods);
			}
			return methods;
		}
	}

	private Methods Read(string name)
	{
		Dictionary<int, MethodDefinition> definitions = [];
		HashSet<int> stubs = [];
		AssemblyDefinition? assembly = manager.GetAssemblies().FirstOrDefault(assembly => assembly.Name == name);
		PEFile? library = libraries.Find(name);
		if (assembly is null || library is null)
		{
			return new Methods(definitions, stubs);
		}

		MetadataReader metadata = library.Metadata;
		Dictionary<string, Queue<TypeDefinitionHandle>> handles = new(StringComparer.Ordinal);
		foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
		{
			string typeName = GetFullName(metadata, handle);
			if (!handles.TryGetValue(typeName, out Queue<TypeDefinitionHandle>? sameName))
			{
				sameName = new();
				handles.Add(typeName, sameName);
			}
			// An obfuscated game can have several types with the same name. They are written in the same order.
			sameName.Enqueue(handle);
		}

		int unpaired = 0;
		foreach (TypeDefinition type in assembly.Modules.SelectMany(module => module.GetAllTypes()))
		{
			if (!handles.TryGetValue(type.FullName, out Queue<TypeDefinitionHandle>? sameName) || !sameName.TryDequeue(out TypeDefinitionHandle handle))
			{
				unpaired += type.Methods.Count;
				continue;
			}
			MethodDefinitionHandle[] methods = [.. metadata.GetTypeDefinition(handle).GetMethods()];
			for (int i = 0; i < type.Methods.Count; i++)
			{
				MethodDefinition method = type.Methods[i];
				if (i >= methods.Length || metadata.GetString(metadata.GetMethodDefinition(methods[i]).Name) != method.Name)
				{
					unpaired++;
					continue;
				}
				int token = MetadataTokens.GetToken(methods[i]);
				definitions[token] = method;
				if (method.CilMethodBody is not null && isStub.Invoke(method))
				{
					stubs.Add(token);
				}
			}
		}
		if (unpaired > 0)
		{
			// They count as methods with code, so the repair is more careful with them than it has to be.
			Logger.Warning(LogCategory.Export, $"{unpaired} methods of {name} were not found again in the written assembly.");
		}
		return new Methods(definitions, stubs);
	}

	/// <summary>
	/// The name as <see cref="ITypeDescriptor.FullName"/> has it, such as <c>Game.Door+Lock</c>.
	/// </summary>
	private static string GetFullName(MetadataReader metadata, TypeDefinitionHandle handle)
	{
		System.Reflection.Metadata.TypeDefinition type = metadata.GetTypeDefinition(handle);
		string name = metadata.GetString(type.Name);
		if (type.GetDeclaringType() is { IsNil: false } parent)
		{
			return $"{GetFullName(metadata, parent)}+{name}";
		}
		return type.Namespace.IsNil ? name : $"{metadata.GetString(type.Namespace)}.{name}";
	}

	/// <param name="Definitions">The methods of the loaded game by their tokens in the library.</param>
	/// <param name="Stubs">The tokens of the ones without code.</param>
	private sealed record Methods(IReadOnlyDictionary<int, MethodDefinition> Definitions, IReadOnlySet<int> Stubs);
}
