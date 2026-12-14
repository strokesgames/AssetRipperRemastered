using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery;

/// <summary>
/// Who owns the scripts of an assembly. This decides how the assembly may be recovered.
/// </summary>
public enum ScriptOwnership
{
	/// <summary>
	/// The game's own code: Assembly-CSharp and the game's assembly definitions. Only these become shells by default.
	/// </summary>
	GameSource,
	/// <summary>
	/// Engine assemblies, which Unity provides. They are never exported.
	/// </summary>
	UnityBuiltIn,
	/// <summary>
	/// .NET framework assemblies.
	/// </summary>
	Framework,
	/// <summary>
	/// Assemblies of Unity packages, for example TextMeshPro or Cinemachine.
	/// </summary>
	UnityPackage,
	/// <summary>
	/// Well-known third-party libraries, for example DOTween or Photon.
	/// </summary>
	KnownThirdParty,
	/// <summary>
	/// Precompiled libraries of unknown origin.
	/// </summary>
	UnknownExternal,
}

public static class ScriptAssemblyClassifier
{
	/// <summary>
	/// Classifies an assembly by name, and by its attributes when it is available.
	/// </summary>
	/// <param name="assembly">The assembly, or null when only its name is known.</param>
	/// <param name="referenceAssemblies">The engine and framework assemblies of the Unity version.</param>
	public static ScriptOwnership Classify(string assemblyName, AssemblyDefinition? assembly, IReadOnlyDictionary<string, UnityGuid> referenceAssemblies, UnityVersion version)
	{
		if (referenceAssemblies.ContainsKey(assemblyName) || IsEngineInternal(assemblyName))
		{
			return ScriptOwnership.UnityBuiltIn;
		}
		if (ReferenceAssemblies.IsPredefinedAssembly(assemblyName) || KnownPackageCatalog.IsPackageSample(assemblyName))
		{
			// Package samples are imported into the project's Assets, so they are game code.
			return ScriptOwnership.GameSource;
		}
		if (KnownPackageCatalog.GetPackageName(assemblyName, version) is not null || PackageScriptIndex.FindPackageDefining(assemblyName) is not null)
		{
			return ScriptOwnership.UnityPackage;
		}
		if (KnownPackageCatalog.IsFramework(assemblyName))
		{
			return ScriptOwnership.Framework;
		}
		if (KnownPackageCatalog.IsKnownThirdParty(assemblyName))
		{
			return ScriptOwnership.KnownThirdParty;
		}
		if (KnownPackageCatalog.LooksLikeUnityPackage(assemblyName))
		{
			return ScriptOwnership.UnityPackage;
		}
		if (assembly is not null && IsPrecompiledLibrary(assembly))
		{
			return ScriptOwnership.UnknownExternal;
		}
		return ScriptOwnership.GameSource;
	}

	/// <summary>
	/// Engine assemblies that the reference assembly table of a Unity version may not list:
	/// engine modules added in newer versions, and the assembly IL2CPP generates for shared generic code.
	/// </summary>
	public static bool IsEngineInternal(string assemblyName)
	{
		const string Prefix = "UnityEngine.";
		return assemblyName == "__Generated"
			|| (assemblyName.StartsWith(Prefix, StringComparison.Ordinal)
				&& assemblyName.EndsWith("Module", StringComparison.Ordinal)
				&& assemblyName.IndexOf('.', Prefix.Length) < 0);
	}

	/// <summary>
	/// Unity compiles game assemblies with version 0.0.0.0 and without a target framework attribute.
	/// Libraries built elsewhere usually have both.
	/// </summary>
	internal static bool IsPrecompiledLibrary(AssemblyDefinition assembly)
	{
		Version? version = assembly.Version;
		bool versioned = version is not null && (version.Major != 0 || version.Minor != 0 || version.Build > 0 || version.Revision > 0);
		bool hasTargetFramework = assembly.CustomAttributes.Any(static a => a.Constructor?.DeclaringType?.FullName == "System.Runtime.Versioning.TargetFrameworkAttribute");
		return versioned || hasTargetFramework;
	}
}
