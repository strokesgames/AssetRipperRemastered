using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using LibCpp2IL.Metadata;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The IL code of a method, ready to run.
/// </summary>
internal sealed class IlBody
{
	/// <summary>
	/// An instruction.
	/// </summary>
	/// <param name="Code">What it does.</param>
	/// <param name="Operand">What it works with: a type, a field, a method, a constant or the numbers of other instructions. An exception if the game does not have it.</param>
	internal readonly record struct Step(CilCode Code, object? Operand);

	/// <summary>
	/// A method of an array with several dimensions. The runtime makes them, so nobody has written them.
	/// </summary>
	/// <param name="Type">The type of the array.</param>
	/// <param name="Name">The name.</param>
	internal sealed record ArrayMethod(WitnessType Type, string Name);

	/// <summary>
	/// A part of the code with a handler. All numbers are those of instructions.
	/// </summary>
	internal sealed record Clause(CilExceptionHandlerType Kind, int TryStart, int TryEnd, int HandlerStart, int HandlerEnd, int FilterStart, WitnessType? Type)
	{
		/// <summary>
		/// Whether an instruction is in the protected part.
		/// </summary>
		public bool Covers(int position)
		{
			return position >= TryStart && position < TryEnd;
		}

		/// <summary>
		/// Whether an instruction is in the handler.
		/// </summary>
		public bool Handles(int position)
		{
			return position >= HandlerStart && position < HandlerEnd;
		}
	}

	/// <summary>
	/// The instructions.
	/// </summary>
	public Step[] Steps { get; }

	/// <summary>
	/// The handlers, the inner ones first.
	/// </summary>
	public Clause[] Clauses { get; }

	/// <summary>
	/// The types of the local variables.
	/// </summary>
	public WitnessType[] Locals { get; }

	/// <summary>
	/// The instructions that have run at least once.
	/// </summary>
	public bool[] Reached { get; }

	/// <param name="body">The code.</param>
	/// <param name="references">Finds what the code names.</param>
	/// <param name="types">The types of the game.</param>
	/// <param name="ofType">The arguments of the generic type.</param>
	/// <param name="ofMethod">The arguments of the generic method.</param>
	public IlBody(CilMethodBody body, IlReferences references, WitnessTypes types, WitnessType[] ofType, WitnessType[] ofMethod)
	{
		body.Instructions.CalculateOffsets();
		Dictionary<int, int> numbers = [];
		for (int i = 0; i < body.Instructions.Count; i++)
		{
			numbers.Add(body.Instructions[i].Offset, i);
		}
		Steps = [.. body.Instructions.Select(i => new Step(i.OpCode.Code, ReadOperand(i)))];
		Clauses = [.. body.ExceptionHandlers.Select(h => new Clause(h.HandlerType, Number(h.TryStart), Number(h.TryEnd), Number(h.HandlerStart), Number(h.HandlerEnd), h.FilterStart is null ? -1 : Number(h.FilterStart), h.ExceptionType is null ? null : Bind(references.Find(h.ExceptionType))))];
		Locals = [.. body.LocalVariables.Select(l => Bind(references.Find(l.VariableType)))];
		Reached = new bool[Steps.Length];

		int Number(ICilLabel? label)
		{
			// A block can end with the code.
			return label is not null && numbers.TryGetValue(label.Offset, out int number) ? number : body.Instructions.Count;
		}

		WitnessType Bind(WitnessType type)
		{
			return types.Bind(type, ofType, ofMethod);
		}

		object? ReadOperand(CilInstruction instruction)
		{
			if (instruction.IsLdcI4())
			{
				return instruction.GetLdcI4Constant();
			}
			if (instruction.IsLdloc() || instruction.IsStloc() || instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
			{
				return instruction.GetLocalVariable(body.LocalVariables).Index;
			}
			if (instruction.IsLdarg() || instruction.IsStarg() || instruction.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S)
			{
				Parameter parameter = instruction.GetParameter(body.Owner!.Parameters);
				return parameter.Index + (body.Owner!.Signature!.HasThis ? 1 : 0);
			}
			try
			{
				return instruction.Operand switch
				{
					ICilLabel label => Number(label),
					IEnumerable<ICilLabel> labels => labels.Select(Number).ToArray(),
					MemberReference { IsField: true } field => BindField(references.FindField(field)),
					FieldDefinition field => BindField(references.FindField(field)),
					IMethodDescriptor method => BindMethod(references.FindMethod(method), method.Name ?? ""),
					ITypeDefOrRef type => Bind(references.Find(type)),
					object other => other,
					null => null,
				};
			}
			catch (NotPossibleException exception)
			{
				// It only matters if the instruction runs.
				return exception;
			}
		}

		WitnessField BindField(WitnessField field)
		{
			WitnessType owner = Bind(field.Owner);
			if (owner.IsOpen)
			{
				throw new NotPossibleException("a field of a type without arguments", $"{field.Name} in {owner}");
			}
			return owner == field.Owner ? field : owner.Fields.First(f => ReferenceEquals(f.Definition, field.Definition));
		}

		object BindMethod((WitnessType Owner, Il2CppMethodDefinition? Definition, WitnessType[] Arguments) method, string name)
		{
			WitnessType owner = Bind(method.Owner);
			return method.Definition is null ? new ArrayMethod(owner, name) : types.Get(method.Definition, owner, [.. method.Arguments.Select(Bind)]);
		}
	}

	private IlBody(Step[] steps, Clause[] clauses, WitnessType[] locals)
	{
		Steps = steps;
		Clauses = clauses;
		Locals = locals;
		Reached = new bool[steps.Length];
	}

	/// <summary>
	/// Copies the code with another instruction in the place of one.
	/// </summary>
	public IlBody Replace(int position, Step step)
	{
		Step[] steps = [.. Steps];
		steps[position] = step;
		return new IlBody(steps, Clauses, Locals);
	}

	/// <summary>
	/// The instructions that can run and never have.
	/// </summary>
	public IEnumerable<int> FindMissing()
	{
		return Enumerable.Range(0, Steps.Length).Where(i => !Reached[i] && Steps[i].Code is not CilCode.Nop);
	}
}
