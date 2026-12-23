using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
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
	/// The type <see cref="double"/>.
	/// </summary>
	public ManagedType Double => Game.Model.GetManagedType(Game.Scripts.CorLibTypeFactory.Double);

	/// <summary>
	/// The methods that do nothing.
	/// </summary>
	public List<ManagedMethod> EmptyMethods { get; } = [];

	/// <summary>
	/// What methods do whose code can be in their callers.
	/// </summary>
	public Dictionary<ManagedMethod, CalleeMeaning> Meanings { get; } = [];

	internal FixedSummaries Summaries => new(EmptyMethods) { Meanings = Meanings };

	/// <summary>
	/// Writes what a method means.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="lift">Records the effects of the method and returns its return value.</param>
	/// <param name="factory">The factory for its terms, or null for a new one.</param>
	/// <param name="types">The layout of structures, or null if there are none.</param>
	public static LiftedMethod Lift(ManagedMethod method, Func<TermFactory, EffectRecorder, Term?> lift, TermFactory? factory = null, ITypeLayout? types = null)
	{
		TermFactory terms = factory ?? new TermFactory(EngineLimits.Default);
		EffectRecorder recorder = new(terms, 0, EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method));
		Term? result = lift(terms, recorder);
		LiftedBlock block = new(0, 0, [], EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method), [.. recorder.Effects], BlockExit.Return(result));
		return new LiftedMethod(method, terms, [], [block], types);
	}

	/// <summary>
	/// Adds a method to a type and says what its machine code does.
	/// </summary>
	public ManagedMethod Define(ManagedType type, string name, MethodAttributes attributes, ManagedType? returnType, ManagedType[] parameters, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		ManagedMethod method = AddMethod(type.Definition!, name, attributes, returnType, parameters);
		Meanings[method] = new CalleeMeaning(Lift(method, lift));
		return method;
	}

	/// <summary>
	/// Generates a body.
	/// </summary>
	public GeneratedBody Generate(LiftedMethod method)
	{
		AccessRules access = new(Game.Model);
		return new BodyGenerator(new BodyPlanner(Game.Model, access, Summaries), new IlWriter(Game.Model, access)).Generate(method);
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
		return Print(method, method.Name, lift);
	}

	/// <inheritdoc cref="Print(ManagedMethod, Func{TermFactory, EffectRecorder, Term?})"/>
	/// <param name="method">The method.</param>
	/// <param name="name">The name of the method in the source, which is that of the type for a constructor.</param>
	/// <param name="lift">Records the effects of the method and returns its return value.</param>
	public string Print(ManagedMethod method, string name, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		LiftedMethod lifted = Lift(method, lift);
		GeneratedBody body = Generate(lifted);
		if (FindProblem(lifted, body) is { } problem)
		{
			throw new InvalidOperationException(problem);
		}
		new GeneratedBodyImporter().Attach(method.Definition, body);
		return PrintType(method.Owner, name);
	}

	/// <summary>
	/// Describes what is wrong with a body, or returns null.
	/// </summary>
	private string? FindProblem(LiftedMethod lifted, GeneratedBody body)
	{
		if (body.Witness.InlinedCalls.IsEmpty)
		{
			LiftedMethod actual = StraightLineEvaluator.Read(Game.Model, lifted.Method, body.Body, lifted.Terms, body.Witness.EmptyCalls);
			return StraightLineEvaluator.FindDifference(lifted, actual);
		}
		CheckResult result = Check(lifted, body);
		return result.IsAccepted ? null : $"{result.Obligation}: {result.Detail}";
	}

	/// <summary>
	/// Proves a body with the checker that the engine uses.
	/// </summary>
	public CheckResult Check(LiftedMethod method, GeneratedBody body)
	{
		return new BodyChecker(Game.Model, new SampleTypeLayout(Game.Model), new AccessRules(Game.Model), Summaries).Check(method, body);
	}

	/// <summary>
	/// Generates a body for a method with any blocks, proves it, and returns the lines that the decompiler prints for it.
	/// </summary>
	/// <param name="lifted">What the machine code means.</param>
	/// <param name="plan">What the generator makes the body from, or null if that is the same.</param>
	public string Print(LiftedMethod lifted, LiftedMethod? plan = null)
	{
		if (LiftedMethodValidator.FindProblem(lifted) is { } problem)
		{
			throw new InvalidOperationException(problem);
		}
		GeneratedBody body = Generate(plan ?? lifted);
		CheckResult result = Check(lifted, body);
		if (!result.IsAccepted)
		{
			throw new InvalidOperationException($"{result.Obligation} {result.Detail}");
		}
		new GeneratedBodyImporter().Attach(lifted.Method.Definition, body);
		return PrintType(lifted.Method.Owner, lifted.Method.Name);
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

	/// <summary>
	/// Adds an auto-property with the field and the accessors that the C# compiler makes for it.
	/// </summary>
	/// <param name="type">The type that declares it.</param>
	/// <param name="name">The name of the property.</param>
	/// <param name="propertyType">The type of the property.</param>
	/// <param name="attributes">The attributes of the accessors.</param>
	/// <param name="hasSetter">Whether there is a setter.</param>
	/// <returns>The field.</returns>
	public ManagedField AddProperty(TypeDefinition type, string name, ManagedType propertyType, MethodAttributes attributes = MethodAttributes.Public, bool hasSetter = true)
	{
		bool isStatic = (attributes & MethodAttributes.Static) != 0;
		FieldAttributes fieldAttributes = FieldAttributes.Private | (isStatic ? FieldAttributes.Static : 0) | (hasSetter ? 0 : FieldAttributes.InitOnly);
		ManagedField field = AddField(type, $"<{name}>k__BackingField", propertyType, fieldAttributes);
		ManagedMethod getter = AddMethod(type, $"get_{name}", attributes | MethodAttributes.SpecialName, propertyType);
		getter.Definition.CilMethodBody = CreateAccessor(field.Definition, isStatic ? [CilOpCodes.Ldsfld] : [CilOpCodes.Ldarg_0, CilOpCodes.Ldfld]);
		MethodDefinition? setter = null;
		if (hasSetter)
		{
			setter = AddMethod(type, $"set_{name}", attributes | MethodAttributes.SpecialName, null, propertyType).Definition;
			setter.ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));
			setter.CilMethodBody = CreateAccessor(field.Definition, isStatic ? [CilOpCodes.Ldarg_0, CilOpCodes.Stsfld] : [CilOpCodes.Ldarg_0, CilOpCodes.Ldarg_1, CilOpCodes.Stfld]);
		}
		PropertyDefinition property = new(name, PropertyAttributes.None, isStatic ? PropertySignature.CreateStatic(propertyType.Signature) : PropertySignature.CreateInstance(propertyType.Signature));
		property.SetSemanticMethods(getter.Definition, setter);
		type.Properties.Add(property);
		MarkAsGenerated(field.Definition);
		MarkAsGenerated(getter.Definition);
		if (setter is not null)
		{
			MarkAsGenerated(setter);
		}
		return field;
	}

	/// <summary>
	/// The C# compiler marks what it adds, and the decompiler looks for the mark.
	/// </summary>
	public void MarkAsGenerated(IHasCustomAttribute member)
	{
		TypeReference attribute = new(Game.Scripts, Game.Scripts.CorLibTypeFactory.CorLibScope, "System.Runtime.CompilerServices", "CompilerGeneratedAttribute");
		MemberReference constructor = new(attribute, ".ctor", MethodSignature.CreateInstance(Game.Scripts.CorLibTypeFactory.Void));
		member.CustomAttributes.Add(new CustomAttribute(constructor, new CustomAttributeSignature()));
	}

	private static CilMethodBody CreateAccessor(FieldDefinition field, CilOpCode[] opCodes)
	{
		CilMethodBody body = new();
		foreach (CilOpCode opCode in opCodes)
		{
			body.Instructions.Add(new CilInstruction(opCode, opCode.OperandType is CilOperandType.InlineField ? field : null));
		}
		body.Instructions.Add(new CilInstruction(CilOpCodes.Ret));
		return body;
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
