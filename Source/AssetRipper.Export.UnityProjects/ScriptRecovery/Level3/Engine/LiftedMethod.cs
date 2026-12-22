using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The complete meaning of the machine code of one method.
/// </summary>
/// <remarks>
/// <para>
/// Produced by <see cref="IMethodLifter"/>. Consumed by <see cref="IBodyGenerator"/>, which writes IL for it, and by
/// <see cref="IBodyChecker"/>, for which it is the specification: the checker never looks at the machine code again. Anything the
/// lifter leaves out is therefore lost, so it throws a <see cref="StubException"/> for what it does not understand and never skips it.
/// </para>
/// <para>
/// What the lifter does leave out on purpose is the work of the runtime that IL does not show: metadata initialization guards and
/// their barriers, garbage collector write barriers, the saving of registers, and stack protection.
/// </para>
/// <para>
/// The rules for the shape of the blocks are checked by <see cref="LiftedMethodValidator"/>.
/// </para>
/// </remarks>
internal sealed class LiftedMethod
{
	/// <summary>
	/// The method.
	/// </summary>
	public ManagedMethod Method { get; }

	/// <summary>
	/// The factory of all terms of the method. The planner, the IL evaluator and the checker keep using it.
	/// </summary>
	public TermFactory Terms { get; }

	/// <summary>
	/// The variables whose address is used.
	/// </summary>
	public ImmutableArray<FrameVariable> Variables { get; }

	/// <summary>
	/// The blocks. The first one is the entry, and every other one comes after at least one block that leads to it. A method
	/// without branches has exactly one.
	/// </summary>
	public ImmutableArray<LiftedBlock> Blocks { get; }

	/// <summary>
	/// The layout by which the structures in the terms are divided into leaves, or null if there are none.
	/// </summary>
	public ITypeLayout? Types { get; }

	public LiftedMethod(ManagedMethod method, TermFactory terms, ImmutableArray<FrameVariable> variables, ImmutableArray<LiftedBlock> blocks, ITypeLayout? types = null)
	{
		Types = types;
		Method = method;
		Terms = terms;
		Variables = variables;
		Blocks = blocks;
	}
}
