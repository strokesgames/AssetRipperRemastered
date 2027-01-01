using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using System.Reflection;
using System.Runtime.CompilerServices;
using FieldAttributes = AsmResolver.PE.DotNet.Metadata.Tables.FieldAttributes;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// A module that can really run, with a budget that ends every loop and a list of the parts of the code that have run.
/// </summary>
/// <remarks>
/// Random arguments easily make a loop run for minutes or a method call itself until the process dies. So every backward jump and every
/// call takes one from a budget, and every method makes sure that there is stack left. Both throw when nothing is left, and so does an array that is
/// far too large.
/// </remarks>
internal sealed class ExecutableModule
{
	/// <summary>
	/// The class that the module gets.
	/// </summary>
	public const string HelperType = "ExecutionHelper";

	private const int MaximumLength = 1 << 20;
	private const int CalleeDepth = 3;
	private const int PointerDepth = 12;

	/// <summary>
	/// The time for one run, in milliseconds. Loops that call the engine are slow.
	/// </summary>
	private const int TimeLimit = 300;

	private readonly FieldInfo left;
	private readonly FieldInfo deadline;
	private readonly bool[] reached;
	private readonly Dictionary<(string Type, int Index), MethodCode> methods = [];

	/// <summary>
	/// The types of the loaded assembly.
	/// </summary>
	public WorldTypes Types { get; }

	/// <summary>
	/// The loaded assembly.
	/// </summary>
	public Assembly Assembly => Types.Assembly;

	/// <summary>
	/// The assemblies around it.
	/// </summary>
	public EngineAssemblies Engine { get; }

	/// <summary>
	/// Whether the last run came to an end by itself.
	/// </summary>
	public bool HasBudgetLeft => (int)left.GetValue(null)! > 0;

	/// <param name="module">The module. It is changed.</param>
	/// <param name="engine">Loads the assemblies that the module needs.</param>
	/// <param name="rewriter">Makes the module run.</param>
	public ExecutableModule(ModuleDefinition module, EngineAssemblies engine, EngineRewriter rewriter)
	{
		Engine = engine;
		rewriter.Rewrite(module);
		int blocks = AddHelpers(module);
		using MemoryStream stream = new();
		module.Write(stream);
		Assembly assembly = engine.Load($"{module.Name}", stream.ToArray(), a =>
		{
			Type helper = a.GetType(HelperType, true)!;
			helper.GetField("left")!.SetValue(null, int.MaxValue);
			helper.GetField("deadline")!.SetValue(null, long.MaxValue);
			helper.GetField("reached")!.SetValue(null, new bool[blocks]);
		});
		Type type = assembly.GetType(HelperType, true)!;
		left = type.GetField("left")!;
		deadline = type.GetField("deadline")!;
		reached = (bool[])type.GetField("reached")!.GetValue(null)!;
		Types = new WorldTypes(assembly);
	}

	/// <summary>
	/// The code of a method before anything was added.
	/// </summary>
	/// <param name="type">The full name of the type.</param>
	/// <param name="index">The position of the method in the type.</param>
	public MethodCode GetCode(string type, int index)
	{
		return methods[(type, index)];
	}

	/// <summary>
	/// Whether a method or something that it calls uses pointers. The world has no memory for them, and a wrong address ends the process.
	/// </summary>
	public bool UsesPointers(string type, int index)
	{
		return FindCallees(type, index, PointerDepth).Any(c => c.HasPointers);
	}

	/// <summary>
	/// The static fields that a method and what it calls use, each with its type. Only those can matter, and filling all of a large
	/// assembly for each run takes too long.
	/// </summary>
	public HashSet<string> FindStaticFields(string type, int index)
	{
		return [.. FindCallees(type, index, CalleeDepth).SelectMany(c => c.StaticFields)];
	}

	private IEnumerable<MethodCode> FindCallees(string type, int index, int maximumDepth)
	{
		HashSet<(string, int)> known = [(type, index)];
		List<(string Type, int Index)> level = [(type, index)];
		for (int depth = 0; depth <= maximumDepth && level.Count > 0; depth++)
		{
			List<(string Type, int Index)> next = [];
			foreach ((string Type, int Index) method in level)
			{
				if (methods.TryGetValue(method, out MethodCode? code))
				{
					yield return code;
					next.AddRange(code.Callees.Where(known.Add));
				}
			}
			level = next;
		}
	}

	/// <summary>
	/// Sets the number of backward jumps and calls that the next run can make. Its time begins now.
	/// </summary>
	public void SetBudget(int steps)
	{
		left.SetValue(null, steps);
		deadline.SetValue(null, Environment.TickCount64 + TimeLimit);
	}

	/// <summary>
	/// How many of its steps the last run has used.
	/// </summary>
	/// <param name="steps">The number that it had.</param>
	public int GetUsedSteps(int steps)
	{
		return steps - int.Max((int)left.GetValue(null)!, 0);
	}

	/// <summary>
	/// Forgets which code has run.
	/// </summary>
	public void ClearReached()
	{
		Array.Clear(reached);
	}

	/// <summary>
	/// The blocks of a method that have not run.
	/// </summary>
	public IEnumerable<int> FindMissing(MethodCode code)
	{
		return code.Blocks.Where((_, i) => !reached[code.FirstBlock + i]).Order();
	}

	private int AddHelpers(ModuleDefinition module)
	{
		CorLibTypeFactory core = module.CorLibTypeFactory;
		IResolutionScope scope = core.CorLibScope;
		TypeDefinition type = new(null, HelperType, TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, core.Object.Type);
		FieldDefinition budget = new("left", FieldAttributes.Public | FieldAttributes.Static, core.Int32);
		FieldDefinition limit = new("deadline", FieldAttributes.Public | FieldAttributes.Static, core.Int64);
		FieldDefinition blocks = new("reached", FieldAttributes.Public | FieldAttributes.Static, core.Boolean.MakeSzArrayType());
		MethodDefinition tick = new("Tick", MethodAttributes.Public | MethodAttributes.Static, MethodSignature.CreateStatic(core.Void));
		IMethodDescriptor constructor = new TypeReference(scope, "System", nameof(TimeoutException)).CreateMemberReference(".ctor", MethodSignature.CreateInstance(core.Void));
		IMethodDescriptor probe = new TypeReference(scope, "System.Runtime.CompilerServices", nameof(RuntimeHelpers)).CreateMemberReference(nameof(RuntimeHelpers.EnsureSufficientExecutionStack), MethodSignature.CreateStatic(core.Void));

		CilMethodBody body = new();
		tick.CilMethodBody = body;
		IMethodDescriptor clock = new TypeReference(scope, "System", nameof(Environment)).CreateMemberReference("get_TickCount64", MethodSignature.CreateStatic(core.Int64));
		CilInstruction jump = new(CilOpCodes.Ldsfld, budget);
		CilInstruction end = new(CilOpCodes.Ret);
		body.Instructions.Add(CilOpCodes.Call, clock);
		body.Instructions.Add(CilOpCodes.Ldsfld, limit);
		body.Instructions.Add(CilOpCodes.Ble, jump.CreateLabel());
		body.Instructions.Add(CilOpCodes.Ldc_I4_0);
		body.Instructions.Add(CilOpCodes.Stsfld, budget);
		body.Instructions.Add(jump);
		body.Instructions.Add(CilOpCodes.Ldc_I4_1);
		body.Instructions.Add(CilOpCodes.Sub);
		body.Instructions.Add(CilOpCodes.Dup);
		body.Instructions.Add(CilOpCodes.Stsfld, budget);
		body.Instructions.Add(CilOpCodes.Ldc_I4_0);
		body.Instructions.Add(CilOpCodes.Bge, end.CreateLabel());
		body.Instructions.Add(CilOpCodes.Newobj, constructor);
		body.Instructions.Add(CilOpCodes.Throw);
		body.Instructions.Add(end);

		MethodDefinition check = new("Check", MethodAttributes.Public | MethodAttributes.Static, MethodSignature.CreateStatic(core.Void, [core.Int64]));
		IMethodDescriptor tooLarge = new TypeReference(scope, "System", nameof(InsufficientMemoryException)).CreateMemberReference(".ctor", MethodSignature.CreateInstance(core.Void));
		check.CilMethodBody = new CilMethodBody();
		CilInstruction fits = new(CilOpCodes.Ret);
		check.CilMethodBody.Instructions.Add(CilOpCodes.Ldarg_0);
		check.CilMethodBody.Instructions.Add(CilOpCodes.Ldc_I8, (long)MaximumLength);
		check.CilMethodBody.Instructions.Add(CilOpCodes.Ble, fits.CreateLabel());
		check.CilMethodBody.Instructions.Add(CilOpCodes.Newobj, tooLarge);
		check.CilMethodBody.Instructions.Add(CilOpCodes.Throw);
		check.CilMethodBody.Instructions.Add(fits);

		int count = 0;
		foreach (TypeDefinition owner in module.GetAllTypes().ToArray())
		{
			for (int i = 0; i < owner.Methods.Count; i++)
			{
				if (owner.Methods[i].CilMethodBody is { } code)
				{
					ValueHints hints = ValueHints.Read(code);
					string[] fields = [.. code.Instructions.Select(i => i.Operand).OfType<FieldDefinition>().Where(f => f.IsStatic).Select(f => $"{f.DeclaringType!.FullName}::{f.Name}").Distinct()];
					bool hasPointers = code.LocalVariables.Any(l => l.VariableType is PointerTypeSignature)
						|| code.Instructions.Any(i => i.Operand is IFieldDescriptor { Signature.FieldType: PointerTypeSignature } or IMethodDescriptor { Signature.ReturnType: PointerTypeSignature });
					(string, int)[] callees = [.. code.Instructions.SelectMany(i => FindDefinitions(i.Operand)).Select(m => (m.DeclaringType!.FullName, m.DeclaringType.Methods.IndexOf(m))).Distinct()];
					IReadOnlyList<int> starts = Instrument(code, tick, check, probe, blocks, count);
					methods.Add((owner.FullName, i), new MethodCode(count, starts, hints, fields, callees, hasPointers));
					count += starts.Count;
				}
			}
		}
		type.Fields.Add(budget);
		type.Fields.Add(limit);
		type.Fields.Add(blocks);
		type.Methods.Add(tick);
		type.Methods.Add(check);
		module.TopLevelTypes.Add(type);
		return count;
	}

	/// <summary>
	/// The methods of this module that an operand can mean. For a generic type, all overloads with as many parameters count.
	/// </summary>
	private static IEnumerable<MethodDefinition> FindDefinitions(object? operand)
	{
		return operand switch
		{
			MethodDefinition definition => [definition],
			MethodSpecification { Method: MethodDefinition definition } => [definition],
			MemberReference { DeclaringType: TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition owner } }, Signature: MethodSignature signature } reference
				=> owner.Methods.Where(m => m.Name == reference.Name && m.Signature!.ParameterTypes.Count == signature.ParameterTypes.Count),
			_ => [],
		};
	}

	/// <summary>
	/// Adds the calls and the marks to a method.
	/// </summary>
	/// <returns>Where the blocks started before.</returns>
	private static List<int> Instrument(CilMethodBody body, MethodDefinition tick, MethodDefinition check, IMethodDescriptor probe, FieldDefinition blocks, int firstBlock)
	{
		CilInstructionCollection il = body.Instructions;
		il.ExpandMacros();
		il.CalculateOffsets();
		HashSet<int> starts = [0];
		HashSet<int> backwards = [];
		for (int i = 0; i < il.Count; i++)
		{
			int[] targets = il[i].Operand switch
			{
				ICilLabel label => [label.Offset],
				IEnumerable<ICilLabel> labels => [.. labels.Select(l => l.Offset)],
				_ => [],
			};
			starts.UnionWith(targets);
			if (targets.Length > 0 && i + 1 < il.Count)
			{
				starts.Add(il[i + 1].Offset);
			}
			if (targets.Any(t => t <= il[i].Offset))
			{
				backwards.Add(i);
			}
		}
		foreach (CilExceptionHandler handler in body.ExceptionHandlers)
		{
			starts.UnionWith(((ICilLabel?[])[handler.HandlerStart, handler.FilterStart]).Where(l => l is not null).Select(l => l!.Offset));
		}

		List<int> numbered = [];
		for (int i = il.Count - 1; i >= 0; i--)
		{
			List<CilInstruction> added = [];
			// The prefixes of an instruction and the instruction are one thing.
			if (starts.Contains(il[i].Offset))
			{
				added.Add(new CilInstruction(CilOpCodes.Ldsfld, blocks));
				added.Add(new CilInstruction(CilOpCodes.Ldc_I4, firstBlock + numbered.Count));
				added.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
				added.Add(new CilInstruction(CilOpCodes.Stelem_I1));
				numbered.Add(il[i].Offset);
			}
			if (backwards.Contains(i))
			{
				added.Add(new CilInstruction(CilOpCodes.Call, tick));
			}
			if (il[i].OpCode.Code is CilCode.Newarr)
			{
				added.Add(new CilInstruction(CilOpCodes.Dup));
				added.Add(new CilInstruction(CilOpCodes.Conv_I8));
				added.Add(new CilInstruction(CilOpCodes.Call, check));
			}
			if (added.Count > 0)
			{
				// Jumps to this instruction must not miss what is added, so the first addition takes its place.
				CilInstruction instruction = il[i];
				added.Add(new CilInstruction(instruction.OpCode, instruction.Operand));
				instruction.OpCode = added[0].OpCode;
				instruction.Operand = added[0].Operand;
				il.InsertRange(i + 1, added.Skip(1));
			}
		}
		il.Insert(0, new CilInstruction(CilOpCodes.Call, probe));
		il.Insert(1, new CilInstruction(CilOpCodes.Call, tick));
		il.CalculateOffsets();
		il.OptimizeMacros();
		body.ComputeMaxStackOnBuild = true;
		return numbered;
	}
}
