using AssetRipper.Assets;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;

namespace AssetRipper.Export;

/// <summary>
/// Counts the collections of one export that threw an exception, and reports them once the export is over.
/// </summary>
/// <remarks>
/// A collection that only returns false is not counted: its exporter found nothing it could write, which is logged as a warning.
/// </remarks>
public sealed class CollectionFailures
{
	private static SkipStep Exporting { get; } = new("could not be exported", "Its file is missing in the export.");

	private readonly int attempted;
	private readonly SkipReport skipped;
	private Exception? first;

	/// <summary>
	/// Starts counting for one export.
	/// </summary>
	/// <param name="attempted">The number of collections the export tries to write.</param>
	/// <param name="skipped">Receives the collections that throw.</param>
	public CollectionFailures(int attempted, SkipReport skipped)
	{
		this.attempted = attempted;
		this.skipped = skipped;
	}

	/// <summary>
	/// The number of collections that threw.
	/// </summary>
	public int Count { get; private set; }

	/// <summary>
	/// Logs the exception of a collection and counts the collection.
	/// </summary>
	/// <param name="collectionName">The name of the collection that threw.</param>
	/// <param name="assets">The assets of the collection, of which the first one is named.</param>
	/// <param name="exception">The exception it threw.</param>
	public void Add(string collectionName, IEnumerable<IUnityObjectBase> assets, Exception exception)
	{
		IUnityObjectBase? mainAsset = GetFirst(assets);
		string name = mainAsset is null ? $"'{collectionName}'" : $"'{collectionName}', a file with {SkippedName.Of(mainAsset)},";
		skipped.Add(new SkippedItem(name, mainAsset is null ? null : SkippedName.OfFile(mainAsset), Exporting, exception.Message), exception);
		first ??= exception;
		Count++;
	}

	private static IUnityObjectBase? GetFirst(IEnumerable<IUnityObjectBase> assets)
	{
		try
		{
			return assets.FirstOrDefault();
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			return null;
		}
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
