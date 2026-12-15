using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShaderFloatValue;
using AssetRipper.SourceGenerated.Subclasses.SerializedShaderRTBlendState;
using AssetRipper.SourceGenerated.Subclasses.SerializedShaderState;
using AssetRipper.SourceGenerated.Subclasses.SerializedStencilOp;
using AssetRipper.SourceGenerated.Subclasses.SerializedTagMap;

namespace AssetRipper.ShaderDecompiler.ShaderLab;

/// <summary>
/// Writes the render state of a pass as ShaderLab commands.
/// </summary>
/// <remarks>
/// Values that come from material properties are written as <c>[_Property]</c>.
/// The fixed-function fog block is only written when the pass sets a fog mode, because Unity serializes
/// references to its built-in fog values for every pass.
/// </remarks>
internal static class ShaderStateWriter
{
	/// <summary>
	/// Writes the tags of a sub-shader or pass.
	/// </summary>
	public static void WriteTags(IndentedTextBuilder writer, ISerializedTagMap tags)
	{
		if (tags.Tags.Count == 0)
		{
			return;
		}
		List<string> pairs = [];
		foreach ((Utf8String key, Utf8String value) in tags.Tags)
		{
			pairs.Add($"\"{key}\"=\"{value}\"");
		}
		writer.AppendLine($"Tags {{ {string.Join(' ', pairs)} }}");
	}

	/// <summary>
	/// Writes the pass state.
	/// </summary>
	public static void Write(IndentedTextBuilder writer, ISerializedShaderState state)
	{
		string name = state.Name.String;
		if (name.Length > 0)
		{
			writer.AppendLine($"Name \"{name}\"");
		}
		if (state.LOD != 0)
		{
			writer.AppendLine($"LOD {state.LOD}");
		}
		WriteTags(writer, state.Tags);

		if (state.RtSeparateBlend)
		{
			ISerializedShaderRTBlendState[] blends = [state.RtBlend0, state.RtBlend1, state.RtBlend2, state.RtBlend3, state.RtBlend4, state.RtBlend5, state.RtBlend6, state.RtBlend7];
			for (int i = 0; i < blends.Length; i++)
			{
				WriteBlend(writer, blends[i], i);
			}
		}
		else
		{
			WriteBlend(writer, state.RtBlend0, -1);
		}

		if (state.AlphaToMask.HasName)
		{
			writer.AppendLine($"AlphaToMask {state.AlphaToMask.GetNameOrFloatString()}");
		}
		else if (state.AlphaToMaskValue)
		{
			writer.AppendLine("AlphaToMask On");
		}

		if (state.ZClip is not null && (state.ZClip.HasName || state.ZClipValue != ZClip.On))
		{
			writer.AppendLine($"ZClip {(state.ZClip.HasName ? $"[{state.ZClip.Name}]" : state.ZClipValue == ZClip.On ? "True" : "False")}");
		}
		if (state.ZTest.HasName || (state.ZTestValue != ZTest.LEqual && state.ZTestValue != ZTest.Disabled))
		{
			writer.AppendLine($"ZTest {state.ZTest.GetNameOrEnumString<ZTest>()}");
		}
		if (state.ZWrite.HasName || state.ZWriteValue != ZWrite.On)
		{
			writer.AppendLine($"ZWrite {state.ZWrite.GetNameOrEnumString<ZWrite>()}");
		}
		if (state.Culling.HasName || state.CullingValue != CullMode.Back)
		{
			writer.AppendLine($"Cull {state.Culling.GetNameOrEnumString<CullMode>()}");
		}
		if (state.OffsetFactor.HasName || state.OffsetUnits.HasName || !state.OffsetFactor.IsZero || !state.OffsetUnits.IsZero)
		{
			writer.AppendLine($"Offset {state.OffsetFactor.GetNameOrFloatString()}, {state.OffsetUnits.GetNameOrFloatString()}");
		}
		if (state.ConservativeValue)
		{
			writer.AppendLine("Conservative True");
		}

		WriteStencil(writer, state);

		if (state.FogModeValue is not FogMode.Unknown)
		{
			writer.OpenBlock("Fog {");
			writer.AppendLine($"Mode {state.FogModeValue}");
			writer.CloseBlock();
		}

		if (state.Lighting)
		{
			writer.AppendLine("Lighting On");
		}
	}

	private static void WriteBlend(IndentedTextBuilder writer, ISerializedShaderRTBlendState blend, int index)
	{
		string target = index >= 0 ? $"{index} " : string.Empty;
		bool hasBlendName = blend.SourceBlend.HasName || blend.DestinationBlend.HasName || blend.SourceBlendAlpha.HasName || blend.DestinationBlendAlpha.HasName;
		bool nonDefaultBlend = blend.SrcBlendValue != BlendMode.One || blend.DestBlendValue != BlendMode.Zero
			|| blend.SrcBlendAlphaValue != BlendMode.One || blend.DestBlendAlphaValue != BlendMode.Zero;
		if (hasBlendName || nonDefaultBlend)
		{
			string color = $"{blend.SourceBlend.GetNameOrEnumString<BlendMode>()} {blend.DestinationBlend.GetNameOrEnumString<BlendMode>()}";
			string alpha = $"{blend.SourceBlendAlpha.GetNameOrEnumString<BlendMode>()} {blend.DestinationBlendAlpha.GetNameOrEnumString<BlendMode>()}";
			writer.AppendLine(string.Equals(color, alpha, StringComparison.Ordinal) ? $"Blend {target}{color}" : $"Blend {target}{color}, {alpha}");
		}

		if (blend.BlendOp.HasName || blend.BlendOpAlpha.HasName || blend.BlendOpValue != BlendOp.Add || blend.BlendOpAlphaValue != BlendOp.Add)
		{
			string color = blend.BlendOp.GetNameOrEnumString<BlendOp>();
			string alpha = blend.BlendOpAlpha.GetNameOrEnumString<BlendOp>();
			writer.AppendLine(string.Equals(color, alpha, StringComparison.Ordinal) ? $"BlendOp {target}{color}" : $"BlendOp {target}{color}, {alpha}");
		}

		string suffix = index >= 0 ? $" {index}" : string.Empty;
		if (blend.ColMask.HasName)
		{
			writer.AppendLine($"ColorMask [{blend.ColMask.Name}]{suffix}");
		}
		else if (blend.ColMaskValue != ColorWriteMask.All)
		{
			writer.AppendLine($"ColorMask {FormatColorMask((int)blend.ColMaskValue)}{suffix}");
		}
	}

	/// <summary>
	/// Writes a color write mask as ShaderLab channel letters.
	/// </summary>
	/// <remarks>
	/// Unity's mask is Alpha 1, Blue 2, Green 4 and Red 8. <see cref="ColorWriteMask"/> names the red and blue bits the
	/// other way round, so the bits are read here directly.
	/// </remarks>
	internal static string FormatColorMask(int mask)
	{
		if ((mask & 0xF) == 0)
		{
			return "0";
		}
		return string.Concat(
			(mask & 8) != 0 ? "R" : string.Empty,
			(mask & 4) != 0 ? "G" : string.Empty,
			(mask & 2) != 0 ? "B" : string.Empty,
			(mask & 1) != 0 ? "A" : string.Empty);
	}

	private static void WriteStencil(IndentedTextBuilder writer, ISerializedShaderState state)
	{
		bool hasName = state.StencilRef.HasName || state.StencilReadMask.HasName || state.StencilWriteMask.HasName
			|| HasName(state.StencilOp) || HasName(state.StencilOpFront) || HasName(state.StencilOpBack);
		if (!hasName && state.StencilIsDefault)
		{
			return;
		}

		writer.OpenBlock("Stencil {");
		if (state.StencilRef.HasName || !state.StencilRef.IsZero)
		{
			writer.AppendLine($"Ref {GetIntegerString(state.StencilRef)}");
		}
		if (state.StencilReadMask.HasName || !state.StencilReadMask.IsMax)
		{
			writer.AppendLine($"ReadMask {GetIntegerString(state.StencilReadMask)}");
		}
		if (state.StencilWriteMask.HasName || !state.StencilWriteMask.IsMax)
		{
			writer.AppendLine($"WriteMask {GetIntegerString(state.StencilWriteMask)}");
		}
		WriteStencilOp(writer, state.StencilOp, string.Empty);
		WriteStencilOp(writer, state.StencilOpFront, "Front");
		WriteStencilOp(writer, state.StencilOpBack, "Back");
		writer.CloseBlock();
	}

	private static void WriteStencilOp(IndentedTextBuilder writer, ISerializedStencilOp stencilOp, string suffix)
	{
		if (!HasName(stencilOp) && stencilOp.IsDefault)
		{
			return;
		}
		writer.AppendLine($"Comp{suffix} {GetCompareString(stencilOp.Comp)}");
		writer.AppendLine($"Pass{suffix} {GetStencilOpString(stencilOp.Pass)}");
		writer.AppendLine($"Fail{suffix} {GetStencilOpString(stencilOp.Fail)}");
		writer.AppendLine($"ZFail{suffix} {GetStencilOpString(stencilOp.ZFail)}");
	}

	private static bool HasName(ISerializedStencilOp stencilOp)
	{
		return stencilOp.Pass.HasName || stencilOp.Fail.HasName || stencilOp.ZFail.HasName || stencilOp.Comp.HasName;
	}

	private static string GetIntegerString(ISerializedShaderFloatValue value)
	{
		return value.HasName ? $"[{value.Name}]" : unchecked((int)value.Value).ToString(System.Globalization.CultureInfo.InvariantCulture);
	}

	private static string GetCompareString(ISerializedShaderFloatValue value)
	{
		if (value.HasName)
		{
			return $"[{value.Name}]";
		}
		StencilComp comp = value.GetValue<StencilComp>();
		return comp == StencilComp.Disabled ? nameof(StencilComp.Always) : comp.ToString();
	}

	private static string GetStencilOpString(ISerializedShaderFloatValue value)
	{
		if (value.HasName)
		{
			return $"[{value.Name}]";
		}
		return value.GetValue<StencilOp>() switch
		{
			StencilOp.Zero => "Zero",
			StencilOp.Replace => "Replace",
			StencilOp.IncrementSaturate => "IncrSat",
			StencilOp.DecrementSaturate => "DecrSat",
			StencilOp.Invert => "Invert",
			StencilOp.IncrementWrap => "IncrWrap",
			StencilOp.DecrementWrap => "DecrWrap",
			_ => "Keep",
		};
	}
}
