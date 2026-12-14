using AssetRipper.Import.Logging;
using AssetRipper.IO.Files.SerializedFiles;
using System.Runtime.CompilerServices;

namespace AssetRipper.Import.AssetCreation;

/// <summary>
/// Reports Unity 7 serialized files whose data component tables could not be interpreted, or were interpreted without having been verified.
/// </summary>
/// <remarks>
/// The reader keeps such bytes unchanged instead of guessing their layout (see <see cref="IO.Files.SerializedFiles.Parser.DataComponentMetadata"/>),
/// and the objects of the file still load. No generation 27 file has been examined, so the reader only interprets one when its bytes
/// match the layout of generation 26 or 28. This makes both visible in the log, once per file.
/// </remarks>
public static class DataComponentDiagnostics
{
	private static readonly ConditionalWeakTable<SerializedFile, object> ReportedFiles = new();
	private static readonly object Reported = new();

	/// <summary>
	/// Logs a warning the first time a file is seen whose data component tables could not be interpreted, or whose generation has not been verified.
	/// </summary>
	/// <returns>True if a warning was logged.</returns>
	public static bool ReportIfUnparsed(SerializedFile file)
	{
		bool unverified = file.Generation == FormatVersion.Unity7EarlyAlpha;
		if ((!file.DataComponents.IsUnparsed && !unverified) || !ReportedFiles.TryAdd(file, Reported))
		{
			return false;
		}
		if (file.DataComponents.IsUnparsed)
		{
			Logger.Warning(LogCategory.Import, $"{file.NameFixed} has {file.DataComponents.Describe(file.Generation)}. Its objects load, but its data component tables and user information were kept unread.");
		}
		else
		{
			string layout = file.DataComponents.HasCounts ? "generation 28" : "generation 26";
			Logger.Warning(LogCategory.Import, $"{file.NameFixed} uses serialized file generation 27, which has not been verified. Its metadata matched the {layout} layout and was read that way.");
		}
		return true;
	}
}
