namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// Thrown when a compressed shader blob or one of its entries cannot be read.
/// </summary>
public sealed class ShaderBlobException : Exception
{
	/// <summary>
	/// Creates the exception with a message describing what could not be read.
	/// </summary>
	public ShaderBlobException(string message) : base(message)
	{
	}

	/// <summary>
	/// Creates the exception with a message and the exception that caused it.
	/// </summary>
	public ShaderBlobException(string message, Exception innerException) : base(message, innerException)
	{
	}
}
