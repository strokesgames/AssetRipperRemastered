using AsmResolver.DotNet;
using AssetRipper.Import.Skipping;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp.ProjectDecompiler;
using System.Runtime.ExceptionServices;

namespace AssetRipper.Export.Scripts;

/// <summary>
/// Handles the errors that the decompiler records instead of throwing them.
/// </summary>
/// <remarks>
/// The decompiler goes on after a script that it cannot decompile or write, and puts the error into the script if there is a file for it.
/// It does the same when the disk or the memory is full.
/// </remarks>
public static class RecordedDecompilerErrors
{
	/// <summary>
	/// Reports an assembly if the decompiler recorded errors for it.
	/// </summary>
	/// <param name="decompiler">The decompiler, right after it decompiled the assembly.</param>
	/// <param name="assembly">The assembly.</param>
	/// <param name="step">Describes the decompiling.</param>
	/// <param name="skipped">Receives the assembly once, with one of the errors.</param>
	/// <exception cref="Exception">One of the errors concerns more than one script, and ends the export.</exception>
	public static void Report(WholeProjectDecompiler decompiler, AssemblyDefinition assembly, SkipStep step, SkipReport skipped)
	{
		foreach (DecompilerException error in decompiler.Errors)
		{
			if (FindUnskippable(error) is { } unskippable)
			{
				ExceptionDispatchInfo.Throw(unskippable);
			}
		}

		// The scripts are decompiled in parallel, so the order of the errors differs from one export to the next.
		if (decompiler.Errors.OrderBy(error => error.Message, StringComparer.Ordinal).FirstOrDefault() is { } first)
		{
			string reason = first.InnerException is null ? first.Message : $"{first.Message}: {first.InnerException.Message}";
			if (decompiler.Errors.Count > 1)
			{
				reason = $"There are {decompiler.Errors.Count} errors. One of them is: {reason}";
			}
			skipped.Add(new SkippedItem(SkippedName.Of(assembly), null, step, reason), first);
		}
	}

	private static Exception? FindUnskippable(Exception error)
	{
		if (SkippableFailure.IsSkippable(error))
		{
			return null;
		}
		return error.InnerException is null ? error : FindUnskippable(error.InnerException) ?? error;
	}
}
