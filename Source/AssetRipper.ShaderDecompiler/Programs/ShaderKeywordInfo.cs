using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.ShaderDecompiler.Programs;

/// <summary>
/// The declaration order and scope (global or local) of the keywords of a pass.
/// </summary>
/// <remarks>
/// Unity 2021.2 and later keep every keyword of the shader in m_KeywordNames, in declaration order, with flags whose lowest
/// bit marks local keywords. Older versions number keywords through the pass name table and list local keywords
/// separately in each sub-program, or in the program blob.
/// </remarks>
internal sealed class ShaderKeywordInfo
{
	private const int LocalFlag = 1;

	private readonly Dictionary<string, int> order = new(StringComparer.Ordinal);
	private readonly HashSet<string> local = new(StringComparer.Ordinal);

	/// <summary>
	/// Collects the keyword information of a pass.
	/// </summary>
	public static ShaderKeywordInfo Create(ISerializedShader shader, ISerializedPass pass, ShaderPassPrograms programs, ShaderPlatformBlob? blob)
	{
		ShaderKeywordInfo info = new();
		if (shader.Has_KeywordNames())
		{
			for (int i = 0; i < shader.KeywordNames.Count; i++)
			{
				string name = shader.KeywordNames[i].String;
				info.order.TryAdd(name, i);
				if (shader.Has_KeywordFlags() && i < shader.KeywordFlags.Length && (shader.KeywordFlags[i] & LocalFlag) != 0)
				{
					info.local.Add(name);
				}
			}
		}
		else
		{
			foreach ((Utf8String name, int index) in pass.NameIndices)
			{
				info.order.TryAdd(name.String, index);
			}
		}

		foreach (ShaderSubProgramReference subProgram in programs.SubPrograms)
		{
			if (subProgram.LocalKeywords is not null)
			{
				info.local.UnionWith(subProgram.LocalKeywords);
			}
			else if (subProgram.Keywords is null && blob is not null)
			{
				try
				{
					info.local.UnionWith(blob.GetSubProgram(subProgram.BlobIndex).LocalKeywords);
				}
				catch (ShaderBlobException)
				{
					// The variant reports the read failure; its keywords count as global here.
				}
			}
		}
		return info;
	}

	/// <summary>
	/// The declaration position of a keyword, or <see cref="int.MaxValue"/> when unknown.
	/// </summary>
	public int GetOrder(string keyword)
	{
		return order.GetValueOrDefault(keyword, int.MaxValue);
	}

	/// <summary>
	/// Whether a keyword is local to the shader.
	/// </summary>
	public bool IsLocal(string keyword)
	{
		return local.Contains(keyword);
	}
}
