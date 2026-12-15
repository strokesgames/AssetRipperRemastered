namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// Thrown when a DXIL program cannot be read or converted.
/// </summary>
internal sealed class DxilException : Exception
{
	/// <summary>
	/// Creates the exception.
	/// </summary>
	public DxilException(string message) : base(message)
	{
	}
}
