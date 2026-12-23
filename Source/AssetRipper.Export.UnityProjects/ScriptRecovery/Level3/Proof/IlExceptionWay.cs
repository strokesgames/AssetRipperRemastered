using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// What an exception finds in a body: the block around the instruction that throws, and everything that a handler can see.
/// </summary>
internal sealed class IlExceptionWay : ExceptionWay
{
	/// <summary>
	/// The number of the dispatch, see <see cref="IlRegions.GetDispatch"/>.
	/// </summary>
	public int Dispatch { get; }

	/// <summary>
	/// The values of the locals.
	/// </summary>
	public ImmutableArray<IlValue?> Locals { get; }

	/// <summary>
	/// The values of the arguments.
	/// </summary>
	public ImmutableArray<IlValue?> Arguments { get; }

	/// <summary>
	/// The handlers around the block that run, from the outside to the inside.
	/// </summary>
	public ImmutableArray<OpenHandler> Handlers { get; }

	public IlExceptionWay(int dispatch, ImmutableArray<IlValue?> locals, ImmutableArray<IlValue?> arguments, ImmutableArray<OpenHandler> handlers)
	{
		Dispatch = dispatch;
		Locals = locals;
		Arguments = arguments;
		Handlers = handlers;
	}

	/// <inheritdoc/>
	protected override bool IsSameAs(ExceptionWay other)
	{
		return other is IlExceptionWay way
			&& Dispatch == way.Dispatch
			&& Handlers.SequenceEqual(way.Handlers)
			&& Locals.SequenceEqual(way.Locals)
			&& Arguments.SequenceEqual(way.Arguments);
	}
}
