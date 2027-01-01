using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The end of a block.
/// </summary>
internal sealed class BlockExit
{
	/// <inheritdoc cref="BlockExitKind"/>
	public BlockExitKind Kind { get; }

	/// <summary>
	/// The return value, the exception, the condition or the number to switch on. Null for a jump and for a return without a value.
	/// </summary>
	public Term? Value { get; }

	/// <summary>
	/// Where control goes. Empty if it leaves the method.
	/// </summary>
	public ImmutableArray<BlockEdge> Edges { get; }

	/// <summary>
	/// Whether the code that throws an exception does not say which method does it.
	/// </summary>
	/// <remarks>
	/// Older versions of IL2CPP have only one function for <c>throw</c> and for an exception that goes on behind a <c>finally</c> block. It
	/// gets the method that throws, and in the second case there is none.
	/// </remarks>
	public bool HasNoSource { get; private init; }

	private BlockExit(BlockExitKind kind, Term? value, ImmutableArray<BlockEdge> edges)
	{
		Kind = kind;
		Value = value;
		Edges = edges;
	}

	/// <summary>
	/// Returns from the method.
	/// </summary>
	/// <param name="value">
	/// The value, cut down to the width of the return type because the rest of the register has no meaning, or null.
	/// </param>
	public static BlockExit Return(Term? value)
	{
		return new BlockExit(BlockExitKind.Return, value, []);
	}

	/// <summary>
	/// Throws an exception object.
	/// </summary>
	/// <param name="exception">The object.</param>
	/// <param name="hasNoSource">The value of <see cref="HasNoSource"/>.</param>
	public static BlockExit Throw(Term exception, bool hasNoSource = false)
	{
		return new BlockExit(BlockExitKind.Throw, exception, []) { HasNoSource = hasNoSource };
	}

	/// <summary>
	/// Passes on an exception object that was caught before.
	/// </summary>
	/// <param name="exception">The object. Only a plan for a body can leave it out, because IL does not name it either.</param>
	public static BlockExit Rethrow(Term? exception)
	{
		return new BlockExit(BlockExitKind.Rethrow, exception, []);
	}

	/// <summary>
	/// Continues at another block.
	/// </summary>
	public static BlockExit Jump(BlockEdge edge)
	{
		return new BlockExit(BlockExitKind.Jump, null, [edge]);
	}

	/// <summary>
	/// Continues at one of two blocks.
	/// </summary>
	public static BlockExit Branch(Term condition, BlockEdge whenTrue, BlockEdge whenFalse)
	{
		return new BlockExit(BlockExitKind.Branch, condition, [whenTrue, whenFalse]);
	}

	/// <summary>
	/// Continues at one of several blocks.
	/// </summary>
	public static BlockExit Switch(Term index, ImmutableArray<BlockEdge> cases, BlockEdge otherwise)
	{
		return new BlockExit(BlockExitKind.Switch, index, [.. cases, otherwise]);
	}
}
