using AssetRipper.Import.Logging;
using AssetRipper.IO.Files.SerializedFiles;
using System.Runtime.CompilerServices;

namespace AssetRipper.Import.AssetCreation;

/// <summary>
/// Reports Unity 7 serialized files that contain data components.
/// </summary>
/// <remarks>
/// A data component is not in the component list of its GameObject. Only the file's owner table connects the two, and the export does not
/// use that table, so the connection would otherwise be lost without a trace.
/// </remarks>
public static class DataComponentDiagnostics
{
	private static readonly ConditionalWeakTable<SerializedFile, object> ReportedFiles = new();
	private static readonly object Reported = new();

	/// <summary>
	/// Logs a warning the first time a file with data components is seen.
	/// </summary>
	/// <returns>True if a warning was logged.</returns>
	public static bool ReportIfPresent(SerializedFile file)
	{
		int count = file.DataComponentOwners.Length;
		if (count == 0 || !ReportedFiles.TryAdd(file, Reported))
		{
			return false;
		}
		Logger.Warning(LogCategory.Import, $"{file.NameFixed} has {count} Unity 7 data components. They are not supported yet, so the exported GameObjects will not reference them.");
		return true;
	}
}
