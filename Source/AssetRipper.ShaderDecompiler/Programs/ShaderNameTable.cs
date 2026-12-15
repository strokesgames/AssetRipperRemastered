using AssetRipper.SourceGenerated.Subclasses.SerializedPass;

namespace AssetRipper.ShaderDecompiler.Programs;

/// <summary>
/// Inverts a pass's name-to-index map so that serialized name indices can be resolved.
/// </summary>
internal static class ShaderNameTable
{
	/// <summary>
	/// Creates the index-to-name table of <paramref name="pass"/>.
	/// </summary>
	public static Dictionary<int, string> Create(ISerializedPass pass)
	{
		Dictionary<int, string> result = [];
		foreach ((Utf8String name, int index) in pass.NameIndices)
		{
			result.TryAdd(index, name.String);
		}
		return result;
	}
}
