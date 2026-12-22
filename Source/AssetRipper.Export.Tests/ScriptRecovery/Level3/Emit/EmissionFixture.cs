using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// A <see cref="SampleGame"/> to which a test adds members, with everything that generates bodies for them.
/// </summary>
internal sealed class EmissionFixture
{
	private const string Assembly = "Assembly-CSharp";

	/// <summary>
	/// The game.
	/// </summary>
	public SampleGame Game { get; } = new();

	/// <summary>
	/// The methods that do nothing.
	/// </summary>
	public List<ManagedMethod> EmptyMethods { get; } = [];

	/// <summary>
	/// Writes what a method means.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="lift">Records the effects of the method and returns its return value.</param>
	/// <param name="factory">The factory for its terms, or null for a new one.</param>
	public static LiftedMethod Lift(ManagedMethod method, Func<TermFactory, EffectRecorder, Term?> lift, TermFactory? factory = null)
	{
		TermFactory terms = factory ?? new TermFactory(EngineLimits.Default);
		EffectRecorder recorder = new(terms, 0, EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method));
		Term? result = lift(terms, recorder);
		LiftedBlock block = new(0, 0, [], EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method), [.. recorder.Effects], BlockExit.Return(result));
		return new LiftedMethod(method, terms, [], [block]);
	}

	/// <summary>
	/// Generates a body.
	/// </summary>
	public GeneratedBody Generate(LiftedMethod method)
	{
		AccessRules access = new(Game.Model);
		return new BodyGenerator(new BodyPlanner(Game.Model, access, new FixedSummaries(EmptyMethods)), new IlWriter(Game.Model, access)).Generate(method);
	}

	/// <summary>
	/// The reason why a method gets no body, or null if it gets one.
	/// </summary>
	public StubReason? FindReason(LiftedMethod method)
	{
		if (LiftedMethodValidator.FindProblem(method) is { } problem)
		{
			throw new InvalidOperationException(problem);
		}
		try
		{
			Generate(method);
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	/// <inheritdoc cref="FindReason(LiftedMethod)"/>
	public StubReason? FindReason(ManagedMethod method, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		return FindReason(Lift(method, lift));
	}

	/// <summary>
	/// Generates a body, checks that it does what it should, and returns the lines that the decompiler prints for it.
	/// </summary>
	public string Print(ManagedMethod method, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		LiftedMethod lifted = Lift(method, lift);
		GeneratedBody body = Generate(lifted);
		LiftedMethod actual = StraightLineEvaluator.Read(Game.Model, method, body.Body, lifted.Terms, body.Witness.EmptyCalls);
		if (StraightLineEvaluator.FindDifference(lifted, actual) is { } difference)
		{
			throw new InvalidOperationException(difference);
		}
		new GeneratedBodyImporter().Attach(method.Definition, body);
		return PrintType(method.Owner, method.Name);
	}

	/// <summary>
	/// The source of a method of a type, or of the type if there is no name.
	/// </summary>
	public string PrintType(ManagedType type, string? method = null)
	{
		MissingBodies.Add(Game);
		SourcePrinter printer = new(Game.Scripts, Game.ObjectConstructor.Definition.DeclaringModule!);
		string text = printer.Print(Assembly, type.Definition!.FullName);
		if (printer.Errors.Count > 0)
		{
			throw new InvalidOperationException(printer.Errors[0]);
		}
		return method is null ? text : FindBody(text, method);
	}

	/// <summary>
	/// Adds a type to the script assembly.
	/// </summary>
	public TypeDefinition AddType(string name, ITypeDefOrRef baseType, TypeAttributes attributes = TypeAttributes.Public, TypeDefinition? declaringType = null)
	{
		TypeDefinition type = new(null, name, attributes, baseType);
		if (declaringType is null)
		{
			Game.Scripts.TopLevelTypes.Add(type);
		}
		else
		{
			declaringType.NestedTypes.Add(type);
		}
		return type;
	}

	/// <summary>
	/// Adds a method.
	/// </summary>
	public ManagedMethod AddMethod(TypeDefinition type, string name, MethodAttributes attributes, ManagedType? returnType, params ManagedType[] parameters)
	{
		TypeSignature returnSignature = returnType?.Signature ?? Game.Scripts.CorLibTypeFactory.Void;
		TypeSignature[] parameterSignatures = [.. parameters.Select(p => p.Signature)];
		MethodSignature signature = (attributes & MethodAttributes.Static) != 0
			? MethodSignature.CreateStatic(returnSignature, parameterSignatures)
			: MethodSignature.CreateInstance(returnSignature, parameterSignatures);
		if (name.StartsWith('.'))
		{
			attributes |= MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName;
		}
		MethodDefinition method = new(name, attributes | MethodAttributes.HideBySig, signature);
		type.Methods.Add(method);
		return Game.Model.GetManagedMethod(method);
	}

	/// <summary>
	/// Adds a public instance method to the class <c>Unit</c>.
	/// </summary>
	public ManagedMethod AddMethod(string name, ManagedType? returnType, params ManagedType[] parameters)
	{
		return AddMethod(Game.Unit.Definition!, name, MethodAttributes.Public, returnType, parameters);
	}

	/// <summary>
	/// Adds a field.
	/// </summary>
	public ManagedField AddField(TypeDefinition type, string name, ManagedType fieldType, FieldAttributes attributes = FieldAttributes.Public)
	{
		FieldDefinition field = new(name, attributes, new FieldSignature(fieldType.Signature));
		type.Fields.Add(field);
		return Game.Model.GetManagedField(Game.Model.GetManagedType(type), field);
	}

	private static string FindBody(string text, string method)
	{
		string[] lines = text.Split('\n');
		int start = Array.FindIndex(lines, l => l.Contains($" {method}(", StringComparison.Ordinal) && !l.TrimEnd().EndsWith(';'));
		if (start < 0)
		{
			throw new InvalidOperationException($"{method} is not in\n{text}");
		}
		int end = Array.FindIndex(lines, start, l => l == "\t}");
		return string.Join('\n', lines[(start + 2)..end].Select(l => l.Trim()));
	}
}
