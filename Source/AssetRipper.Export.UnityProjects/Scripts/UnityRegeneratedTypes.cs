using System.Reflection;
using System.Reflection.Metadata;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Recognizes the types that Unity's own source generators add to every assembly they compile.
/// </summary>
/// <remarks>
/// Unity 7 compiles each script assembly with generators that add a static serialization registry named
/// <c>&lt;Assembly&gt;__SFR</c> and a static <c>__UnityModuleInitialization</c> class to the global namespace.
/// Both end up in the game's assemblies. When the decompiled scripts are opened in Unity, the generators add them again,
/// so decompiled copies are defined twice (CS0101, CS0111). They are therefore left out of the decompiled scripts;
/// assemblies saved as DLLs keep them, because their module initializers call them.
/// A type is only left out when every property matches, including Unity's <c>RequiredByAssembly</c> attribute on a method,
/// so a game type that happens to use a similar name is never dropped. Unity 7 defines that attribute in <c>Unity.Scripting</c>;
/// <c>UnityEngine.Scripting</c> is accepted as well.
/// </remarks>
public static class UnityRegeneratedTypes
{
	private const string ModuleInitializationName = "__UnityModuleInitialization";
	private const string RegistrySuffix = "__SFR";
	private const string ScriptingNamespace = "Unity.Scripting";
	private const string EngineScriptingNamespace = "UnityEngine.Scripting";
	private const string RequiredByAssemblyName = "RequiredByAssemblyAttribute";

	/// <summary>
	/// Whether <paramref name="handle"/> is a type that Unity's generators add again when the scripts are compiled in Unity.
	/// </summary>
	/// <param name="metadata">The metadata of the assembly.</param>
	/// <param name="handle">The type to check.</param>
	/// <returns><see langword="true"/> if the type should be left out of the decompiled scripts.</returns>
	public static bool IsRegeneratedByUnity(MetadataReader metadata, TypeDefinitionHandle handle)
	{
		ArgumentNullException.ThrowIfNull(metadata);
		TypeDefinition type = metadata.GetTypeDefinition(handle);
		if (!type.GetDeclaringType().IsNil || !type.Namespace.IsNil && metadata.GetString(type.Namespace).Length != 0)
		{
			return false;
		}
		const TypeAttributes StaticClass = TypeAttributes.Abstract | TypeAttributes.Sealed;
		if ((type.Attributes & StaticClass) != StaticClass)
		{
			return false;
		}
		string name = metadata.GetString(type.Name);
		if (name != ModuleInitializationName && !(name.EndsWith(RegistrySuffix, StringComparison.Ordinal) && name.Length > RegistrySuffix.Length))
		{
			return false;
		}
		foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
		{
			foreach (CustomAttributeHandle attributeHandle in metadata.GetMethodDefinition(methodHandle).GetCustomAttributes())
			{
				if (IsRequiredByAssembly(metadata, metadata.GetCustomAttribute(attributeHandle)))
				{
					return true;
				}
			}
		}
		return false;
	}

	private static bool IsRequiredByAssembly(MetadataReader metadata, CustomAttribute attribute)
	{
		EntityHandle attributeType = attribute.Constructor.Kind switch
		{
			HandleKind.MemberReference => metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent,
			HandleKind.MethodDefinition => metadata.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType(),
			_ => default,
		};
		switch (attributeType.Kind)
		{
			case HandleKind.TypeReference:
				TypeReference reference = metadata.GetTypeReference((TypeReferenceHandle)attributeType);
				return metadata.StringComparer.Equals(reference.Name, RequiredByAssemblyName) && IsScriptingNamespace(metadata, reference.Namespace);
			case HandleKind.TypeDefinition:
				TypeDefinition definition = metadata.GetTypeDefinition((TypeDefinitionHandle)attributeType);
				return metadata.StringComparer.Equals(definition.Name, RequiredByAssemblyName) && IsScriptingNamespace(metadata, definition.Namespace);
			default:
				return false;
		}
	}

	private static bool IsScriptingNamespace(MetadataReader metadata, StringHandle @namespace)
	{
		return metadata.StringComparer.Equals(@namespace, ScriptingNamespace) || metadata.StringComparer.Equals(@namespace, EngineScriptingNamespace);
	}
}
