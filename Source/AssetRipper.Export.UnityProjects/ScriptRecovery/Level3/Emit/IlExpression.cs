using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Some IL that computes one value, or that stores or calls something, together with everything it does on the way.
/// </summary>
/// <remarks>
/// The operands run first, from left to right. Then the instructions of the expression itself do, in this order: check
/// <see cref="Checked"/> for null, throw one of the exceptions in <see cref="Guards"/>, initialize <see cref="Initialized"/>, read
/// <see cref="Loads"/>, and cause <see cref="Effects"/>.
/// The scheduler compares this with the effects of the method before it accepts a statement.
/// </remarks>
internal sealed class IlExpression
{
	/// <summary>
	/// The expressions whose values are on the stack when the instructions run.
	/// </summary>
	public ImmutableArray<IlExpression> Operands { get; }

	/// <summary>
	/// The instructions behind the operands.
	/// </summary>
	public ImmutableArray<CilInstruction> Instructions { get; }

	/// <summary>
	/// The reference that the instructions check for null, or null if they check nothing.
	/// </summary>
	public Term? Checked { get; }

	/// <summary>
	/// The other exceptions that the instructions throw, in the order in which they check for them.
	/// </summary>
	public ImmutableArray<Guard> Guards { get; }

	/// <summary>
	/// The class whose static constructor the instructions run if necessary, or null.
	/// </summary>
	public ManagedType? Initialized { get; }

	/// <summary>
	/// The <see cref="TermKind.Load"/> terms whose values the instructions read from memory. There is one for each part of a structure.
	/// </summary>
	public ImmutableArray<Term> Loads { get; }

	/// <summary>
	/// What the instructions do besides that.
	/// </summary>
	public ImmutableArray<Effect> Effects { get; }

	/// <summary>
	/// The two values between which the operand decides, or nothing. Only the chosen one is computed.
	/// </summary>
	public ImmutableArray<IlExpression> Choices { get; }

	/// <summary>
	/// The instructions that compute another value if the one of the expression is null, or nothing.
	/// </summary>
	public ImmutableArray<CilInstruction> Replacement { get; private init; } = [];

	/// <summary>
	/// An expression without observable steps of its own.
	/// </summary>
	public IlExpression(ImmutableArray<IlExpression> operands, params ImmutableArray<CilInstruction> instructions)
		: this(operands, instructions, null, [], null, [], [], [])
	{
	}

	/// <summary>
	/// An expression with a single instruction that uses memory or has effects.
	/// </summary>
	public IlExpression(CilInstruction instruction, ImmutableArray<IlExpression> operands, Term? @checked, ManagedType? initialized, Term? loaded, params ImmutableArray<Effect> effects)
		: this(operands, [instruction], @checked, [], initialized, loaded is null ? [] : [loaded], effects, [])
	{
	}

	/// <summary>
	/// An expression with a single instruction that uses a location, which can be a structure.
	/// </summary>
	public IlExpression(CilInstruction instruction, ImmutableArray<IlExpression> operands, Term? @checked, ManagedType? initialized, ImmutableArray<Term> loads, params ImmutableArray<Effect> effects)
		: this(operands, [instruction], @checked, [], initialized, loads, effects, [])
	{
	}

	/// <summary>
	/// An expression with a single instruction that throws an exception under some conditions.
	/// </summary>
	public IlExpression(CilInstruction instruction, ImmutableArray<IlExpression> operands, Term? @checked, ImmutableArray<Guard> guards, ImmutableArray<Term> loads, params ImmutableArray<Effect> effects)
		: this(operands, [instruction], @checked, guards, null, loads, effects, [])
	{
	}

	private IlExpression(ImmutableArray<IlExpression> operands, ImmutableArray<CilInstruction> instructions, Term? @checked, ImmutableArray<Guard> guards, ManagedType? initialized, ImmutableArray<Term> loads, ImmutableArray<Effect> effects, ImmutableArray<IlExpression> choices)
	{
		Choices = choices;
		Guards = guards;
		Operands = operands;
		Instructions = instructions;
		Checked = @checked;
		Initialized = initialized;
		Loads = loads;
		Effects = effects;
	}

	/// <summary>
	/// The expression with an instruction behind it that has no observable steps, such as a conversion.
	/// </summary>
	public IlExpression Then(params ImmutableArray<CilInstruction> instructions)
	{
		return new IlExpression([this], instructions);
	}

	/// <summary>
	/// The expression with a prefix right before its own instructions.
	/// </summary>
	public IlExpression WithPrefix(CilInstruction prefix)
	{
		return new IlExpression(Operands, Instructions.Insert(0, prefix), Checked, Guards, Initialized, Loads, Effects, Choices);
	}

	/// <summary>
	/// The expression with an instruction behind it that has no operand.
	/// </summary>
	public IlExpression Then(CilOpCode opCode)
	{
		return Then(new CilInstruction(opCode));
	}

	/// <summary>
	/// Computes one of two values, which is what <c>?:</c> does.
	/// </summary>
	/// <param name="condition">The condition, as 0 or 1.</param>
	/// <param name="whenTrue">The value for 1. Neither of the two has an effect.</param>
	/// <param name="whenFalse">The value for 0.</param>
	public static IlExpression Choose(IlExpression condition, IlExpression whenTrue, IlExpression whenFalse)
	{
		return new IlExpression([condition], [], null, [], null, [], [], [whenTrue, whenFalse]);
	}

	/// <summary>
	/// The expression with a value that takes the place of null, which is what <c>??</c> does. Whatever the instructions do has to be a part of
	/// what the expression says about itself.
	/// </summary>
	public IlExpression OrElse(params ImmutableArray<CilInstruction> replacement)
	{
		return new IlExpression(Operands, Instructions, Checked, Guards, Initialized, Loads, Effects, Choices) { Replacement = replacement };
	}

	/// <summary>
	/// Adds all instructions to a body in the order in which they run.
	/// </summary>
	public void WriteTo(IlAssembler assembler)
	{
		foreach (IlExpression operand in Operands)
		{
			operand.WriteTo(assembler);
		}
		foreach (CilInstruction instruction in Instructions)
		{
			assembler.Add(instruction);
		}
		if (Choices is [IlExpression whenTrue, IlExpression whenFalse])
		{
			CilInstructionLabel otherwise = new();
			CilInstructionLabel end = new();
			assembler.Add(CilOpCodes.Brfalse, otherwise);
			whenTrue.WriteTo(assembler);
			assembler.Add(CilOpCodes.Br, end);
			assembler.Place(otherwise);
			whenFalse.WriteTo(assembler);
			assembler.Place(end);
		}
		if (!Replacement.IsEmpty)
		{
			CilInstructionLabel end = new();
			assembler.Add(CilOpCodes.Dup);
			assembler.Add(CilOpCodes.Brtrue, end);
			assembler.Add(CilOpCodes.Pop);
			foreach (CilInstruction instruction in Replacement)
			{
				assembler.Add(instruction);
			}
			assembler.Place(end);
		}
	}
}
