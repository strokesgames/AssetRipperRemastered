namespace AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;

/// <summary>
/// What "Just Make It Compile" did, for the export report.
/// </summary>
public sealed class ShellGenerationReport
{
	/// <param name="KeptCompiled">Exported as the game's compiled assembly instead of decompiled source.</param>
	public sealed record class AssemblyEntry(string Name, ScriptOwnership Ownership, bool Shelled, string Reason, bool KeptCompiled = false);

	public List<AssemblyEntry> Assemblies { get; } = [];
	public int TypesKept { get; set; }
	public int MethodsStubbed { get; set; }
	public int AccessorsKept { get; set; }

	/// <summary>
	/// Method bodies Level 3 recovered in assemblies that are not shelled, replaced with stubs.
	/// </summary>
	public int RecoveredBodiesStubbed { get; set; }
	public int ConstructorsStubbed { get; set; }
	public int StaticConstructorsRemoved { get; set; }

	/// <summary>
	/// Members and types that an IL post-processor added to the compiled game code, such as Netcode for GameObjects' RPC handlers.
	/// </summary>
	public int PostProcessorMembersRemoved { get; set; }
	public int IteratorsStubbed { get; set; }
	public int AsyncMethodsStubbed { get; set; }
	public int OutParametersInitialized { get; set; }
	public int RefReturnsStubbed { get; set; }
	public int CompilerGeneratedTypesRemoved { get; set; }
	public int UnityCallbacksKept { get; set; }
	public int SerializedFieldsKept { get; set; }
	public int SerializableTypesKept { get; set; }

	/// <summary>
	/// Methods referenced by UnityEvents (type and method name) and whether the shell has them.
	/// </summary>
	public List<(string Type, string Method, bool Present, bool Added)> UnityEventTargets { get; } = [];

	/// <summary>
	/// AnimationEvent function names and whether some shelled MonoBehaviour has a method with that name.
	/// </summary>
	public List<(string Function, bool Present)> AnimationEventTargets { get; } = [];

	public List<string> Warnings { get; } = [];

	/// <summary>
	/// Structural repairs that make shells compile, for example removing 'abstract' from a struct.
	/// </summary>
	public List<string> Repairs { get; } = [];
}
