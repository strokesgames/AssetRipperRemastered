namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The result of checking a body that comes from somewhere else, for example from <see cref="NativeMethodRecovery"/>.
/// </summary>
/// <param name="Verdict">Whether the body may stay.</param>
/// <param name="Reason">Why it is not proven. Only meaningful if it is not.</param>
/// <param name="Detail">The detail of the reason, or null.</param>
internal sealed record BodyReview(BodyVerdict Verdict, StubReason Reason = default, string? Detail = null)
{
	/// <summary>
	/// The review of a proven body.
	/// </summary>
	public static BodyReview Proven { get; } = new(BodyVerdict.Proven);
}
