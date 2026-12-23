using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The result of comparing two lists of effects.
/// </summary>
/// <param name="Difference">The first difference, or null if both sides do the same.</param>
/// <param name="IsUnfinished">Whether the only difference is that the expected effects are over before the actual ones.</param>
/// <param name="Count">The number of expected effects, without those that do nothing on the path.</param>
/// <param name="HasThrown">Whether both sides do the same up to a null check that always fails on the path. Nothing happens behind it.</param>
internal readonly record struct EffectComparison(string? Difference, bool IsUnfinished, int Count, bool HasThrown = false)
{
	/// <summary>
	/// For the effects that both sides have, what happens on each side if one of them throws. A way that is null leaves the method.
	/// </summary>
	public IReadOnlyCollection<(ExceptionWay? Expected, ExceptionWay? Actual)> Ways { get; init; } = [];
}
