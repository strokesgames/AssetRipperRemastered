using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A value that differs between the ways into a block.
/// </summary>
/// <param name="Symbol">The term that stands for the value in the block.</param>
/// <param name="Source">A place that has the value on every way. There can be others with the same value.</param>
/// <param name="Low">The lowest bit of the value in that place.</param>
/// <param name="HasTypeConflict">Whether two ways bring values of different types, so that the number gets no type at all.</param>
internal sealed record BlockParameter(Term Symbol, StateLocation Source, int Low, bool HasTypeConflict)
{
	/// <summary>
	/// The value on a way into the block.
	/// </summary>
	public Term GetArgument(TermFactory terms, NativeState state)
	{
		return terms.Extract(Source.Read(terms, state), Low, Symbol.Width);
	}
}
