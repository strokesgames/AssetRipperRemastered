using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;
using System.Globalization;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Mutation;

/// <summary>
/// A body in a form that is easy to change, with the witness that the generator has given it.
/// </summary>
/// <param name="Method">The method.</param>
/// <param name="Steps">The instructions.</param>
/// <param name="Locals">The types of the locals.</param>
/// <param name="Handlers">The handlers.</param>
internal sealed record MutableBody(ManagedMethod Method, ImmutableArray<MutableStep> Steps, ImmutableArray<TypeSignature> Locals, ImmutableArray<MutableHandler> Handlers)
{
	/// <summary>
	/// Reads a generated body.
	/// </summary>
	public static MutableBody Read(ManagedMethod method, CilMethodBody body)
	{
		body.Instructions.CalculateOffsets();
		CilInstructionCollection code = body.Instructions;
		return new MutableBody(method, [.. code.Select(ReadStep)], [.. body.LocalVariables.Select(l => l.VariableType)],
			[.. body.ExceptionHandlers.Select(h => new MutableHandler(h.HandlerType, h.ExceptionType, Find(h.TryStart!), Find(h.TryEnd!), Find(h.HandlerStart!), Find(h.HandlerEnd!)))]);

		int Find(ICilLabel label)
		{
			int index = label is CilInstructionLabel { Instruction: { } instruction } ? FindInstruction(instruction) : code.GetIndexByOffset(label.Offset);
			return index < 0 ? code.Count : index;
		}

		// Two instructions that look the same are equal, but a label means only one of them.
		int FindInstruction(CilInstruction instruction)
		{
			for (int i = 0; i < code.Count; i++)
			{
				if (ReferenceEquals(code[i], instruction))
				{
					return i;
				}
			}
			return -1;
		}

		MutableStep ReadStep(CilInstruction instruction)
		{
			if (instruction.IsLdloc() || instruction.IsStloc() || instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
			{
				return new MutableStep(instruction.IsLdloc() ? CilOpCodes.Ldloc_S : instruction.IsStloc() ? CilOpCodes.Stloc_S : CilOpCodes.Ldloca_S, instruction.GetLocalVariable(body.LocalVariables).Index);
			}
			if (instruction.IsLdarg() || instruction.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S)
			{
				int index = instruction.OpCode.Code switch
				{
					CilCode.Ldarg_0 => 0,
					CilCode.Ldarg_1 => 1,
					CilCode.Ldarg_2 => 2,
					CilCode.Ldarg_3 => 3,
					_ => instruction.Operand is Parameter parameter ? parameter.MethodSignatureIndex : Convert.ToInt32(instruction.Operand, CultureInfo.InvariantCulture),
				};
				return new MutableStep(instruction.IsLdarg() ? CilOpCodes.Ldarg_S : CilOpCodes.Ldarga_S, index);
			}
			return new MutableStep(instruction.OpCode, instruction.Operand switch
			{
				ICilLabel label => Find(label),
				IEnumerable<ICilLabel> labels => labels.Select(Find).ToImmutableArray(),
				_ => instruction.Operand,
			});
		}
	}

	/// <summary>
	/// Creates the body again.
	/// </summary>
	/// <returns>The body, or null if a branch leads behind its end.</returns>
	public CilMethodBody? Write()
	{
		CilMethodBody body = new();
		foreach (TypeSignature local in Locals)
		{
			body.LocalVariables.Add(new CilLocalVariable(local));
		}
		ImmutableArray<CilInstruction> code = [.. Steps.Select(Create)];
		body.Instructions.AddRange(code);
		for (int i = 0; i < Steps.Length; i++)
		{
			if (Steps[i].Targets.Any(t => t < 0 || t >= code.Length))
			{
				return null;
			}
			if (Steps[i].IsBranch)
			{
				code[i].Operand = code[Steps[i].Targets[0]].CreateLabel();
			}
			else if (Steps[i].IsSwitch)
			{
				code[i].Operand = Steps[i].Targets.Select(t => (ICilLabel)code[t].CreateLabel()).ToList();
			}
		}
		body.Instructions.CalculateOffsets();
		foreach (MutableHandler handler in Handlers)
		{
			int[] borders = [handler.Start, handler.End, handler.HandlerStart, handler.HandlerEnd];
			if (borders.Any(b => b < 0 || b > code.Length))
			{
				return null;
			}
			CilExceptionHandler created = new();
			created.HandlerType = handler.Kind;
			created.ExceptionType = handler.Type;
			created.TryStart = GetLabel(handler.Start);
			created.TryEnd = GetLabel(handler.End);
			created.HandlerStart = GetLabel(handler.HandlerStart);
			created.HandlerEnd = GetLabel(handler.HandlerEnd);
			body.ExceptionHandlers.Add(created);
		}
		return body;

		ICilLabel GetLabel(int index)
		{
			return index == code.Length ? body.Instructions.EndLabel : code[index].CreateLabel();
		}

		CilInstruction Create(MutableStep step)
		{
			if (step.IsLocal)
			{
				return new CilInstruction(step.Code, body.LocalVariables[(int)step.Operand!]);
			}
			if (step.IsArgument)
			{
				int index = (int)step.Operand!;
				return (step.Code.Code, index) switch
				{
					(CilCode.Ldarg_S, 0) => new CilInstruction(CilOpCodes.Ldarg_0),
					(CilCode.Ldarg_S, 1) => new CilInstruction(CilOpCodes.Ldarg_1),
					(CilCode.Ldarg_S, 2) => new CilInstruction(CilOpCodes.Ldarg_2),
					(CilCode.Ldarg_S, 3) => new CilInstruction(CilOpCodes.Ldarg_3),
					_ => new CilInstruction(step.Code, Method.HasThis && index == 0 ? Method.Definition.Parameters.ThisParameter : Method.Definition.Parameters[Method.HasThis ? index - 1 : index]),
				};
			}
			// The labels come later, when all instructions exist.
			return new CilInstruction(step.Code, step.IsBranch || step.IsSwitch ? null : step.Operand);
		}
	}

	/// <summary>
	/// Puts other instructions in the place of some.
	/// </summary>
	/// <param name="start">The index of the first one.</param>
	/// <param name="count">Their number.</param>
	/// <param name="steps">The new ones.</param>
	public Mutant Replace(string description, int start, int count, params ReadOnlySpan<MutableStep> steps)
	{
		int change = steps.Length - count;
		int end = start + count;
		ImmutableArray<MutableStep> changed = [.. Steps[..start], .. steps, .. Steps[end..]];
		if (change == 0)
		{
			return new Mutant(description, this with { Steps = changed }, i => i);
		}
		Func<int, int> move = i => i >= end ? i + change : i > start ? start : i;
		return new Mutant(description, this with { Steps = [.. changed.Select(s => s.Move(move))], Handlers = [.. Handlers.Select(h => h.Move(move))] }, move);
	}

	public bool IsSameAs(MutableBody other)
	{
		return Steps.Length == other.Steps.Length && Handlers.SequenceEqual(other.Handlers) && Steps.Zip(other.Steps).All(p => p.First.IsSameAs(p.Second));
	}
}
