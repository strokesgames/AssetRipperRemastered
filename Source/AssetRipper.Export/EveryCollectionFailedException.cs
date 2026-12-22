namespace AssetRipper.Export;

/// <summary>
/// Thrown at the end of an export in which every attempted collection threw an exception.
/// </summary>
/// <remarks>
/// A single collection that throws does not end the export. When none could be written there is no result to finish, so the
/// caller has to see a failed export: a folder export reports it, and a package export keeps the package that already exists.
/// </remarks>
public sealed class EveryCollectionFailedException : Exception
{
	/// <summary>
	/// Creates the exception.
	/// </summary>
	/// <param name="message">How many collections failed, and why the first one did.</param>
	/// <param name="innerException">The exception of the first collection that threw.</param>
	public EveryCollectionFailedException(string message, Exception innerException) : base(message, innerException)
	{
	}
}
