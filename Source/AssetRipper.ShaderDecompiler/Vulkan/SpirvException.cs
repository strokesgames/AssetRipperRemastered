namespace AssetRipper.ShaderDecompiler.Vulkan;

/// <summary>
/// Thrown when a Vulkan program, a SMOL-V stream or a SPIR-V module cannot be read or converted.
/// </summary>
public sealed class SpirvException : Exception
{
	/// <summary>
	/// Creates the exception with a message describing what could not be read or converted.
	/// </summary>
	public SpirvException(string message) : base(message)
	{
	}
}
