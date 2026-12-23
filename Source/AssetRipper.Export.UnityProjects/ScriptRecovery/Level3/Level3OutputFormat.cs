using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Import.Logging;
using Cpp2IL.Core.Model.Contexts;
using Cpp2IL.Core.OutputFormats;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;

/// <summary>
/// Builds the assemblies of an IL2CPP game for Script Content Level 3.
/// </summary>
/// <remarks>
/// Every method first gets the same safe stub as Level 2. Then, for the game's own assemblies:
/// <list type="number">
/// <item>Compiler-generated members are rebuilt from metadata: auto-property accessors (already done by the stub) and field-like event accessors. These are <see cref="RecoveryConfidence.Exact"/>.</item>
/// <item>On x86-64 and ARM64, <see cref="NativeBodyRecovery"/> translates the machine code of the remaining methods and replaces the stub only if
/// the new body is proven to do the same. For macOS, whose files the proof cannot read, a few unambiguous shapes of simple methods are
/// enough. These are <see cref="RecoveryConfidence.High"/>. It needs all assemblies, so it runs after every method has its stub.</item>
/// <item>Everything else keeps the stub, with the reason recorded. Nothing is guessed.</item>
/// <item><see cref="IteratorFinisher"/> then decides which iterators the decompiler may show with <c>yield return</c>.</item>
/// </list>
/// </remarks>
public sealed class Level3OutputFormat : AsmResolverDllOutputFormatDefault
{
	private static readonly ConditionalWeakTable<AssemblyDefinition, Level3RecoveryReport> Reports = new();
	private static readonly ConditionalWeakTable<MethodDefinition, RecoveredBody> RecoveredBodies = new();

	/// <summary>
	/// A method body that Level 3 recovered, rather than stubbed.
	/// </summary>
	public sealed record RecoveredBody(string Pattern, RecoveryConfidence Confidence);

	/// <summary>
	/// Finds how Level 3 recovered a method's body. False for stubs and for methods this format did not build.
	/// </summary>
	public static bool TryGetRecoveredBody(MethodDefinition method, [NotNullWhen(true)] out RecoveredBody? body)
	{
		return RecoveredBodies.TryGetValue(method, out body);
	}

	private Level3RecoveryReport report = new();
	private ConcurrentQueue<(MethodDefinition Method, MethodAnalysisContext Context)> pending = new();

	public override List<AssemblyDefinition> BuildAssemblies(ApplicationAnalysisContext context)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		report = new Level3RecoveryReport
		{
			Backend = "IL2CPP",
			InstructionSet = context.InstructionSet.GetType().Name,
		};
		pending = new();

		List<AssemblyDefinition> assemblies = base.BuildAssemblies(context);
		NativeBodyRecovery? native = NativeBodyRecovery.Create(context, report);
		Parallel.ForEach(pending, method => RecoverNativeBody(native, method.Method, method.Context));
		FinishLambdas();
		FinishIterators();
		foreach (AssemblyDefinition assembly in assemblies.Where(a => IsGameAssembly(a.Name)))
		{
			AccessorParameterNames.Restore(assembly);
		}

		report.AnalysisTime = stopwatch.Elapsed;
		report.Types = assemblies.Where(a => IsGameAssembly(a.Name)).Sum(a => a.Modules.Sum(m => m.GetAllTypes().Count()));
		report.Sort();
		foreach (AssemblyDefinition assembly in assemblies)
		{
			Reports.AddOrUpdate(assembly, report);
		}
		Logger.Info(LogCategory.Import, $"Level 3 method recovery: {string.Join(", ", report.MethodsByConfidence.Select(p => $"{p.Key} {p.Value}"))} in {stopwatch.ElapsedMilliseconds} ms");
		return assemblies;
	}

	protected override void FillMethodBody(MethodDefinition methodDefinition, MethodAnalysisContext methodContext)
	{
		// The safe stub comes first, so every failure below leaves a valid body.
		FillWithStub(methodDefinition, methodContext);

		if (methodDefinition.DeclaringType?.DeclaringModule?.Assembly is not { } assembly || !IsGameAssembly(assembly.Name) || methodDefinition.CilMethodBody is null)
		{
			return;
		}

		string name = Describe(methodDefinition);
		try
		{
			if (CompilerPatterns.IsAutoPropertyAccessor(methodDefinition) && AccessesBackingField(methodDefinition))
			{
				Record(methodDefinition, name, "auto-property accessor", RecoveryConfidence.Exact);
				return;
			}
			// Rebuilding bodies imports references into the module, which other threads may do at the same time.
			bool rebuiltEvent;
			string? compilerPattern;
			lock (methodDefinition.DeclaringModule!)
			{
				rebuiltEvent = TryRebuildEventAccessor(methodDefinition);
				compilerPattern = !rebuiltEvent && CompilerGeneratedBodies.TryRebuild(methodDefinition, out string? pattern) ? pattern : null;
			}
			if (rebuiltEvent)
			{
				Record(methodDefinition, name, "field-like event accessor", RecoveryConfidence.Exact);
				return;
			}
			if (compilerPattern is not null)
			{
				Record(methodDefinition, name, compilerPattern, RecoveryConfidence.Exact);
				return;
			}
			pending.Enqueue((methodDefinition, methodContext));
		}
		catch (Exception ex)
		{
			RestoreStub(methodDefinition, methodContext, name, ex);
		}
	}

	private void RecoverNativeBody(NativeBodyRecovery? native, MethodDefinition methodDefinition, MethodAnalysisContext methodContext)
	{
		string name = Describe(methodDefinition);
		if (native is null)
		{
			report.Stubbed(name, "native analysis is not available for this instruction set", false);
			return;
		}
		try
		{
			if (native.Recover(methodDefinition, methodContext, name) is { } pattern)
			{
				Record(methodDefinition, name, pattern, RecoveryConfidence.High);
			}
		}
		catch (Exception ex)
		{
			RestoreStub(methodDefinition, methodContext, name, ex);
		}
	}

	/// <summary>
	/// Decides how the source of each iterator looks. That depends on all methods of its class.
	/// </summary>
	private void FinishIterators()
	{
		HashSet<TypeDefinition> converted = [];
		foreach ((MethodDefinition method, MethodAnalysisContext context) in pending)
		{
			if (!AsyncClasses.TryKeep(method, m => TryGetRecoveredBody(m, out _)))
			{
				RestoreStub(method, context, Describe(method), "an async lambda expression");
			}
			IteratorClass? iterator = IteratorClass.Find(method);
			if (IteratorFinisher.Finish(method, m => TryGetRecoveredBody(m, out _), out string? problem) is { } outcome)
			{
				report.IteratorFinished(Describe(method), outcome, problem);
				if (outcome is IteratorOutcome.Source && iterator is not null)
				{
					converted.Add(iterator.Type);
				}
			}
		}
		foreach ((MethodDefinition method, MethodAnalysisContext context) in pending)
		{
			if (!UncheckedClasses.TryShow(method, m => TryGetRecoveredBody(m, out _), converted.Contains))
			{
				RestoreStub(method, context, Describe(method), "the source hides its class");
			}
		}
	}

	/// <summary>
	/// Takes the bodies of methods away whose source would need the name of an anonymous type. That depends on their lambda expressions.
	/// </summary>
	private void FinishLambdas()
	{
		HashSet<MethodDefinition> unusable = AnonymousTypeRules.FindUnusable([.. pending.Select(p => p.Method)], m => TryGetRecoveredBody(m, out _));
		foreach ((MethodDefinition method, MethodAnalysisContext context) in pending.Where(p => unusable.Contains(p.Method)))
		{
			RestoreStub(method, context, Describe(method), "a lambda expression without code returns an anonymous type");
		}
	}

	/// <summary>
	/// Never lets one method break the load.
	/// </summary>
	private void RestoreStub(MethodDefinition methodDefinition, MethodAnalysisContext methodContext, string name, Exception exception)
	{
		RestoreStub(methodDefinition, methodContext, name, $"recovery failed: {exception.GetType().Name}");
	}

	private void RestoreStub(MethodDefinition methodDefinition, MethodAnalysisContext methodContext, string name, string reason)
	{
		RecoveredBodies.Remove(methodDefinition);
		FillWithStub(methodDefinition, methodContext);
		report.Stubbed(name, reason, true);
	}

	/// <summary>
	/// Writes the default stub while no other thread changes the module.
	/// </summary>
	/// <remarks>
	/// Cpp2IL fills the methods of one assembly on several threads. Its stubs import references into the module under a lock
	/// of its own, which does not exclude the recovery code of this format, so both take the module's lock.
	/// </remarks>
	private void FillWithStub(MethodDefinition methodDefinition, MethodAnalysisContext methodContext)
	{
		if (methodDefinition.DeclaringModule is not { } module)
		{
			base.FillMethodBody(methodDefinition, methodContext);
			return;
		}
		lock (module)
		{
			base.FillMethodBody(methodDefinition, methodContext);
		}
	}

	private void Record(MethodDefinition method, string name, string pattern, RecoveryConfidence confidence)
	{
		RecoveredBodies.AddOrUpdate(method, new RecoveredBody(pattern, confidence));
		report.Recovered(name, pattern, confidence);
	}

	/// <summary>
	/// The default stub rebuilds auto-property accessors from the backing field's name; this checks that it did.
	/// </summary>
	private static bool AccessesBackingField(MethodDefinition method)
	{
		return method.CilMethodBody!.Instructions.Any(i => i.Operand is IFieldDescriptor { Name.Value: { } field }
			&& field.StartsWith('<') && field.EndsWith(">k__BackingField", StringComparison.Ordinal));
	}

	private static bool TryRebuildEventAccessor(MethodDefinition method)
	{
		if (method.DeclaringType is not { } type)
		{
			return false;
		}
		foreach (EventDefinition @event in type.Events)
		{
			bool isAdd = @event.AddMethod == method;
			if ((isAdd || @event.RemoveMethod == method) && CompilerPatterns.GetFieldLikeEventBackingField(@event) is { } field)
			{
				return CompilerPatterns.TryFillFieldLikeEventAccessor(method, field, isAdd);
			}
		}
		return false;
	}

	/// <summary>
	/// The game's own code and third-party code: not engine, framework or Unity package assemblies, whose source is available elsewhere.
	/// </summary>
	public static bool IsGameAssembly(string? name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return false;
		}
		return !(name.StartsWith("UnityEngine", StringComparison.Ordinal)
			|| name.StartsWith("Unity.", StringComparison.Ordinal)
			|| name.StartsWith("UnityEditor", StringComparison.Ordinal)
			|| name is "mscorlib" or "netstandard" or "System" or "__Generated"
			|| KnownPackageCatalog.IsFramework(name)
			|| KnownPackageCatalog.GetPackageName(name, default) is not null);
	}

	internal static string Describe(MethodDefinition method)
	{
		return $"{method.DeclaringType?.FullName}::{method.Name}";
	}

	/// <summary>
	/// The report of the load that built an assembly, if it was built by this format.
	/// </summary>
	public static Level3RecoveryReport? GetReport(IEnumerable<AssemblyDefinition> assemblies)
	{
		foreach (AssemblyDefinition assembly in assemblies)
		{
			if (Reports.TryGetValue(assembly, out Level3RecoveryReport? report))
			{
				return report;
			}
		}
		return null;
	}
}
