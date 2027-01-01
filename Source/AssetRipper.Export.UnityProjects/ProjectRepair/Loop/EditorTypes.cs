using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// The types of the engine and the class library as the Unity editor has them.
/// </summary>
/// <remarks>
/// In the game, the linker removed members that nothing uses. The compiler reads the libraries of the editor, which still have them.
/// Types that are not public count too, because the engine shows some of them to the libraries of its packages.
/// </remarks>
/// <param name="references">The libraries of the editor.</param>
internal sealed class EditorTypes(EditorReferences references) : IDisposable
{
	private readonly Lock gate = new();
	private readonly Dictionary<string, DecompilerTypeSystem?> typeSystems = new(StringComparer.Ordinal);
	private Dictionary<string, string>? pathsByType;

	/// <summary>
	/// The library of every namespace and type, or null for the ones that scripts see.
	/// </summary>
	private Dictionary<string, string?>? hiddenLibraries;

	/// <summary>
	/// Finds a type.
	/// </summary>
	/// <returns>The type, or null if the editor has none with this name.</returns>
	public ITypeDefinition? Find(FullTypeName name)
	{
		lock (gate)
		{
			Read();
			if (!pathsByType.TryGetValue(name.TopLevelTypeName.ReflectionName, out string? path))
			{
				return null;
			}
			if (!typeSystems.TryGetValue(path, out DecompilerTypeSystem? typeSystem))
			{
				typeSystem = Open(path);
				typeSystems.Add(path, typeSystem);
			}
			return typeSystem?.MainModule.Compilation.FindType(name).GetDefinition();
		}
	}

	/// <summary>
	/// Finds a library that scripts do not see by themselves: one of the class library, such as <c>Mono.Security</c>, or a module of the engine
	/// that the manifest can lack, such as <c>UnityEngine.PhysicsModule</c>.
	/// </summary>
	/// <param name="namespaceOrType">The full name of a namespace or a public type in it, without the number of type parameters.</param>
	/// <returns>The name of the library, or null.</returns>
	public string? FindHiddenLibrary(string namespaceOrType)
	{
		lock (gate)
		{
			Read();
			return hiddenLibraries.GetValueOrDefault(namespaceOrType);
		}
	}

	/// <summary>
	/// Frees the memory.
	/// </summary>
	public void Dispose()
	{
		lock (gate)
		{
			foreach (DecompilerTypeSystem? typeSystem in typeSystems.Values)
			{
				typeSystem?.MainModule.MetadataFile.Dispose();
			}
			typeSystems.Clear();
		}
	}

	[MemberNotNull(nameof(pathsByType), nameof(hiddenLibraries))]
	private void Read()
	{
		if (pathsByType is not null && hiddenLibraries is not null)
		{
			return;
		}
		pathsByType = new(StringComparer.Ordinal);
		hiddenLibraries = new(StringComparer.Ordinal);
		// The visible ones come first, because a namespace that one of them has is not missing.
		Dictionary<string, string> internalTypes = new(StringComparer.Ordinal);
		foreach ((string path, bool isHidden) in references.FindAll().OrderBy(library => library.IsHidden))
		{
			ReadTypes(path, isHidden ? Path.GetFileNameWithoutExtension(path) : null, internalTypes);
		}
		foreach ((string name, string path) in internalTypes)
		{
			pathsByType.TryAdd(name, path);
		}
	}

	private void ReadTypes(string path, string? hiddenLibrary, Dictionary<string, string> internalTypes)
	{
		try
		{
			using PEReader file = new(File.OpenRead(path));
			if (!file.HasMetadata)
			{
				return;
			}
			MetadataReader metadata = file.GetMetadataReader();
			foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
			{
				TypeDefinition type = metadata.GetTypeDefinition(handle);
				TypeAttributes visibility = type.Attributes & TypeAttributes.VisibilityMask;
				if (visibility is not (TypeAttributes.Public or TypeAttributes.NotPublic))
				{
					continue;
				}
				string typeNamespace = metadata.GetString(type.Namespace);
				string name = metadata.GetString(type.Name);
				string fullName = typeNamespace.Length == 0 ? name : $"{typeNamespace}.{name}";
				if (visibility is TypeAttributes.NotPublic)
				{
					internalTypes.TryAdd(fullName, path);
					continue;
				}
				pathsByType!.TryAdd(fullName, path);
				hiddenLibraries!.TryAdd(fullName.Split('`')[0], hiddenLibrary);
				hiddenLibraries.TryAdd(typeNamespace, hiddenLibrary);
			}
		}
		catch (Exception exception) when (exception is BadImageFormatException or IOException or UnauthorizedAccessException)
		{
			// Some folders also have libraries that are not for .NET.
		}
	}

	private static DecompilerTypeSystem? Open(string path)
	{
		try
		{
			// Without this option, the files stay open.
			UniversalAssemblyResolver resolver = new(path, false, null, streamOptions: PEStreamOptions.PrefetchEntireImage);
			resolver.AddSearchDirectory(Path.GetDirectoryName(path)!);
			return new DecompilerTypeSystem(new PEFile(path, PEStreamOptions.PrefetchEntireImage), resolver);
		}
		catch (Exception exception) when (exception is BadImageFormatException or IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}
}
