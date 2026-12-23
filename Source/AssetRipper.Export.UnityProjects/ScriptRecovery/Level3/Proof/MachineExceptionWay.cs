using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The way to a handler in the machine code.
/// </summary>
internal sealed class MachineExceptionWay : ExceptionWay
{
	/// <summary>
	/// The number of the block where the handler starts.
	/// </summary>
	public int Block { get; }

	/// <summary>
	/// The values of its parameters, in the terms of the block where the walk began.
	/// </summary>
	public ImmutableArray<Term> Arguments { get; }

	public MachineExceptionWay(int block, ImmutableArray<Term> arguments)
	{
		Block = block;
		Arguments = arguments;
	}

	/// <inheritdoc/>
	protected override bool IsSameAs(ExceptionWay other)
	{
		return other is MachineExceptionWay way && Block == way.Block && Arguments.SequenceEqual(way.Arguments);
	}
}
