using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// What is known about the builds of the sample scripts, which have one small method for each kind of code and nothing else.
/// </summary>
/// <remarks>
/// Their namespace is <see cref="Namespace"/>. The other builds have the scripts of a small game.
/// </remarks>
internal static class SampleScripts
{
	/// <summary>
	/// The namespace of the sample scripts.
	/// </summary>
	public const string Namespace = "Truth";

	/// <summary>
	/// The number of recovered methods of each build. It may only grow.
	/// </summary>
	public static Dictionary<(string Version, bool IsWindows), int> ExpectedCounts { get; } = [];

	/// <summary>
	/// The bodies that are right although the comparison calls them different, each with the reason.
	/// </summary>
	public static Dictionary<string, string> KnownDifferences { get; } = new(StringComparer.Ordinal)
	{
		["System.Boolean Truth.Casts::HasWrite()"] = "Enum.HasFlag becomes a comparison of bits",
		["System.Void Truth.Divisions::DivisionUnused(System.Int32, System.Int32)"] = "the native compiler removes a division whose result nobody uses, and its exception with it",
	};

	/// <summary>
	/// The methods whose exception handler is not in the machine code of Android, with the reason why they are stubs.
	/// </summary>
	/// <remarks>
	/// Clang assumes that divisions never fail and removes the handler, so there the division itself stops the method.
	/// </remarks>
	public static Dictionary<string, StubReason> MethodsWithRemovedHandlers { get; } = new(StringComparer.Ordinal)
	{
		["Corpus.Core.MathUtil::SafeDivide"] = StubReason.UnprovenDivision,
		["Truth.Handlers::DivideSafely"] = StubReason.UnprovenDivision,
	};
}
