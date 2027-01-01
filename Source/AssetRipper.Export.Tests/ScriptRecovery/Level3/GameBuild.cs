using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using Cpp2IL.Core.Api;
using Cpp2IL.Core.Model.Contexts;
using System.Runtime.CompilerServices;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// An IL2CPP build whose methods Level 3 has recovered, next to a build of the same source with its original IL.
/// </summary>
/// <remarks>
/// Cpp2IL keeps the loaded game in static state, so tests that load one are <c>[NotInParallel(nameof(Cpp2IlApi))]</c>.
/// </remarks>
internal sealed class GameBuild
{
	/// <summary>
	/// What a test tells when it is skipped.
	/// </summary>
	public const string Requirements = "Needs an IL2CPP build and the original assemblies of the same source, from a Mono build or from the files that IL2CPP compiled. "
		+ "Set ASSETRIPPER_ISIL_INPUT (folder with global-metadata.dat and libil2cpp.so or GameAssembly.dll), ASSETRIPPER_ISIL_VERSION, ASSETRIPPER_MONO_MANAGED and ASSETRIPPER_ISIL_OUTPUT.";

	private const int MachinePosition = 18;
	private const int Arm64Machine = 183;

	private readonly ManagedFolder folder;
	private readonly BuildComparison original;

	/// <summary>
	/// The types and members of the game.
	/// </summary>
	public ManagedModel Model { get; }

	/// <summary>
	/// The folder with the original assemblies.
	/// </summary>
	public string OriginalFolder { get; }

	/// <summary>
	/// The game as Cpp2IL sees it.
	/// </summary>
	public ApplicationAnalysisContext Context { get; }

	/// <summary>
	/// The assemblies with the recovered bodies, sorted by name.
	/// </summary>
	public IReadOnlyList<AssemblyDefinition> Assemblies { get; }

	/// <summary>
	/// What Level 3 says about the game.
	/// </summary>
	public Level3RecoveryReport Report { get; }

	/// <summary>
	/// The version of Unity.
	/// </summary>
	public string Version { get; }

	/// <summary>
	/// Whether the binary is for Windows.
	/// </summary>
	public bool IsWindows { get; }

	/// <summary>
	/// Whether the binary is for ARM64.
	/// </summary>
	public bool IsArm64 { get; }

	/// <summary>
	/// Where to write the results.
	/// </summary>
	public string Output { get; }

	private GameBuild(string input, string version, string managed, string output)
	{
		Version = version;
		Output = output;
		string windowsBinary = Path.Combine(input, "GameAssembly.dll");
		IsWindows = File.Exists(windowsBinary);
		IsArm64 = !IsWindows && ReadMachine(Path.Combine(input, "libil2cpp.so")) == Arm64Machine;
		List<AssemblyDefinition> assemblies = Recover(IsWindows ? windowsBinary : Path.Combine(input, "libil2cpp.so"), Path.Combine(input, "global-metadata.dat"), version);
		Context = Cpp2IlApi.CurrentAppContext!;
		Report = Level3OutputFormat.GetReport(assemblies)!;
		Assemblies = [.. assemblies.OrderBy(a => a.Name?.Value, StringComparer.Ordinal)];

		OriginalFolder = managed;
		Model = new ManagedModel(Context.GetExtraData<RuntimeContext>("AsmResolverRuntimeContext")!);
		folder = new ManagedFolder(managed);
		original = CreateComparison();
	}

	/// <summary>
	/// Loads the build that the environment variables name, or skips the test.
	/// </summary>
	public static GameBuild Load()
	{
		return new GameBuild(GetInput("ASSETRIPPER_ISIL_INPUT"), GetInput("ASSETRIPPER_ISIL_VERSION"), GetInput("ASSETRIPPER_MONO_MANAGED"), GetInput("ASSETRIPPER_ISIL_OUTPUT"));
	}

	/// <summary>
	/// Loads a game and recovers its methods, as an import with Script Content Level 3 does.
	/// </summary>
	/// <param name="binary">The path of <c>GameAssembly.dll</c> or <c>libil2cpp.so</c>.</param>
	/// <param name="metadata">The path of <c>global-metadata.dat</c>.</param>
	/// <param name="version">The version of Unity.</param>
	public static List<AssemblyDefinition> Recover(string binary, string metadata, string version)
	{
		RuntimeHelpers.RunClassConstructor(typeof(IL2CppManager).TypeHandle);
		Cpp2IlApi.InitializeLibCpp2Il(binary, metadata, UnityVersion.Parse(version), false);
		ApplicationAnalysisContext context = Cpp2IlApi.CurrentAppContext!;
		// The rules about accessibility and static constructors need the attributes, which a processing layer reads.
		List<Cpp2IlProcessingLayer> layers = IL2CppManager.DefaultProcessingLayers;
		layers.ForEach(l => l.PreProcess(context, layers));
		layers.ForEach(l => l.Process(context));
		return new Level3OutputFormat().BuildAssemblies(context);
	}

	/// <summary>
	/// Creates another comparison with the original build. One can only be used by one thread at a time.
	/// </summary>
	public BuildComparison CreateComparison()
	{
		return new BuildComparison(Model, folder);
	}

	/// <summary>
	/// The original body of a method, or null if the original build does not have the method.
	/// </summary>
	public CilMethodBody? FindOriginal(MethodDefinition method)
	{
		return original.FindBody(method);
	}

	/// <summary>
	/// Compares the body that a method has now with the original one.
	/// </summary>
	public BodyComparison Compare(MethodDefinition method, CilMethodBody body, out string? detail)
	{
		return original.Compare(method, body, out detail);
	}

	/// <summary>
	/// The number of the processor in the header of an ELF file.
	/// </summary>
	private static int ReadMachine(string path)
	{
		using FileStream stream = File.OpenRead(path);
		stream.Position = MachinePosition;
		return stream.ReadByte();
	}

	private static string GetInput(string name)
	{
		string? value = Environment.GetEnvironmentVariable(name);
		Skip.Unless(!string.IsNullOrEmpty(value), Requirements);
		return value!;
	}
}
