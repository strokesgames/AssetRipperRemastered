namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// Thrown when DXBC data cannot be parsed or converted.
/// </summary>
public sealed class DxbcException : Exception
{
	/// <summary>
	/// Creates the exception.
	/// </summary>
	public DxbcException(string message) : base(message)
	{
	}
}
