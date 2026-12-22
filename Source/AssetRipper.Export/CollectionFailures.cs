using AssetRipper.Import.Logging;

namespace AssetRipper.Export;

/// <summary>
/// Counts the collections of one export that threw an exception, and reports them once the export is over.
/// </summary>
/// <remarks>
/// A collection that only returns false is not counted: its exporter found nothing it could write, which is logged as a warning.
/// </remarks>
public sealed class CollectionFailures
{
	private readonly int attempted;
	private Exception? first;

	/// <summary>
	/// Starts counting for one export.
	/// </summary>
	/// <param name="attempted">The number of collections the export tries to write.</param>
	public CollectionFailures(int attempted)
	{
		this.attempted = attempted;
	}

	/// <summary>
	/// The number of collections that threw.
	/// </summary>
	public int Count { get; private set; }

	/// <summary>
	/// Logs the exception of a collection and counts the collection.
	/// </summary>
	/// <param name="collectionName">The name of the collection that threw.</param>
	/// <param name="exception">The exception it threw.</param>
	public void Add(string collectionName, Exception exception)
	{
		Logger.Error(LogCategory.ExportProgress, $"An exception was thrown while exporting '{collectionName}'", exception);
		first ??= exception;
		Count++;
	}

	/// <summary>
	/// Logs how many collections threw. Call it once, after the last collection.
	/// </summary>
	/// <exception cref="EveryCollectionFailedException">Every attempted collection threw, so the export wrote nothing.</exception>
	public void Finish()
	{
		if (first is null)
		{
			return;
		}
		string summary = Describe(Count, attempted);
		Logger.Warning(LogCategory.ExportProgress, $"{summary}; see the errors above.");
		if (Count == attempted)
		{
			throw new EveryCollectionFailedException($"{summary}. The first error was: {first.Message}", first);
		}
	}

	/// <summary>
	/// States how many collections threw, such as "3 of 120 collections could not be exported".
	/// </summary>
	public static string Describe(int failed, int attempted)
	{
		return $"{failed} of {attempted} collections could not be exported";
	}
}
