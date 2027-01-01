using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using ICSharpCode.Decompiler.Metadata;
using System.Collections.Concurrent;

namespace AssetRipper.Export.Scripts;

/// <summary>
/// Treats a damaged assembly like a missing one when other scripts refer to it.
/// </summary>
/// <remarks>
/// The decompiler gives up a whole assembly when one of its references cannot be read. It can decompile it without the reference,
/// so one damaged library does not cost all scripts of the game.
/// </remarks>
public sealed class UnreadableReferences
{
	private static SkipStep Resolving { get; } = new("could not be read while other scripts were decompiled", "Scripts that use it may be incomplete.");

	private readonly ConcurrentDictionary<string, bool> names = new(StringComparer.Ordinal);

	/// <summary>
	/// Receives each damaged assembly once. When null, they are only logged.
	/// </summary>
	public SkipReport? Skipped { get; set; }

	/// <summary>
	/// Finds an assembly or a module that is referred to.
	/// </summary>
	/// <param name="name">The name of the assembly or the module.</param>
	/// <param name="resolve">Finds and reads it, or returns null if there is none with this name.</param>
	/// <returns>Null if there is none, or if it cannot be read.</returns>
	internal PEFile? Resolve(string name, Func<string, PEFile?> resolve)
	{
		if (names.ContainsKey(name))
		{
			return null;
		}
		try
		{
			return resolve(name);
		}
		catch (Exception exception) when (SkippableFailure.IsSkippable(exception))
		{
			// The decompiler asks on several threads.
			if (names.TryAdd(name, true))
			{
				(Skipped ?? new SkipReport(LogCategory.Export)).Add(new SkippedItem($"Assembly '{name}'", null, Resolving, exception.Message), exception);
			}
			return null;
		}
	}
}
