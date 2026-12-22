namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The result of checking a body that comes from somewhere else, for example from <see cref="NativeMethodRecovery"/>.
/// </summary>
/// <param name="IsProven">Whether the body certainly does the same as the machine code.</param>
/// <param name="Reason">Why it is not proven. Only meaningful if it is not.</param>
/// <param name="Detail">The detail of the reason, or null.</param>
internal sealed record BodyReview(bool IsProven, StubReason Reason, string? Detail)
{
	/// <summary>
	/// The review of a proven body.
	/// </summary>
	public static BodyReview Proven { get; } = new(true, default, null);

	/// <summary>
	/// The review of a body that must not stay.
	/// </summary>
	public static BodyReview Refused(StubReason reason, string? detail)
	{
		return new BodyReview(false, reason, detail);
	}
}
