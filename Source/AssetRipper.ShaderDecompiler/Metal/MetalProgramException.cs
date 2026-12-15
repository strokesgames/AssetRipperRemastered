namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Thrown when a Metal program cannot be read or translated.
/// </summary>
public sealed class MetalProgramException : Exception
{
	/// <summary>
	/// Creates the exception with a message describing the problem.
	/// </summary>
	public MetalProgramException(string message) : base(message)
	{
	}
}
