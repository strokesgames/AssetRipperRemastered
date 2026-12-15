using AssetRipper.Assets.Generics;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.GpuProgramType;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedPlayerSubProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubProgram;

namespace AssetRipper.ShaderDecompiler.Programs;

/// <summary>
/// Finds the sub-programs of a pass that belong to one platform and groups them into keyword variants.
/// </summary>
/// <remarks>
/// From Unity 2021.2 the player sub-programs of every platform sit in the same lists, and their blob indices point into each platform's own blob,
/// so sub-programs are filtered by GPU program type. Vertex and fragment programs are paired by keyword set; a stage without an exact match uses
/// the sub-program with the largest keyword subset, which covers keywords that only affect one stage.
/// </remarks>
internal static class ShaderVariantCollector
{
	/// <summary>
	/// Collects the sub-programs and variants of <paramref name="pass"/>.
	/// </summary>
	/// <param name="shader">The parsed shader, for its keyword names.</param>
	/// <param name="pass">The pass.</param>
	/// <param name="platform">The selected platform.</param>
	/// <param name="version">The Unity version.</param>
	/// <param name="buildTarget">The build target, needed to resolve console program types.</param>
	/// <param name="blob">The platform blob, used to read keywords that are not in the serialized metadata. May be null.</param>
	public static ShaderPassPrograms Collect(ISerializedShader shader, ISerializedPass pass, GPUPlatform platform, UnityVersion version, BuildTarget buildTarget, ShaderPlatformBlob? blob)
	{
		Dictionary<int, string> nameTable = ShaderNameTable.Create(pass);
		List<ShaderSubProgramReference> subPrograms = [];
		foreach ((ISerializedProgram program, ShaderType stage) in pass.GetProgramsWithType())
		{
			AddSubPrograms(subPrograms, shader, program, stage, platform, version, buildTarget, nameTable);
		}
		Vulkan.VulkanStageExpander.AddCombinedStages(subPrograms, platform, blob, version);

		List<(ShaderSubProgramReference SubProgram, ShaderKeywordSet Keywords)> keyed = new(subPrograms.Count);
		foreach (ShaderSubProgramReference subProgram in subPrograms)
		{
			keyed.Add((subProgram, ResolveKeywords(subProgram, blob)));
		}

		return new ShaderPassPrograms(subPrograms, BuildVariants(keyed));
	}

	/// <summary>
	/// Groups sub-programs into variants by keyword set.
	/// </summary>
	public static List<ShaderPassVariant> BuildVariants(IReadOnlyList<(ShaderSubProgramReference SubProgram, ShaderKeywordSet Keywords)> subPrograms)
	{
		List<ShaderKeywordSet> keywordSets = [];
		HashSet<ShaderKeywordSet> seen = [];
		foreach ((ShaderSubProgramReference _, ShaderKeywordSet keywords) in subPrograms)
		{
			if (seen.Add(keywords))
			{
				keywordSets.Add(keywords);
			}
		}

		List<ShaderPassVariant> variants = new(keywordSets.Count);
		foreach (ShaderKeywordSet keywordSet in keywordSets)
		{
			ShaderPassVariant variant = new(keywordSet);
			Dictionary<ShaderType, (ShaderSubProgramReference SubProgram, int Score)> best = [];
			foreach ((ShaderSubProgramReference subProgram, ShaderKeywordSet keywords) in subPrograms)
			{
				if (!keywords.IsSubsetOf(keywordSet))
				{
					continue;
				}

				// An exact match always wins; otherwise the largest subset is the closest program for this stage.
				// Ties keep the first sub-program, which is the lowest tier.
				int score = keywords.Equals(keywordSet) ? int.MaxValue : keywords.Count;
				if (!best.TryGetValue(subProgram.Stage, out (ShaderSubProgramReference SubProgram, int Score) current) || score > current.Score)
				{
					best[subProgram.Stage] = (subProgram, score);
				}
			}
			foreach ((ShaderSubProgramReference SubProgram, int Score) choice in best.Values)
			{
				variant.SetStage(choice.SubProgram);
			}
			variants.Add(variant);
		}
		return variants;
	}

	private static void AddSubPrograms(List<ShaderSubProgramReference> result, ISerializedShader shader, ISerializedProgram program, ShaderType stage, GPUPlatform platform, UnityVersion version, BuildTarget buildTarget, Dictionary<int, string> nameTable)
	{
		HashSet<(uint, uint?)> seen = [];
		if (program.Has_PlayerSubPrograms())
		{
			for (int tier = 0; tier < program.PlayerSubPrograms.Count; tier++)
			{
				AssetList<SerializedPlayerSubProgram> list = program.PlayerSubPrograms[tier];
				IReadOnlyList<uint>? parameterIndices = null;
				if (program.Has_ParameterBlobIndices() && tier < program.ParameterBlobIndices.Count && program.ParameterBlobIndices[tier].Count == list.Count)
				{
					parameterIndices = program.ParameterBlobIndices[tier];
				}

				for (int i = 0; i < list.Count; i++)
				{
					ISerializedPlayerSubProgram subProgram = list[i];
					if (!TryGetProgramType(subProgram.GpuProgramType, true, out ShaderGpuProgramType programType) || !MatchesPlatform(programType, platform, buildTarget))
					{
						continue;
					}
					uint? parameterIndex = parameterIndices?[i];
					if (seen.Add((subProgram.BlobIndex, parameterIndex)))
					{
						IReadOnlyList<string>? keywords = ResolveKeywordIndices(shader, subProgram.KeywordIndices);
						result.Add(new ShaderSubProgramReference(stage, programType, subProgram.BlobIndex, parameterIndex, tier, keywords));
					}
				}
			}
		}
		else
		{
			bool is55 = ShaderGpuProgramTypeExtensions.GpuProgramType55Relevant(version);
			foreach (ISerializedSubProgram subProgram in program.SubPrograms)
			{
				if (!TryGetProgramType(subProgram.GpuProgramType, is55, out ShaderGpuProgramType programType) || !MatchesPlatform(programType, platform, buildTarget))
				{
					continue;
				}
				if (seen.Add((subProgram.BlobIndex, null)))
				{
					IReadOnlyList<string>? keywords = ResolveSubProgramKeywords(shader, subProgram, nameTable);
					IReadOnlyList<string>? localKeywords = ResolveLocalKeywords(subProgram, nameTable);
					result.Add(new ShaderSubProgramReference(stage, programType, subProgram.BlobIndex, null, subProgram.ShaderHardwareTier, keywords, localKeywords));
				}
			}
		}
	}

	private static IReadOnlyList<string>? ResolveSubProgramKeywords(ISerializedShader shader, ISerializedSubProgram subProgram, Dictionary<int, string> nameTable)
	{
		if (subProgram.Has_KeywordIndices())
		{
			return ResolveKeywordIndices(shader, subProgram.KeywordIndices);
		}
		if (subProgram.Has_GlobalKeywordIndices())
		{
			List<string> names = [];
			foreach (ushort index in subProgram.GlobalKeywordIndices)
			{
				if (!nameTable.TryGetValue(index, out string? name))
				{
					return null;
				}
				names.Add(name);
			}
			if (subProgram.Has_LocalKeywordIndices())
			{
				foreach (ushort index in subProgram.LocalKeywordIndices)
				{
					if (!nameTable.TryGetValue(index, out string? name))
					{
						return null;
					}
					names.Add(name);
				}
			}
			return names;
		}
		return null;
	}

	private static IReadOnlyList<string>? ResolveLocalKeywords(ISerializedSubProgram subProgram, Dictionary<int, string> nameTable)
	{
		if (!subProgram.Has_LocalKeywordIndices())
		{
			return null;
		}
		List<string> names = [];
		foreach (ushort index in subProgram.LocalKeywordIndices)
		{
			if (nameTable.TryGetValue(index, out string? name))
			{
				names.Add(name);
			}
		}
		return names;
	}

	private static IReadOnlyList<string>? ResolveKeywordIndices(ISerializedShader shader, IReadOnlyList<ushort> indices)
	{
		if (!shader.Has_KeywordNames())
		{
			return indices.Count == 0 ? [] : null;
		}
		List<string> names = new(indices.Count);
		foreach (ushort index in indices)
		{
			if (index >= shader.KeywordNames.Count)
			{
				return null;
			}
			names.Add(shader.KeywordNames[index].String);
		}
		return names;
	}

	private static ShaderKeywordSet ResolveKeywords(ShaderSubProgramReference subProgram, ShaderPlatformBlob? blob)
	{
		if (subProgram.Keywords is not null)
		{
			return new ShaderKeywordSet(subProgram.Keywords);
		}
		if (blob is not null)
		{
			try
			{
				ShaderSubProgramData data = blob.GetSubProgram(subProgram.BlobIndex);
				return new ShaderKeywordSet(data.GlobalKeywords.Concat(data.LocalKeywords));
			}
			catch (ShaderBlobException)
			{
				// The variant itself reports the read failure later; for grouping it counts as having no keywords.
			}
		}
		return ShaderKeywordSet.Empty;
	}

	private static bool TryGetProgramType(int rawType, bool is55, out ShaderGpuProgramType programType)
	{
		try
		{
			programType = is55
				? ((ShaderGpuProgramType55)rawType).ToGpuProgramType()
				: ((ShaderGpuProgramType53)rawType).ToGpuProgramType();
			return true;
		}
		catch (Exception)
		{
			// Program types newer than the enum (such as 33 in Unity 6) belong to platforms this decompiler does not handle.
			programType = ShaderGpuProgramType.Unknown;
			return false;
		}
	}

	private static bool MatchesPlatform(ShaderGpuProgramType programType, GPUPlatform platform, BuildTarget buildTarget)
	{
		try
		{
			return programType.ToGPUPlatform(buildTarget) == platform;
		}
		catch (NotSupportedException)
		{
			return false;
		}
	}
}
