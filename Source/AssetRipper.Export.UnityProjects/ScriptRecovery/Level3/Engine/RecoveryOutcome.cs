using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The result of the engine for one method: either a proven body or a reason for a stub.
/// </summary>
/// <remarks>
/// Produced by <see cref="NativeBodyEngine"/>. A consumer attaches <see cref="Body"/> to the method with
/// <see cref="IGeneratedBodyImporter"/>, or keeps the stub and records <see cref="Reason"/>.
/// </remarks>
internal sealed class RecoveryOutcome
{
	/// <summary>
	/// The accepted body, or null for a stub.
	/// </summary>
	public GeneratedBody? Body { get; }

	/// <summary>
	/// How the methods were identified that the machine code calls directly, one entry per call. Empty for a stub.
	/// </summary>
	public ImmutableArray<CalleeEvidence> Callees { get; }

	/// <summary>
	/// Why there is no body. Only meaningful if <see cref="Body"/> is null.
	/// </summary>
	public StubReason Reason { get; }

	/// <summary>
	/// The detail of <see cref="Reason"/>, or null.
	/// </summary>
	public string? Detail { get; }

	/// <summary>
	/// What the machine code means, if that is known although there is no body. Another body can then be compared with it. Null means
	/// that nothing can be proven for the method.
	/// </summary>
	public LiftedMethod? Lifted { get; }

	/// <summary>
	/// Whether the body was accepted.
	/// </summary>
	[MemberNotNullWhen(true, nameof(Body))]
	public bool IsRecovered => Body is not null;

	/// <summary>
	/// Whether the body is generic and the machine code for all types is not understood. The body is right for every instance that the game
	/// names, and nothing is known about others.
	/// </summary>
	public bool IsForKnownInstances { get; private init; }

	private RecoveryOutcome(GeneratedBody? body, ImmutableArray<CalleeEvidence> callees, StubReason reason, string? detail, LiftedMethod? lifted)
	{
		Body = body;
		Callees = callees;
		Reason = reason;
		Detail = detail;
		Lifted = lifted;
	}

	/// <summary>
	/// A body the checker accepted.
	/// </summary>
	/// <param name="body">The body.</param>
	/// <param name="callees">See <see cref="Callees"/>.</param>
	/// <param name="isForKnownInstances">See <see cref="IsForKnownInstances"/>.</param>
	public static RecoveryOutcome Recovered(GeneratedBody body, ImmutableArray<CalleeEvidence> callees, bool isForKnownInstances = false)
	{
		return new RecoveryOutcome(body, callees, default, null, null) { IsForKnownInstances = isForKnownInstances };
	}

	/// <summary>
	/// A method that stays a stub.
	/// </summary>
	/// <param name="reason">The reason.</param>
	/// <param name="detail">The detail of the reason, or null.</param>
	/// <param name="lifted">What the machine code means, or null if that is not known.</param>
	public static RecoveryOutcome Stub(StubReason reason, string? detail, LiftedMethod? lifted = null)
	{
		return new RecoveryOutcome(null, [], reason, detail, lifted);
	}
}
