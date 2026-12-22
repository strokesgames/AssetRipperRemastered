using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Compares what the evaluator says that an IL instruction does with the C++ code that IL2CPP generated for it.
/// </summary>
/// <remarks>
/// Each instruction is evaluated on its own, with unknown values on the stack. Nothing is known about them, so every null check is
/// there, as in the C++ code. IL2CPP leaves out only a class initialization that is already in the same block. Older versions also
/// check a new object for null, which can never fail.
/// </remarks>
internal class GeneratedCodeValidation
{
	private const string Requirements = "Needs an IL2CPP build. Set ASSETRIPPER_IL2CPP_OUTPUT (folder with the generated C++ files) and ASSETRIPPER_IL2CPP_MANAGED (the stripped assemblies it was generated from).";
	private const int MaximumExamples = 40;

	[Test]
	[Explicit]
	public async Task InstructionsDoWhatTheGeneratedCodeDoes()
	{
		string? output = Environment.GetEnvironmentVariable("ASSETRIPPER_IL2CPP_OUTPUT");
		string? managed = Environment.GetEnvironmentVariable("ASSETRIPPER_IL2CPP_MANAGED");
		Skip.Unless(!string.IsNullOrEmpty(output) && !string.IsNullOrEmpty(managed), Requirements);

		GeneratedCode code = new(output!);
		ManagedFolder folder = new(managed!);
		bool checksNewObjects = Environment.GetEnvironmentVariable("ASSETRIPPER_IL2CPP_CHECKS_NEW_OBJECTS") == "1";
		int same = 0;
		List<string> different = [];
		SortedDictionary<string, int> notEvaluated = new(StringComparer.Ordinal);
		foreach (ModuleDefinition module in folder.Modules)
		{
			ImmutableArray<ManagedMethod> methods = [.. folder.GetMethods(module)];
			HashSet<string> repeated = [.. module.GetAllTypes().SelectMany(t => t.Methods.Select(m => GetKey(t, m))).GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key)];
			foreach (ManagedMethod method in methods)
			{
				MethodDefinition definition = method.Definition;
				if (repeated.Contains(GetKey(definition.DeclaringType!, definition))
					|| code.Find(module.Assembly!.Name!, definition.DeclaringType!.Name!, method.Name) is not { } expected)
				{
					continue;
				}
				try
				{
					ImmutableArray<string> actual = new InstructionScan(folder.Model, method, definition.CilMethodBody!, checksNewObjects).Run();
					if (expected.SequenceEqual(actual))
					{
						same++;
					}
					else
					{
						different.Add($"{method}\n  IL2CPP    {string.Join(", ", expected)}\n  evaluator {string.Join(", ", actual)}");
					}
				}
				catch (Exception exception) when (exception is IlEvaluationException or StubException)
				{
					notEvaluated[exception.Message] = notEvaluated.GetValueOrDefault(exception.Message) + 1;
				}
			}
		}

		Console.WriteLine($"{code.Count} functions; {same} methods do the same, {different.Count} differ, {notEvaluated.Values.Sum()} are not evaluated");
		foreach ((string reason, int count) in notEvaluated.OrderByDescending(p => p.Value).Take(MaximumExamples))
		{
			Console.WriteLine($"  {count,6}  {reason}");
		}
		foreach (string example in different.Take(MaximumExamples))
		{
			Console.WriteLine(example);
		}
		// IL2CPP replaces a few members of the core library by its own code, for example BitConverter.IsLittleEndian.
		await Assert.That(different.Count).IsLessThan(same / 100);
	}

	private static string GetKey(TypeDefinition type, MethodDefinition method)
	{
		return $"{type.Name}|{method.Name}";
	}

	/// <summary>
	/// Goes through the instructions of a method in order, without following branches.
	/// </summary>
	private sealed class InstructionScan : IIlDecisions
	{
		private readonly ManagedModel model;
		private readonly ManagedMethod method;
		private readonly IlCode code;
		private readonly MetadataLayout layout;
		private readonly ModelMembers members;
		private readonly TermFactory terms = new(EngineLimits.Default);
		private readonly ImmutableArray<ManagedType> locals;
		private readonly HashSet<int> everywhere;
		private readonly bool checksNewObjects;
		private int symbolCount;

		public InstructionScan(ManagedModel model, ManagedMethod method, CilMethodBody body, bool checksNewObjects)
		{
			this.checksNewObjects = checksNewObjects;
			this.model = model;
			this.method = method;
			code = new IlCode(body);
			layout = new MetadataLayout(model);
			members = new ModelMembers(model);
			locals = [.. body.LocalVariables.Select(l => members.GetType(l.VariableType, method))];
			everywhere = [.. Enumerable.Range(0, code.Instructions.Length)];
		}

		public ImmutableArray<string> Run()
		{
			ImmutableArray<string>.Builder result = ImmutableArray.CreateBuilder<string>();
			Dictionary<int, ImmutableArray<IlValue>> stacks = [];
			HashSet<int> starts = [.. Enumerable.Range(0, code.Instructions.Length).SelectMany(i => code.GetTargets(i))];
			HashSet<ManagedType> initialized = [];
			ImmutableArray<IlValue> stack = [];
			int index = 0;
			while (index < code.Instructions.Length)
			{
				if (starts.Contains(index))
				{
					initialized.Clear();
				}
				if (stacks.TryGetValue(index, out ImmutableArray<IlValue> known))
				{
					// The C++ code has a variable for each value on the stack where paths join, and no longer knows that one is "this".
					stack = [.. known.Select(v => v.Kind is IlStackKind.Reference ? v with { Term = terms.Symbol(0, symbolCount++, 64, v.Type) } : v)];
				}
				int last = index;
				while (code.Instructions[last].OpCode.OpCodeType is CilOpCodeType.Prefix)
				{
					last++;
				}
				CilFlowControl flow = code.Instructions[last].OpCode.FlowControl;
				EffectRecorder recorder = new(terms, index, method.HasThis ? [terms.Argument(0, method.ArgumentTypes[0])] : [], []);
				ImmutableArray<IlValue> before = stack;
				stack = Evaluate(recorder, index, stack);
				if (IsCheckedByIl2Cpp(code.Instructions[last], before))
				{
					result.Add(GeneratedCode.NullCheck);
				}
				foreach (Effect effect in recorder.Effects)
				{
					switch (effect.Kind)
					{
						case EffectKind.NullCheck when flow is not CilFlowControl.Throw:
							result.Add(GeneratedCode.NullCheck);
							break;
						case EffectKind.MemoryBarrier:
							result.Add(GeneratedCode.Barrier);
							break;
						case EffectKind.Allocate:
							result.Add(GeneratedCode.Allocate(effect.Type!.Definition!.Name!));
							if (checksNewObjects)
							{
								result.Add(GeneratedCode.NullCheck);
							}
							break;
						case EffectKind.ClassInitialization when initialized.Add(effect.Type!):
							result.Add(GeneratedCode.Initialize(effect.Type!.Definition!.Name!));
							break;
					}
				}
				foreach (int target in code.GetTargets(last))
				{
					stacks.TryAdd(target, stack);
				}
				if (flow is CilFlowControl.Branch or CilFlowControl.Return or CilFlowControl.Throw)
				{
					stack = [];
				}
				if (flow is CilFlowControl.Branch or CilFlowControl.ConditionalBranch)
				{
					initialized.Clear();
				}
				index = last + 1;
			}
			return result.ToImmutable();
		}

		public bool Decide(Term condition)
		{
			return false;
		}

		/// <summary>
		/// Whether IL2CPP checks an object that IL does not check: that of a <c>call</c>, unless it is <c>this</c>.
		/// </summary>
		private bool IsCheckedByIl2Cpp(CilInstruction instruction, ImmutableArray<IlValue> stack)
		{
			if (instruction.OpCode.Code is not CilCode.Call)
			{
				return false;
			}
			ManagedMethod callee = members.GetMethod((IMethodDescriptor)instruction.Operand!, method);
			return callee.HasThis && callee.Owner.Kind is ManagedTypeKind.Reference
				&& !(method.HasThis && stack[^callee.ArgumentTypes.Length].Term == terms.Argument(0, method.ArgumentTypes[0]));
		}

		/// <summary>
		/// Evaluates one instruction and forgets everything about the values it leaves on the stack except for their types.
		/// </summary>
		private ImmutableArray<IlValue> Evaluate(EffectRecorder recorder, int index, ImmutableArray<IlValue> stack)
		{
			IlContext context = new(model, members, layout, terms, recorder);
			ImmutableArray<IlSlot> arguments = [.. method.ArgumentTypes.Select((t, i) => new IlSlot(t, i == 0 && method.HasThis
				? IlConversions.FromLocation(terms, terms.Argument(i, t), t)
				: CreateUnknown(t)))];
			ImmutableArray<IlSlot> slots = [.. locals.Select(t => new IlSlot(t, CreateUnknown(t)))];
			if (code.Instructions[index].OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S or CilCode.Ldloca or CilCode.Ldloca_S)
			{
				arguments = [.. method.ArgumentTypes.Select((t, i) => new IlSlot(t, terms.VariableAddress(i, t)))];
				slots = [.. locals.Select((t, i) => new IlSlot(t, terms.VariableAddress(1000 + i, t)))];
			}
			IlState state = new(method, code, index, arguments, slots);
			foreach (IlValue value in stack)
			{
				state.Push(value);
			}
			new IlEvaluator(context, this, new HashSet<int>()).Run(state, everywhere);
			IlValue[] result = new IlValue[state.StackDepth];
			for (int i = result.Length - 1; i >= 0; i--)
			{
				result[i] = Forget(state.Pop());
			}
			return [.. result];
		}

		private IlValue Forget(IlValue value)
		{
			bool isKept = value.Term.IsConstant || value.Kind is IlStackKind.ByReference or IlStackKind.Struct || (method.HasThis && value.Term == terms.Argument(0, method.ArgumentTypes[0]));
			if (isKept)
			{
				return value;
			}
			return value.IsBoolean
				? value with { Term = terms.ZeroExtend(terms.Symbol(0, symbolCount++, 1, null), 32) }
				: value with { Term = terms.Symbol(0, symbolCount++, value.Term.Width, value.Type) };
		}

		private IlValue CreateUnknown(ManagedType type)
		{
			return IlConversions.FromLocation(terms, terms.Symbol(0, symbolCount++, type.Width, type), type);
		}
	}
}
