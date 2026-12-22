using AsmResolver.DotNet;
using AsmResolver.DotNet.Serialized;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Compiled assemblies whose methods are read and generated again.
/// </summary>
/// <remarks>
/// It stands in for the machine code: the meaning of a method comes from its original IL instead.
/// </remarks>
internal sealed class CompiledCode
{
	private readonly BodyGenerator generator;

	/// <summary>
	/// The assemblies, sorted by name.
	/// </summary>
	public IReadOnlyList<AssemblyDefinition> Assemblies { get; }

	/// <summary>
	/// The model of the assemblies.
	/// </summary>
	public ManagedModel Model { get; }

	/// <summary>
	/// Loads all assemblies of a folder.
	/// </summary>
	/// <param name="folder">The folder, which has a core library.</param>
	/// <param name="replacement">An assembly to load instead of the one with the same name, or in addition to all of them.</param>
	public CompiledCode(string folder, string? replacement = null)
	{
		AssemblyDefinition coreLibrary = AssemblyDefinition.FromFile(Path.Combine(folder, "mscorlib.dll"), new ModuleReaderParameters(), false);
		RuntimeContext context = new(DotNetRuntimeInfo.NetFramework(4, 0), (bool?)null, coreLibrary, null, [folder]);
		List<string> files = [.. Directory.EnumerateFiles(folder, "*.dll").Where(f => Path.GetFileName(f) != Path.GetFileName(replacement))];
		if (replacement is not null)
		{
			files.Insert(0, replacement);
		}
		Assemblies = [.. files.Order(StringComparer.Ordinal).Select(context.LoadAssembly)];
		Model = new ManagedModel(context);
		AccessRules access = new(Model);
		generator = new BodyGenerator(new BodyPlanner(Model, access, new FixedSummaries()), new IlWriter(Model, access));
	}

	/// <summary>
	/// The methods of an assembly that have a body and no generic parameters around them.
	/// </summary>
	public IEnumerable<ManagedMethod> GetMethods(AssemblyDefinition assembly)
	{
		return assembly.Modules
			.SelectMany(m => m.GetAllTypes())
			.SelectMany(t => t.Methods)
			.Where(m => m.CilMethodBody is not null)
			.Select(m => Model.GetManagedMethod(m))
			.Where(m => !m.IsGeneric);
	}

	/// <summary>
	/// Generates a method again.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="body">The new body, or null if it stays as it is.</param>
	/// <returns>Null if the new body does the same as the old one, otherwise the reason why there is no body or what is different.</returns>
	public string? Regenerate(ManagedMethod method, out GeneratedBody? body)
	{
		body = null;
		TermFactory terms = new(EngineLimits.Default);
		LiftedMethod original;
		try
		{
			original = StraightLineEvaluator.Read(Model, method, method.Definition.CilMethodBody!, terms, []);
		}
		catch (NotSupportedException exception)
		{
			return $"not read: {exception.Message}";
		}
		catch (StubException exception)
		{
			return $"not read: {exception.Reason}";
		}
		if (LiftedMethodValidator.FindProblem(original) is { } problem)
		{
			return $"not read: {problem}";
		}
		GeneratedBody generated;
		try
		{
			generated = generator.Generate(original);
		}
		catch (StubException exception)
		{
			return $"stub: {exception.Reason} {exception.Detail}";
		}
		LiftedMethod actual = StraightLineEvaluator.Read(Model, method, generated.Body, terms, generated.Witness.EmptyCalls);
		if (StraightLineEvaluator.FindDifference(original, actual) is { } difference)
		{
			return $"different: {difference}";
		}
		body = generated;
		return null;
	}

	/// <summary>
	/// Describes what a method does, or says why it cannot be read.
	/// </summary>
	public string Describe(ManagedMethod method)
	{
		try
		{
			return MeaningText.Describe(StraightLineEvaluator.Read(Model, method, method.Definition.CilMethodBody!, new TermFactory(EngineLimits.Default), []));
		}
		catch (Exception exception) when (exception is NotSupportedException or StubException)
		{
			return $"not read: {exception.Message}\n{string.Join('\n', method.Definition.CilMethodBody!.Instructions)}";
		}
	}
}
