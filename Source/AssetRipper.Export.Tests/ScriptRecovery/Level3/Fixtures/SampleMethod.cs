using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// A method with everything the parts of the engine make of it: its machine code, its meaning and its IL.
/// </summary>
/// <remarks>
/// Each part can be tested against the hand-written result of the part before it.
/// </remarks>
internal sealed class SampleMethod
{
	private readonly Action<Assembler, SampleBinary> assemble;
	private readonly Func<TermFactory, EffectRecorder, Term?> lift;
	private readonly ImmutableArray<CilInstruction> instructions;
	private readonly ImmutableArray<int> emptyCalls;

	/// <summary>
	/// The method.
	/// </summary>
	public ManagedMethod Method { get; }

	/// <summary>
	/// Creates a sample.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="assemble">Writes the machine code for the platform of a binary.</param>
	/// <param name="lift">Records the effects of the method and returns its return value.</param>
	/// <param name="instructions">The IL that a generator should write, or IL that means the same.</param>
	/// <param name="emptyCalls">The indices of the calls that only the IL has.</param>
	public SampleMethod(ManagedMethod method, Action<Assembler, SampleBinary> assemble, Func<TermFactory, EffectRecorder, Term?> lift, ImmutableArray<CilInstruction> instructions, params ImmutableArray<int> emptyCalls)
	{
		Method = method;
		this.assemble = assemble;
		this.lift = lift;
		this.instructions = instructions;
		this.emptyCalls = emptyCalls;
	}

	/// <summary>
	/// Writes the machine code.
	/// </summary>
	public void Assemble(Assembler assembler, SampleBinary binary)
	{
		assemble(assembler, binary);
	}

	/// <summary>
	/// The meaning that the lifter should find.
	/// </summary>
	public LiftedMethod Lift(TermFactory terms)
	{
		ImmutableArray<Term> nonNull = EntryFacts.GetNonNull(Method, terms);
		ImmutableArray<ManagedType> initialized = EntryFacts.GetInitializedClasses(Method);
		EffectRecorder recorder = new(terms, 0, nonNull, initialized);
		Term? result = lift(terms, recorder);
		LiftedBlock block = new(0, 0, [], nonNull, initialized, [.. recorder.Effects], BlockExit.Return(result));
		return new LiftedMethod(Method, terms, [], [block]);
	}

	/// <summary>
	/// The body that the generator should write.
	/// </summary>
	public GeneratedBody Generate()
	{
		CilMethodBody body = new();
		foreach (CilInstruction instruction in instructions)
		{
			body.Instructions.Add(new CilInstruction(instruction.OpCode, instruction.Operand));
		}
		return new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], emptyCalls));
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Method.ToString();
	}
}
