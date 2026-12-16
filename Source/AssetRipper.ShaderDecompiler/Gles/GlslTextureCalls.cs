using AssetRipper.ShaderDecompiler.Hlsl;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Translates GLSL texture functions to Direct3D 11 texture object methods.
/// </summary>
/// <remarks>
/// <para>
/// A GLSL sampler combines a texture and its sampling state. The output declares the texture under the sampler's name and samples it
/// with <c>sampler&lt;name&gt;</c>, the texture's own sampler in Unity's naming rules. Depth comparisons use
/// <see cref="ComparisonSamplerName"/>; Unity's GLSL names their sampler <c>hlslcc_zcmp&lt;texture&gt;</c>, which is mapped back to the texture.
/// </para>
/// <para>
/// GLSL texture() in a vertex shader samples mip 0; Direct3D has no implicit derivatives there, so it becomes SampleLevel with 0.
/// </para>
/// </remarks>
internal sealed class GlslTextureCalls
{
	/// <summary>
	/// The sampler used for depth comparisons: bilinear with clamping, as Unity uses for shadow maps.
	/// </summary>
	public const string ComparisonSamplerName = "sampler_LinearClampCompare";

	/// <summary>
	/// The prefix Unity's GLSL gives a comparison sampler of a texture.
	/// </summary>
	public const string ComparisonPrefix = "hlslcc_zcmp";

	/// <summary>
	/// What HLSLcc puts between the texture and the sampler state in the name of a combined sampler for a texture sampled with
	/// a sampler state of its own, such as an inline sampler: <c>_MainTexTEX_with_SMPsampler_linear_clamp</c>.
	/// </summary>
	public const string CombinedSeparator = "TEX_with_SMP";

	private static readonly HashSet<string> Functions = new(
	[
		"texture", "textureLod", "textureOffset", "textureLodOffset", "textureGrad", "textureGradOffset",
		"textureProj", "textureProjLod", "textureProjOffset", "textureProjLodOffset", "textureProjGrad",
		"texelFetch", "texelFetchOffset", "textureSize", "textureGather", "textureGatherOffset",
		"texture2D", "texture2DLod", "texture2DLodEXT", "texture2DProj", "texture2DProjLod", "texture2DProjLodEXT", "texture2DGradEXT",
		"textureCube", "textureCubeLod", "textureCubeLodEXT", "textureCubeGradEXT", "texture3D", "texture3DLod", "shadow2DEXT", "shadow2D",
	], StringComparer.Ordinal);

	private readonly GlesTranslationContext context;

	/// <summary>
	/// The sampler state of the call being translated when its sampler variable names one, see <see cref="CombinedSeparator"/>.
	/// </summary>
	private string? inlineSampler;

	/// <summary>
	/// Creates the translator for one stage.
	/// </summary>
	public GlslTextureCalls(GlesTranslationContext context)
	{
		this.context = context;
	}

	/// <summary>
	/// Whether <paramref name="name"/> is a texture function this class translates.
	/// </summary>
	public static bool IsTextureFunction(string name)
	{
		return Functions.Contains(name);
	}

	/// <summary>
	/// The texture a GLSL sampler variable samples: the name itself, or the name without the comparison sampler prefix.
	/// </summary>
	public static string GetTextureName(string samplerName)
	{
		int separator = samplerName.IndexOf(CombinedSeparator, StringComparison.Ordinal);
		if (separator > 0 && separator + CombinedSeparator.Length < samplerName.Length)
		{
			return samplerName[..separator];
		}
		return samplerName.StartsWith(ComparisonPrefix, StringComparison.Ordinal) && samplerName.Length > ComparisonPrefix.Length
			? samplerName[ComparisonPrefix.Length..]
			: samplerName;
	}

	/// <summary>
	/// The sampler state a GLSL sampler variable samples with: the one its name gives (see <see cref="CombinedSeparator"/>), or
	/// the one Unity binds for its texture.
	/// </summary>
	public static string GetVariableSamplerName(string samplerName)
	{
		int separator = samplerName.IndexOf(CombinedSeparator, StringComparison.Ordinal);
		if (separator > 0 && separator + CombinedSeparator.Length < samplerName.Length)
		{
			return samplerName[(separator + CombinedSeparator.Length)..];
		}
		return GetSamplerName(GetTextureName(samplerName));
	}

	/// <summary>
	/// The sampler state Unity binds for regular sampling of <paramref name="textureName"/>.
	/// </summary>
	public static string GetSamplerName(string textureName)
	{
		return $"sampler{textureName}";
	}

	/// <summary>
	/// Translates a texture function call.
	/// </summary>
	/// <param name="name">The GLSL function name.</param>
	/// <param name="sampler">The sampler variable.</param>
	/// <param name="arguments">The translated arguments after the sampler.</param>
	/// <param name="sources">The GLSL arguments after the sampler, used to recognize constant values.</param>
	/// <param name="element">For a sampler array, the HLSL index of the element, which Direct3D 11 needs as a literal.</param>
	public HlslExpression Translate(string name, GlslSymbol sampler, IReadOnlyList<HlslExpression> arguments, IReadOnlyList<GlslExpression> sources, string? element = null)
	{
		GlslSamplerInfo info = sampler.Type.Sampler ?? throw new GlslTranslationException($"{name} needs a sampler, not {sampler.Type}.");
		if (sampler.Type.IsArray != element is not null)
		{
			throw new GlslTranslationException(sampler.Type.IsArray ? $"The sampler array {sampler.Name} is used without an index." : $"{sampler.Name} is not an array.");
		}
		// An array element is sampled with the sampler state of the whole array, which Unity names after the array.
		string texture = element is null ? sampler.Hlsl : $"{sampler.Hlsl}[{element}]";
		if (info.IsMultisampled || info.IsCube && info.CoordinateSize > 3)
		{
			// Multisampled textures without a sample count and cube map arrays need Shader Model 4.1.
			context.NeedsShaderModel5 = true;
		}
		// Vertex programs and compute kernels have no derivatives, so their samples take an explicit level.
		bool vertex = context.Stage is GlesShaderStage.Vertex or GlesShaderStage.Compute;
		inlineSampler = sampler.SamplerName is { } named && !string.Equals(named, GetSamplerName(ArrayName(texture)), StringComparison.Ordinal) ? named : null;
		GlslType sampleType = info.IsShadow ? GlslType.Float : GlslType.Vector(info.ResultBase, 4);
		GlslType fetchType = GlslType.Vector(info.ResultBase, 4);

		switch (name)
		{
			case "texture":
			case "texture2D":
			case "textureCube":
			case "texture3D":
			case "shadow2DEXT":
			case "shadow2D":
				Require(name, arguments, 1, 2);
				return Sample(texture, info, arguments[0], arguments.Count > 1 ? arguments[1] : null, null, vertex, sampleType);
			case "textureOffset":
				Require(name, arguments, 2, 3);
				return Sample(texture, info, arguments[0], arguments.Count > 2 ? arguments[2] : null, arguments[1], vertex, sampleType);
			case "textureLod":
			case "texture2DLod":
			case "texture2DLodEXT":
			case "textureCubeLod":
			case "textureCubeLodEXT":
			case "texture3DLod":
				Require(name, arguments, 2, 2);
				return SampleLevel(texture, info, arguments[0], arguments[1], sources[1], null, sampleType);
			case "textureLodOffset":
				Require(name, arguments, 3, 3);
				return SampleLevel(texture, info, arguments[0], arguments[1], sources[1], arguments[2], sampleType);
			case "textureGrad":
			case "texture2DGradEXT":
			case "textureCubeGradEXT":
				Require(name, arguments, 3, 3);
				return SampleGrad(texture, info, arguments[0], arguments[1], arguments[2], null, sampleType);
			case "textureGradOffset":
				Require(name, arguments, 4, 4);
				return SampleGrad(texture, info, arguments[0], arguments[1], arguments[2], arguments[3], sampleType);
			case "textureProj":
			case "texture2DProj":
				Require(name, arguments, 1, 2);
				return Sample(texture, info, Project(info, arguments[0]), arguments.Count > 1 ? arguments[1] : null, null, vertex, sampleType);
			case "textureProjOffset":
				Require(name, arguments, 2, 3);
				return Sample(texture, info, Project(info, arguments[0]), arguments.Count > 2 ? arguments[2] : null, arguments[1], vertex, sampleType);
			case "textureProjLod":
			case "texture2DProjLod":
			case "texture2DProjLodEXT":
				Require(name, arguments, 2, 2);
				return SampleLevel(texture, info, Project(info, arguments[0]), arguments[1], sources[1], null, sampleType);
			case "textureProjLodOffset":
				Require(name, arguments, 3, 3);
				return SampleLevel(texture, info, Project(info, arguments[0]), arguments[1], sources[1], arguments[2], sampleType);
			case "textureProjGrad":
				Require(name, arguments, 3, 3);
				return SampleGrad(texture, info, Project(info, arguments[0]), arguments[1], arguments[2], null, sampleType);
			case "texelFetch":
				Require(name, arguments, 1, 2);
				return Fetch(texture, info, arguments[0], arguments.Count > 1 ? arguments[1] : null, null, fetchType);
			case "texelFetchOffset":
				Require(name, arguments, 3, 3);
				return Fetch(texture, info, arguments[0], arguments[1], arguments[2], fetchType);
			case "textureSize":
				return Size(texture, info, arguments);
			case "textureGather":
				Require(name, arguments, 1, 2);
				return Gather(texture, info, arguments[0], arguments.Count > 1 ? arguments[1] : null, arguments.Count > 1 ? sources[1] : null, null);
			case "textureGatherOffset":
				Require(name, arguments, 2, 3);
				return Gather(texture, info, arguments[0], arguments.Count > 2 ? arguments[2] : null, arguments.Count > 2 ? sources[2] : null, arguments[1]);
		}
		throw new GlslTranslationException($"The texture function {name} has no HLSL translation.");
	}

	private static void Require(string name, IReadOnlyList<HlslExpression> arguments, int minimum, int maximum)
	{
		if (arguments.Count < minimum || arguments.Count > maximum)
		{
			throw new GlslTranslationException($"{name} has {arguments.Count + 1} arguments.");
		}
	}

	private HlslExpression Sample(string texture, GlslSamplerInfo info, HlslExpression coordinate, HlslExpression? bias, HlslExpression? offset, bool vertex, GlslType type)
	{
		CheckSampling(info);
		string suffix = offset is null ? string.Empty : $", {offset.Value.At(HlslPrecedence.Assignment)}";
		if (info.IsShadow)
		{
			(string uv, string reference) = SplitReference(info, coordinate, bias);
			string method = vertex ? "SampleCmpLevelZero" : "SampleCmp";
			return HlslExpression.Primary($"{texture}.{method}({UseComparison(texture)}, {uv}, {reference}{suffix})", type);
		}
		string sampler = UseSampler(texture);
		if (vertex)
		{
			if (bias is not null)
			{
				context.AddIssue("A texture bias in a vertex shader is ignored.");
			}
			return Unpack(texture, $"{texture}.SampleLevel({sampler}, {coordinate.At(HlslPrecedence.Assignment)}, 0{suffix})", type);
		}
		if (bias is not null)
		{
			return Unpack(texture, $"{texture}.SampleBias({sampler}, {coordinate.At(HlslPrecedence.Assignment)}, {bias.Value.At(HlslPrecedence.Assignment)}{suffix})", type);
		}
		return Unpack(texture, $"{texture}.Sample({sampler}, {coordinate.At(HlslPrecedence.Assignment)}{suffix})", type);
	}

	private HlslExpression SampleLevel(string texture, GlslSamplerInfo info, HlslExpression coordinate, HlslExpression level, GlslExpression levelSource, HlslExpression? offset, GlslType type)
	{
		CheckSampling(info);
		string suffix = offset is null ? string.Empty : $", {offset.Value.At(HlslPrecedence.Assignment)}";
		if (info.IsShadow)
		{
			if (!IsZero(levelSource))
			{
				context.AddIssue("A depth comparison at a mip level other than 0 samples mip 0.");
			}
			(string uv, string reference) = SplitReference(info, coordinate, null);
			return HlslExpression.Primary($"{texture}.SampleCmpLevelZero({UseComparison(texture)}, {uv}, {reference}{suffix})", type);
		}
		return Unpack(texture, $"{texture}.SampleLevel({UseSampler(texture)}, {coordinate.At(HlslPrecedence.Assignment)}, {level.At(HlslPrecedence.Assignment)}{suffix})", type);
	}

	private HlslExpression SampleGrad(string texture, GlslSamplerInfo info, HlslExpression coordinate, HlslExpression ddx, HlslExpression ddy, HlslExpression? offset, GlslType type)
	{
		CheckSampling(info);
		string suffix = offset is null ? string.Empty : $", {offset.Value.At(HlslPrecedence.Assignment)}";
		if (info.IsShadow)
		{
			context.AddIssue("Direct3D 11 has no depth comparison with gradients; the comparison uses mip 0.");
			(string uv, string reference) = SplitReference(info, coordinate, null);
			return HlslExpression.Primary($"{texture}.SampleCmpLevelZero({UseComparison(texture)}, {uv}, {reference}{suffix})", type);
		}
		return Unpack(texture, $"{texture}.SampleGrad({UseSampler(texture)}, {coordinate.At(HlslPrecedence.Assignment)}, {ddx.At(HlslPrecedence.Assignment)}, {ddy.At(HlslPrecedence.Assignment)}{suffix})", type);
	}

	private static HlslExpression Fetch(string texture, GlslSamplerInfo info, HlslExpression coordinate, HlslExpression? levelOrSample, HlslExpression? offset, GlslType type)
	{
		if (info.IsCube)
		{
			throw new GlslTranslationException("texelFetch on a cube map is not valid.");
		}
		string suffix = offset is null ? string.Empty : $", {offset.Value.At(HlslPrecedence.Assignment)}";
		if (info.IsBuffer)
		{
			return HlslExpression.Primary($"{texture}.Load({coordinate.At(HlslPrecedence.Assignment)})", type);
		}
		if (levelOrSample is null)
		{
			throw new GlslTranslationException("texelFetch needs a mip level or sample index.");
		}
		if (info.IsMultisampled)
		{
			return HlslExpression.Primary($"{texture}.Load({coordinate.At(HlslPrecedence.Assignment)}, {levelOrSample.Value.At(HlslPrecedence.Assignment)}{suffix})", type);
		}
		string location = string.Create(CultureInfo.InvariantCulture, $"int{info.LoadSize + 1}({coordinate.At(HlslPrecedence.Assignment)}, {levelOrSample.Value.At(HlslPrecedence.Assignment)})");
		return HlslExpression.Primary($"{texture}.Load({location}{suffix})", type);
	}

	private HlslExpression Size(string texture, GlslSamplerInfo info, IReadOnlyList<HlslExpression> arguments)
	{
		context.RequireHelper($"textureSize:{info.HlslType}", GlesHelperFunctions.TextureSize(info));
		GlslType type = GlslType.Vector(GlslBaseType.Int, info.SizeComponents);
		bool hasLevels = !info.IsMultisampled && !info.IsBuffer;
		if (hasLevels)
		{
			string level = arguments.Count > 0 ? arguments[0].At(HlslPrecedence.Assignment) : "0";
			return HlslExpression.Primary($"{GlesHelperFunctions.TextureSizeName}({texture}, {level})", type);
		}
		return HlslExpression.Primary($"{GlesHelperFunctions.TextureSizeName}({texture})", type);
	}

	private HlslExpression Gather(string texture, GlslSamplerInfo info, HlslExpression coordinate, HlslExpression? componentOrReference, GlslExpression? source, HlslExpression? offset)
	{
		CheckSampling(info);
		context.NeedsShaderModel5 = true;
		string suffix = offset is null ? string.Empty : $", {offset.Value.At(HlslPrecedence.Assignment)}";
		if (info.IsShadow)
		{
			if (componentOrReference is null)
			{
				throw new GlslTranslationException("textureGather on a shadow sampler needs a reference value.");
			}
			return HlslExpression.Primary($"{texture}.GatherCmp({UseComparison(texture)}, {coordinate.At(HlslPrecedence.Assignment)}, {componentOrReference.Value.At(HlslPrecedence.Assignment)}{suffix})", GlslType.Vector(GlslBaseType.Float, 4));
		}
		long component = 0;
		if (source is not null && !GlslExpressionTranslator.TryEvaluateConstant(source, out component))
		{
			throw new GlslTranslationException("textureGather needs a constant component.");
		}
		string method = component switch
		{
			1 => "GatherGreen",
			2 => "GatherBlue",
			3 => "GatherAlpha",
			_ => "GatherRed",
		};
		return HlslExpression.Primary($"{texture}.{method}({UseSampler(texture)}, {coordinate.At(HlslPrecedence.Assignment)}{suffix})", GlslType.Vector(info.ResultBase, 4));
	}

	/// <summary>
	/// textureProj divides the coordinate by its last component.
	/// </summary>
	private static HlslExpression Project(GlslSamplerInfo info, HlslExpression coordinate)
	{
		int size = coordinate.Type.Rows;
		string q = "xyzw"[size - 1].ToString();
		int used = info.IsShadow ? info.CoordinateSize + 1 : info.CoordinateSize;
		string swizzle = "xyzw"[..used];
		string value = $"{coordinate.At(HlslPrecedence.Postfix)}.{swizzle} / {coordinate.At(HlslPrecedence.Postfix)}.{q}";
		return new HlslExpression(value, HlslPrecedence.Multiplicative, GlslType.Vector(GlslBaseType.Float, used));
	}

	/// <summary>
	/// Splits a shadow coordinate into the texture coordinate and the depth reference, which GLSL stores in the next component
	/// (or, for cube arrays, in the next argument).
	/// </summary>
	private static (string Coordinate, string Reference) SplitReference(GlslSamplerInfo info, HlslExpression coordinate, HlslExpression? extra)
	{
		string target = coordinate.At(HlslPrecedence.Postfix);
		string uv = $"{target}.{"xyzw"[..info.CoordinateSize]}";
		if (info.CoordinateSize >= 4)
		{
			if (extra is null)
			{
				throw new GlslTranslationException("A cube array depth comparison needs a reference argument.");
			}
			return (uv, extra.Value.At(HlslPrecedence.Assignment));
		}
		return (uv, $"{target}.{"xyzw"[info.CoordinateSize]}");
	}

	private static void CheckSampling(GlslSamplerInfo info)
	{
		if (info.IsMultisampled || info.IsBuffer)
		{
			throw new GlslTranslationException($"{info.HlslTexture} cannot be sampled, only fetched.");
		}
	}

	private static bool IsZero(GlslExpression expression)
	{
		return expression is GlslLiteralExpression literal && double.TryParse(literal.Text.TrimEnd('f', 'F', 'u', 'U'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value == 0;
	}

	/// <summary>
	/// A sample of a normal map goes through a helper of <see cref="NormalMapSamples"/>; other samples stay as they are.
	/// </summary>
	private HlslExpression Unpack(string texture, string sample, GlslType type)
	{
		if (!context.NormalMapTextures.Contains(ArrayName(texture)))
		{
			return HlslExpression.Primary(sample, type);
		}
		(string name, string helper) = context.MobileNormalMaps
			? (NormalMapSamples.MobileName, NormalMapSamples.Mobile)
			: (NormalMapSamples.RgbName, NormalMapSamples.Rgb);
		context.RequireHelper(name, helper);
		return HlslExpression.Primary($"{name}({sample})", type);
	}

	private string UseSampler(string texture)
	{
		if (inlineSampler is not null)
		{
			context.InlineSamplers.Add(inlineSampler);
			return inlineSampler;
		}
		context.SampledTextures.Add(ArrayName(texture));
		return GetSamplerName(ArrayName(texture));
	}

	private string UseComparison(string texture)
	{
		context.ComparedTextures.Add(ArrayName(texture));
		return ComparisonSamplerName;
	}

	/// <summary>
	/// The texture name of a texture or of an element of a texture array, such as <c>_Tex</c> for <c>_Tex[2]</c>.
	/// </summary>
	private static string ArrayName(string texture)
	{
		int bracket = texture.IndexOf('[', StringComparison.Ordinal);
		return bracket < 0 ? texture : texture[..bracket];
	}
}
