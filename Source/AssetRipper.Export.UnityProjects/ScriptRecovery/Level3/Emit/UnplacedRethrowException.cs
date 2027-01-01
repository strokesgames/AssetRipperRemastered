using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Says that an exception goes on from a block that lies in no handler.
/// </summary>
/// <remarks>
/// IL can only pass an exception on from inside of a handler. Older versions of IL2CPP write a <c>finally</c> block once, and the plan
/// for them turns the <c>throw</c> behind it into the end of that block. If the same block is also reached on a way without an
/// exception, it belongs to no handler, and the plan does not fit the method. That says nothing about the method itself, so the engine
/// reports what its other attempts found.
/// </remarks>
internal sealed class UnplacedRethrowException : StubException
{
	/// <summary>
	/// The detail of the reason.
	/// </summary>
	public const string Text = "exception that goes on outside of a handler";

	public UnplacedRethrowException()
		: base(StubReason.ExceptionHandler, Text)
	{
	}

	/// <summary>
	/// Whether an attempt ended with this reason.
	/// </summary>
	public static bool IsReasonOf(RecoveryOutcome outcome)
	{
		return outcome is { IsRecovered: false, Reason: StubReason.ExceptionHandler, Detail: Text };
	}
}
