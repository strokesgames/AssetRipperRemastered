using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Says that a block has to end at a place where nothing else ends it, because exceptions behind it go another way or find other values.
/// </summary>
/// <remarks>
/// <see cref="MethodLifter"/> starts again with that knowledge. The method stays a stub if it does not help.
/// </remarks>
internal sealed class SeparationException : StubException
{
	/// <summary>
	/// The address at which a new block has to start.
	/// </summary>
	public ulong Address { get; }

	/// <summary>
	/// The variables that the block should find.
	/// </summary>
	public ImmutableArray<StackVariable> Variables { get; }

	/// <summary>
	/// Whether the block has to start behind the instruction at the address, and not with it.
	/// </summary>
	public bool IsBehind { get; init; }

	public SeparationException(ulong address, ImmutableArray<StackVariable> variables = default)
		: base(StubReason.ExceptionHandler, "block with different handlers")
	{
		Address = address;
		Variables = variables.IsDefault ? [] : variables;
	}
}
