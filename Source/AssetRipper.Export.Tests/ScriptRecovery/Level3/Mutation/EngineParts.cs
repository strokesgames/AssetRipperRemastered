using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Mutation;

/// <summary>
/// The lifter, the generator and the checker of a game, each of which can be asked alone.
/// </summary>
internal sealed class EngineParts
{
	private readonly GameRuntime runtime;
	private readonly MethodCodeReader codeReader;
	private readonly EngineLimits limits = EngineLimits.Default;
	private readonly MethodLifter lifter;
	private readonly BodyGenerator generator;
	private readonly BodyChecker checker;

	public ManagedModel Model => runtime.Model;

	public EngineParts(GameBuild build)
	{
		runtime = GameRuntime.Create(build.Context) ?? throw new InvalidDataException("The engine does not know such a binary.");
		AccessRules access = new(runtime.Model);
		IUnwindTable unwindTable = UnwindTables.Create(runtime.Image);
		codeReader = new MethodCodeReader(runtime.Image, unwindTable, limits);
		ConstantFunctions constants = new(runtime.Methods, codeReader, runtime.CallingConvention, runtime.TypeLayout, limits);
		CalleeResolver resolver = new(runtime.Model, runtime.Methods, runtime.CallingConvention, access, constants);
		LifterServices services = new(runtime.Model, runtime.Image, runtime.Layout, runtime.Helpers, runtime.MetadataSlots, runtime.Methods, runtime.TypeLayout, runtime.CallingConvention, resolver, runtime.GenericContexts, runtime.EngineCalls, runtime.Defaults);
		lifter = new MethodLifter(services, unwindTable, limits);
		CalleeSummaries summaries = new(runtime.Methods, new LiftedMethods(runtime.Methods, codeReader, lifter, limits));
		lifter.NeverThrows = summaries.NeverThrows;
		generator = new BodyGenerator(new BodyPlanner(runtime.Model, access, summaries), new IlWriter(runtime.Model, access));
		checker = new BodyChecker(runtime.Model, runtime.TypeLayout, access, summaries);
	}

	/// <summary>
	/// Lifts a method and writes its body, both anew, or returns null if the checker does not accept the body.
	/// </summary>
	public (LiftedMethod Lifted, GeneratedBody Body)? Generate(MethodDefinition method)
	{
		try
		{
			ManagedMethod managed = runtime.Model.GetManagedMethod(method);
			if (managed.IsGeneric || !runtime.Methods.HasManagedCode(managed) || runtime.Methods.GetAddress(managed) is not { } address)
			{
				return null;
			}
			LiftedMethod lifted = lifter.Lift(managed, codeReader.Read(address), new TermFactory(limits));
			LiftedMethod plan = lifted;
			GeneratedBody body;
			try
			{
				body = generator.Generate(plan);
			}
			catch (StubException exception) when (exception.Reason is StubReason.NotExpressible)
			{
				// The same second attempt as in the engine.
				LiftedMethod? extended = NeededFacts.TryAdd(lifted);
				plan = StoreSequence.Apply(extended is null ? lifted : KnownValues.Apply(extended));
				lifted = extended ?? lifted;
				body = generator.Generate(plan);
			}
			if (!checker.Check(lifted, body).IsAccepted && body.HasChangedLoops)
			{
				body = generator.Generate(plan, true);
			}
			return checker.Check(lifted, body).IsAccepted ? (lifted, body) : null;
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			return null;
		}
	}

	/// <summary>
	/// Shows a body to the checker.
	/// </summary>
	/// <returns>Why it is refused, or nothing if it is accepted.</returns>
	public string Check(LiftedMethod lifted, Mutant mutant, Witness witness, int count)
	{
		try
		{
			if (mutant.Create(witness, count) is not { } body)
			{
				return "(no body)";
			}
			CheckResult result = checker.Check(lifted, body);
			// A body that only names something in a wrong way does the right thing.
			return result.IsAccepted ? "" : result.Obligation.ToString();
		}
		catch (StubException exception)
		{
			return $"stub {exception.Reason}";
		}
		catch (Exception exception) when (exception is not OutOfMemoryException)
		{
			return $"internal error {exception.GetType().Name}";
		}
	}
}
