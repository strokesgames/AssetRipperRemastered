using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Cpp2IL.Core.Model.Contexts;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The engine of one game, put together from its parts.
/// </summary>
/// <remarks>
/// Safe to share between threads. Only <see cref="Recover"/> changes a method, and only for a proven body.
/// </remarks>
internal sealed class GameEngine
{
	private readonly NativeBodyEngine bodies;
	private readonly MethodLifter lifter;
	private readonly CalleeSummaries summaries;
	private readonly GeneratedBodyImporter importer = new();

	/// <summary>
	/// What is known about the binary.
	/// </summary>
	public GameRuntime Runtime { get; }

	private GameEngine(GameRuntime runtime)
	{
		Runtime = runtime;
		EngineLimits limits = EngineLimits.Default;
		AccessRules access = new(runtime.Model);
		IUnwindTable unwindTable = UnwindTables.Create(runtime.Image);
		MethodCodeReader codeReader = new(runtime.Image, unwindTable, limits, ReadInternalCall(runtime, unwindTable, limits));
		ConstantFunctions constants = new(runtime.Methods, codeReader, runtime.CallingConvention, runtime.TypeLayout, limits);
		CalleeResolver resolver = new(runtime.Model, runtime.Methods, runtime.CallingConvention, access, constants);
		LifterServices services = new(runtime.Model, runtime.Image, runtime.Layout, runtime.Helpers, runtime.MetadataSlots, runtime.Methods, runtime.TypeLayout, runtime.CallingConvention, resolver, runtime.GenericContexts, runtime.EngineCalls, runtime.Defaults);
		lifter = new MethodLifter(services, unwindTable, limits);
		LiftedMethods lifted = new(runtime.Methods, codeReader, lifter, limits);
		summaries = new CalleeSummaries(runtime.Methods, lifted);
		lifter.NeverThrows = summaries.NeverThrows;
		BodyGenerator generator = new(new BodyPlanner(runtime.Model, access, summaries), new IlWriter(runtime.Model, access));
		BodyChecker checker = new(runtime.Model, runtime.TypeLayout, access, summaries);
		bodies = new NativeBodyEngine(runtime.Methods, lifted, generator, checker, limits);
	}

	/// <summary>
	/// Reads the function that creates the native part of a thread. Each iterator asks for the number of its thread, so with link-time
	/// optimization this function is in the code of all of them.
	/// </summary>
	private static X86InternalCall? ReadInternalCall(GameRuntime runtime, IUnwindTable unwindTable, EngineLimits limits)
	{
		MethodDefinition? method = runtime.Model.ObjectType.Definition?.DeclaringModule?.TopLevelTypes
			.FirstOrDefault(t => t.Namespace == "System.Threading" && t.Name == "Thread")?.Methods
			.FirstOrDefault(m => m is { IsStatic: false, Parameters.Count: 0, Signature.ReturnsValue: false } && m.Name == "ConstructInternalThread");
		return method is not null && runtime.Methods.GetAddress(runtime.Model.GetManagedMethod(method)) is { } address
			? X86InternalCall.Read(runtime.Image, unwindTable, limits, address)
			: null;
	}

	/// <summary>
	/// Creates the engine for a game.
	/// </summary>
	/// <param name="context">The game, for which an output format has already built the assemblies.</param>
	/// <returns>The engine, or null if the binary is not x86-64 code for Windows, Linux or Android, or ARM64 code for Android.</returns>
	/// <exception cref="InvalidDataException">The binary is damaged.</exception>
	public static GameEngine? Create(ApplicationAnalysisContext context)
	{
		return GameRuntime.Create(context) is { } runtime ? new GameEngine(runtime) : null;
	}

	/// <summary>
	/// Names the fields of auto-properties after their properties, where an obfuscator has lost that.
	/// </summary>
	/// <remarks>
	/// This comes before any method is recovered, because the name decides whether source code can use the field.
	/// </remarks>
	/// <returns>The number of fields with a new name.</returns>
	public int RestoreBackingFields()
	{
		return new BackingFieldNames(Runtime.Model, summaries).Restore(Runtime.Model.Context.GetLoadedAssemblies().SelectMany(a => a.Modules).SelectMany(m => m.GetAllTypes()));
	}

	/// <summary>
	/// Gives <c>extern</c> methods back which function of a native library they call.
	/// </summary>
	/// <returns>The number of methods for which that is known.</returns>
	public int RestoreImports()
	{
		return LibraryImports.Restore(Runtime.Image, lifter.LibraryFunctions);
	}

	/// <summary>
	/// Recovers a method and gives it the body, or leaves it alone and says why.
	/// </summary>
	public RecoveryOutcome Recover(MethodDefinition method)
	{
		if (Find(method, out StubException? problem) is not { } managed)
		{
			return RecoveryOutcome.Stub(problem!.Reason, problem.Detail);
		}
		RecoveryOutcome outcome = bodies.Recover(managed);
		if (!outcome.IsRecovered)
		{
			return outcome;
		}
		CilMethodBody? stub = method.CilMethodBody;
		try
		{
			importer.Attach(method, outcome.Body);
			return outcome;
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			method.CilMethodBody = stub;
			return RecoveryOutcome.Stub(StubReason.InvalidBody, exception.GetType().Name);
		}
	}

	/// <summary>
	/// Compares the body that a method has now with its machine code.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="lifted">What its machine code means, from <see cref="RecoveryOutcome.Lifted"/>.</param>
	public BodyReview Review(MethodDefinition method, LiftedMethod lifted)
	{
		return bodies.Review(lifted, method.CilMethodBody!);
	}

	/// <summary>
	/// The method in the model, or null if its signature has something that the model does not know.
	/// </summary>
	private ManagedMethod? Find(MethodDefinition method, out StubException? problem)
	{
		try
		{
			problem = null;
			return Runtime.Model.GetManagedMethod(method);
		}
		catch (StubException exception)
		{
			problem = exception;
			return null;
		}
	}
}
