using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Mutation;

/// <summary>
/// An instruction that belongs to no body.
/// </summary>
/// <param name="Code">What it does. Locals and arguments always have the form with an operand.</param>
/// <param name="Operand">The number of a local or argument, the index of the target of a branch, those of a switch, or anything else as it is.</param>
internal readonly record struct MutableStep(CilOpCode Code, object? Operand)
{
	public bool IsLocal => Code.Code is CilCode.Ldloc_S or CilCode.Stloc_S or CilCode.Ldloca_S;

	public bool IsArgument => Code.Code is CilCode.Ldarg_S or CilCode.Ldarga_S;

	public bool IsBranch => Code.OperandType is CilOperandType.InlineBrTarget or CilOperandType.ShortInlineBrTarget;

	public bool IsSwitch => Code.OperandType is CilOperandType.InlineSwitch;

	/// <summary>
	/// The indices to which it can jump.
	/// </summary>
	public ImmutableArray<int> Targets => IsBranch ? [(int)Operand!] : IsSwitch ? (ImmutableArray<int>)Operand! : [];

	/// <summary>
	/// The same instruction after others were moved.
	/// </summary>
	public MutableStep Move(Func<int, int> move)
	{
		return IsBranch ? this with { Operand = move((int)Operand!) } : IsSwitch ? this with { Operand = Targets.Select(move).ToImmutableArray() } : this;
	}

	public bool IsSameAs(MutableStep other)
	{
		return Code == other.Code && (IsSwitch ? Targets.SequenceEqual(other.Targets) : Equals(Operand, other.Operand));
	}

	public override string ToString()
	{
		string operand = Operand switch
		{
			null => "",
			ImmutableArray<int> targets => $" {string.Join(",", targets)}",
			ITypeDescriptor type => $" {type.FullName}",
			IMemberDescriptor member => $" {member.DeclaringType?.Name}.{member.Name}",
			_ => $" {Operand}",
		};
		return Code.Mnemonic + operand;
	}
}
