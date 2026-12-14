using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Assemblies that a Unity 7 editor provides itself, which the reference assembly table does not list.
/// </summary>
/// <remarks>
/// <para>
/// The embedded reference assembly table ends with Unity 6. A game whose core library is System.Private.CoreLib, such as a CoreCLR player,
/// ships the whole .NET class library, Unity's CoreCLR scripting runtime and engine modules added since. Exported as scripts or plugins,
/// they would duplicate what the editor already provides, and the project would not compile.
/// </para>
/// <para>
/// The framework names are those of the class library Unity 7 ships with its CoreCLR players. NuGet libraries named Microsoft.*,
/// such as Microsoft.Extensions.*, are not part of it, so they are still exported. Nothing changes for games whose core library is mscorlib.
/// </para>
/// <para>
/// Third-party libraries can also be named System.*, such as System.Data.SQLite or System.Reactive, and the editor does not provide them.
/// Every System.* assembly of the class library is signed with one of the keys in <see cref="FrameworkPublicKeyTokens"/>,
/// so only System.* assemblies signed with those keys are treated as part of it.
/// </para>
/// </remarks>
internal static class CoreClrReferenceAssemblies
{
	private const string FrameworkPrefix = "System.";

	private static readonly HashSet<string> FrameworkNames = new(StringComparer.Ordinal)
	{
		"mscorlib",
		"netstandard",
		"System",
		CoreLibrary.PrivateCoreLibName,
		"WindowsBase",
		"Microsoft.CSharp",
		"Microsoft.VisualBasic",
		"Microsoft.VisualBasic.Core",
		"Microsoft.Win32.Primitives",
		"Microsoft.Win32.Registry",
	};

	/// <summary>
	/// The public key tokens of the .NET class library: the ECMA key, the two Microsoft keys and the key of System.Private.CoreLib.
	/// </summary>
	private static readonly HashSet<string> FrameworkPublicKeyTokens = new(StringComparer.Ordinal)
	{
		"b77a5c561934e089",
		"b03f5f7f11d50a3a",
		"cc7b13ffcd2ddd51",
		"7cec85d7bea7798e",
	};

	private static readonly HashSet<string> ScriptingRuntimeNames = new(StringComparer.Ordinal)
	{
		"UnityEngine",
		"Unity.Scripting",
		"Unity.Private.Scripting",
		"Unity.Scripting.ObjectTransfer",
	};

	/// <summary>
	/// Adds the loaded assemblies that the editor provides, when the core library is System.Private.CoreLib.
	/// </summary>
	/// <param name="referenceAssemblies">The reference assemblies of the Unity version, by name.</param>
	/// <param name="assemblyManager">The loaded assemblies.</param>
	/// <param name="engineGuid">The GUID scripts in engine and framework assemblies are referenced by.</param>
	public static void Add(Dictionary<string, UnityGuid> referenceAssemblies, IAssemblyManager assemblyManager, UnityGuid engineGuid)
	{
		if (!assemblyManager.IsSet || assemblyManager.Mscorlib?.Name?.Value != CoreLibrary.PrivateCoreLibName)
		{
			return;
		}
		foreach (AssemblyDefinition assembly in assemblyManager.GetAssemblies())
		{
			if (assembly.Name?.Value is { } name && IsProvidedByEditor(name, assembly.GetPublicKeyToken()))
			{
				referenceAssemblies.TryAdd(name, engineGuid);
			}
		}
	}

	/// <summary>
	/// Whether a Unity 7 editor provides an assembly: the .NET class library, the CoreCLR scripting runtime and the engine modules.
	/// </summary>
	/// <param name="assemblyName">The name of the assembly.</param>
	/// <param name="publicKeyToken">The public key token of the assembly, or null when it is not signed.</param>
	public static bool IsProvidedByEditor(string assemblyName, byte[]? publicKeyToken)
	{
		return FrameworkNames.Contains(assemblyName)
			|| (assemblyName.StartsWith(FrameworkPrefix, StringComparison.Ordinal) && IsFrameworkKey(publicKeyToken))
			|| ScriptingRuntimeNames.Contains(assemblyName)
			|| ScriptAssemblyClassifier.IsEngineInternal(assemblyName);
	}

	private static bool IsFrameworkKey(byte[]? publicKeyToken)
	{
		return publicKeyToken is { Length: > 0 } && FrameworkPublicKeyTokens.Contains(Convert.ToHexStringLower(publicKeyToken));
	}
}
