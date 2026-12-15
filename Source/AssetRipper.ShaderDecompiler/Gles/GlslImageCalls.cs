using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Translates GLSL image functions (imageLoad, imageStore, imageSize and the image atomics) to HLSL unordered access view operations.
/// </summary>
/// <remarks>
/// An image becomes an HLSL RWTexture (see <see cref="GlslImageInfo"/>) that is indexed with the texel coordinate. GLSL loads always
/// return four components, filling the components the format lacks with 0 and alpha with 1, and stores take four components of which
/// the format keeps its own; the translation widens and narrows the same way.
/// </remarks>
internal static class GlslImageCalls
{
	/// <summary>
	/// The name of the imageSize helpers.
	/// </summary>
	public const string ImageSizeName = "glsl_imageSize";

	/// <summary>
	/// The name of the imageSize helpers for cube images, which are 2D arrays of the same HLSL type as 2D array images.
	/// </summary>
	public const string CubeImageSizeName = "glsl_cubeImageSize";

	/// <summary>
	/// Whether <paramref name="name"/> is an image function this class translates.
	/// </summary>
	public static bool IsImageFunction(string name)
	{
		return name is "imageLoad" or "imageStore" or "imageSize"
			|| (name.StartsWith("imageAtomic", StringComparison.Ordinal) && GlslAtomicCalls.IsAtomicFunction($"atomic{name["imageAtomic".Length..]}"));
	}

	/// <summary>
	/// Translates an image function call.
	/// </summary>
	/// <param name="name">The GLSL function name.</param>
	/// <param name="image">The image variable.</param>
	/// <param name="arguments">The translated arguments after the image.</param>
	/// <param name="context">The stage context.</param>
	/// <param name="resultUsed">Whether the code uses the result; an atomic whose result is not used becomes a plain statement.</param>
	/// <exception cref="GlslTranslationException">The call does not fit the image.</exception>
	public static HlslExpression Translate(string name, GlslSymbol image, IReadOnlyList<HlslExpression> arguments, GlesTranslationContext context, bool resultUsed)
	{
		GlslImageInfo info = image.Type.Image ?? throw new GlslTranslationException($"{name} needs an image, not {image.Type}.");
		if (image.Type.IsArray)
		{
			throw new GlslTranslationException("Image arrays are not supported.");
		}
		context.NeedsShaderModel5 = true;
		if (name == "imageSize")
		{
			Require(name, arguments, 0);
			string helper = info.IsCube ? CubeImageSizeName : ImageSizeName;
			context.RequireHelper($"{helper}:{info.HlslType}:{info.SizeComponents}", ImageSize(helper, info));
			GlslType sizeType = GlslType.Vector(GlslBaseType.Int, info.SizeComponents);
			return HlslExpression.Primary($"{helper}({image.Hlsl})", sizeType);
		}
		if (arguments.Count == 0)
		{
			throw new GlslTranslationException($"{name} needs a coordinate.");
		}
		string texel = $"{image.Hlsl}[{arguments[0].At(HlslPrecedence.Assignment)}]";
		GlslType element = GlslType.Vector(info.ResultBase, info.Components);
		switch (name)
		{
			case "imageLoad":
				Require(name, arguments, 1);
				return Widen(texel, info);
			case "imageStore":
				Require(name, arguments, 2);
				HlslExpression value = arguments[1];
				string stored = value.Type.Rows > info.Components
					? $"{value.At(HlslPrecedence.Postfix)}.{"xyzw"[..info.Components]}"
					: value.At(HlslPrecedence.Assignment);
				return new HlslExpression($"{texel} = {stored}", HlslPrecedence.Assignment, GlslType.Void);
			default:
				if (info.Components != 1)
				{
					throw new GlslTranslationException($"{name} needs an image with a single-component format.");
				}
				HlslExpression destination = new(texel, HlslPrecedence.Postfix, element);
				return GlslAtomicCalls.Translate(name, destination, arguments.Skip(1).ToList(), context, resultUsed);
		}
	}

	private static void Require(string name, IReadOnlyList<HlslExpression> arguments, int count)
	{
		if (arguments.Count != count)
		{
			throw new GlslTranslationException($"{name} has {arguments.Count + 1} arguments.");
		}
	}

	/// <summary>
	/// A texel read as GLSL returns it: four components, with the missing ones 0 and alpha 1.
	/// </summary>
	private static HlslExpression Widen(string texel, GlslImageInfo info)
	{
		GlslType type = GlslType.Vector(info.ResultBase, 4);
		if (info.Components == 4)
		{
			return new HlslExpression(texel, HlslPrecedence.Postfix, type);
		}
		(string zero, string one) = info.ResultBase == GlslBaseType.Float ? ("0.0", "1.0") : ("0", "1");
		List<string> parts = [texel];
		for (int component = info.Components; component < 3; component++)
		{
			parts.Add(zero);
		}
		parts.Add(one);
		return HlslExpression.Primary($"{type.ToHlsl()}({string.Join(", ", parts)})", type);
	}

	/// <summary>
	/// imageSize for one image type: the size in texels and, for arrays, layers (cubes for a cube array).
	/// </summary>
	private static string ImageSize(string name, GlslImageInfo info)
	{
		string result = info.SizeComponents == 1 ? "int" : string.Create(CultureInfo.InvariantCulture, $"int{info.SizeComponents}");
		(string outputs, string value) = info.HlslTexture switch
		{
			"RWTexture1D" or "RWBuffer" => ("width", "width"),
			"RWTexture1DArray" => ("width, elements", "width, elements"),
			"RWTexture2D" => ("width, height", "width, height"),
			"RWTexture3D" => ("width, height, depth", "width, height, depth"),
			_ when info.IsCube && info.SizeComponents == 2 => ("width, height, elements", "width, height"),
			_ when info.IsCube => ("width, height, elements", "width, height, elements / 6"),
			_ => ("width, height, elements", "width, height, elements"),
		};
		return $$"""
			{{result}} {{name}}({{info.HlslType}} image)
			{
				uint {{outputs}};
				image.GetDimensions({{outputs}});
				return {{result}}({{value}});
			}
			""";
	}
}
