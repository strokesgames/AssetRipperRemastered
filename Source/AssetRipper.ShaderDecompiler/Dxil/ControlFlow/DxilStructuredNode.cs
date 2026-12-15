using AssetRipper.ShaderDecompiler.Dxil.Llvm;

namespace AssetRipper.ShaderDecompiler.Dxil.ControlFlow;

/// <summary>
/// One node of the structured form of a function: blocks, edges, if/else, switch, loops and jumps.
/// </summary>
internal abstract class DxilStructuredNode
{
}

/// <summary>
/// The instructions of a basic block, without its phi nodes and terminator.
/// </summary>
/// <param name="block">The block.</param>
internal sealed class DxilBlockNode(LlvmBasicBlock block) : DxilStructuredNode
{
	/// <summary>
	/// The block.
	/// </summary>
	public LlvmBasicBlock Block { get; } = block;
}

/// <summary>
/// The control transfer along one edge: the copies into the phi nodes of the target.
/// </summary>
/// <param name="from">The source block.</param>
/// <param name="to">The target block.</param>
internal sealed class DxilEdgeNode(LlvmBasicBlock from, LlvmBasicBlock to) : DxilStructuredNode
{
	/// <summary>
	/// The source block.
	/// </summary>
	public LlvmBasicBlock From { get; } = from;

	/// <summary>
	/// The target block.
	/// </summary>
	public LlvmBasicBlock To { get; } = to;
}

/// <summary>
/// An if/else on the condition of a conditional branch.
/// </summary>
/// <param name="block">The block whose branch condition is tested.</param>
/// <param name="negate">Whether the then branch runs when the condition is false.</param>
internal sealed class DxilIfNode(LlvmBasicBlock block, bool negate) : DxilStructuredNode
{
	/// <summary>
	/// The block whose branch condition is tested.
	/// </summary>
	public LlvmBasicBlock Block { get; } = block;

	/// <summary>
	/// Whether the then branch runs when the condition is false.
	/// </summary>
	public bool Negate { get; } = negate;

	/// <summary>
	/// The then branch.
	/// </summary>
	public List<DxilStructuredNode> Then { get; } = [];

	/// <summary>
	/// The else branch, empty when there is none.
	/// </summary>
	public List<DxilStructuredNode> Else { get; } = [];
}

/// <summary>
/// A switch on the condition of a switch terminator.
/// </summary>
/// <param name="block">The block whose switch terminator is tested.</param>
internal sealed class DxilSwitchNode(LlvmBasicBlock block) : DxilStructuredNode
{
	/// <summary>
	/// The block whose switch terminator is tested.
	/// </summary>
	public LlvmBasicBlock Block { get; } = block;

	/// <summary>
	/// The cases: the case values (an empty list for the default case) and the body.
	/// </summary>
	public List<(List<LlvmValue> Values, bool IsDefault, List<DxilStructuredNode> Body)> Cases { get; } = [];
}

/// <summary>
/// An endless loop left through break, continue or return.
/// </summary>
/// <param name="header">The loop header.</param>
internal sealed class DxilLoopNode(LlvmBasicBlock header) : DxilStructuredNode
{
	/// <summary>
	/// The loop header.
	/// </summary>
	public LlvmBasicBlock Header { get; } = header;

	/// <summary>
	/// The loop body.
	/// </summary>
	public List<DxilStructuredNode> Body { get; } = [];
}

/// <summary>
/// A break, continue or return.
/// </summary>
/// <param name="kind">The kind of jump.</param>
internal sealed class DxilJumpNode(DxilJumpKind kind) : DxilStructuredNode
{
	/// <summary>
	/// The kind of jump.
	/// </summary>
	public DxilJumpKind Kind { get; } = kind;
}

/// <summary>
/// The kinds of <see cref="DxilJumpNode"/>.
/// </summary>
internal enum DxilJumpKind
{
	Break,
	Continue,
	Return,
}

/// <summary>
/// Sets the jump flag, which carries a break or continue out of the constructs between the jump and its loop.
/// </summary>
/// <param name="value">The value to set: the id of a pending jump, or zero once the jump is taken.</param>
internal sealed class DxilFlagNode(int value) : DxilStructuredNode
{
	/// <summary>
	/// The value to set: the id of a pending jump, or zero once the jump is taken.
	/// </summary>
	public int Value { get; } = value;
}

/// <summary>
/// Runs <see cref="Body"/> when the jump flag holds <see cref="Id"/>: placed after a switch or loop that a pending jump
/// left with a break, it takes the jump or passes it on to the next enclosing construct.
/// </summary>
/// <param name="id">The id of the pending jump.</param>
internal sealed class DxilFlagCheckNode(int id) : DxilStructuredNode
{
	/// <summary>
	/// The id of the pending jump.
	/// </summary>
	public int Id { get; } = id;

	/// <summary>
	/// The statements that take or pass on the jump.
	/// </summary>
	public List<DxilStructuredNode> Body { get; } = [];
}
