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
	/// Whether the body was accepted.
	/// </summary>
	[MemberNotNullWhen(true, nameof(Body))]
	public bool IsRecovered => Body is not null;

	private RecoveryOutcome(GeneratedBody? body, ImmutableArray<CalleeEvidence> callees, StubReason reason, string? detail)
	{
		Body = body;
		Callees = callees;
		Reason = reason;
		Detail = detail;
	}

	/// <summary>
	/// A body the checker accepted.
	/// </summary>
	public static RecoveryOutcome Recovered(GeneratedBody body, ImmutableArray<CalleeEvidence> callees)
	{
		return new RecoveryOutcome(body, callees, default, null);
	}

	/// <summary>
	/// A method that stays a stub.
	/// </summary>
	public static RecoveryOutcome Stub(StubReason reason, string? detail)
	{
		return new RecoveryOutcome(null, [], reason, detail);
	}
}
