namespace AssetRipper.ShaderDecompiler.Metal.Syntax;

/// <summary>
/// Thrown when MSL source cannot be tokenized or parsed.
/// </summary>
public sealed class MslSyntaxException : Exception
{
	/// <summary>
	/// Creates the exception with a message describing where parsing stopped.
	/// </summary>
	public MslSyntaxException(string message) : base(message)
	{
	}
}
