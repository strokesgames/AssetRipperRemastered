using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// HLSL type and member names for constant buffer parameters and signature elements.
/// </summary>
internal static class HlslNamingUtils
{
	/// <summary>
	/// The HLSL type of a constant buffer parameter, such as float4 or float4x4.
	/// </summary>
	public static string GetConstantBufferParamTypeName(ConstantBufferParameter parameter)
	{
		return GetConstantBufferParamTypeName(parameter.Rows, parameter.Columns, parameter.Type, parameter.IsMatrix);
	}

	/// <summary>
	/// The HLSL type for a component type and shape.
	/// </summary>
	public static string GetConstantBufferParamTypeName(int rowCount, int columnCount, ShaderParamType paramType, bool isMatrix)
	{
		string baseName = paramType switch
		{
			ShaderParamType.Int => "int",
			ShaderParamType.UInt => "uint",
			ShaderParamType.Bool => "bool",
			ShaderParamType.Half => "half",
			ShaderParamType.Short => "min16int",
			_ => "float",
		};

		if (isMatrix && rowCount is >= 1 and <= 4 && columnCount is >= 1 and <= 4 && (rowCount > 1 || columnCount > 1))
		{
			return string.Create(CultureInfo.InvariantCulture, $"{baseName}{rowCount}x{columnCount}");
		}

		int components = columnCount == 1 ? rowCount : rowCount == 1 ? columnCount : rowCount * columnCount;
		return components switch
		{
			1 => baseName,
			2 or 3 or 4 => string.Create(CultureInfo.InvariantCulture, $"{baseName}{components}"),
			_ => $"{baseName}4",
		};
	}

	/// <summary>
	/// The struct member name of an input element.
	/// </summary>
	public static string GetInputName(DxbcSignatureElement element)
	{
		return element.SemanticName.ToUpperInvariant() switch
		{
			"SV_POSITION" => "position",
			"SV_ISFRONTFACE" => "facing",
			"POSITION" => "vertex",
			_ => GetSemantic(element).ToLowerInvariant(),
		};
	}

	/// <summary>
	/// The struct member name of an output element.
	/// </summary>
	public static string GetOutputName(DxbcSignatureElement element)
	{
		if (HasSpecialInputOutputName(element.SemanticName))
		{
			return GetSpecialInputOutputName(element.SemanticName);
		}
		return element.SemanticName.ToUpperInvariant() switch
		{
			"SV_POSITION" => "position",
			"POSITION" => "vertex",
			_ => GetSemantic(element).ToLowerInvariant(),
		};
	}

	/// <summary>
	/// The full semantic of an element, such as TEXCOORD1.
	/// </summary>
	public static string GetSemantic(DxbcSignatureElement element)
	{
		return element.SemanticIndex > 0
			? string.Create(CultureInfo.InvariantCulture, $"{element.SemanticName}{element.SemanticIndex}")
			: element.SemanticName;
	}

	/// <summary>
	/// The HLSL type of an element, such as float4 or uint.
	/// </summary>
	public static string GetFormatName(DxbcSignatureElement element)
	{
		string baseName = element.ComponentType switch
		{
			1 => "uint",
			2 => "int",
			_ => "float",
		};
		int size = element.ComponentCount;
		return size <= 1 ? baseName : string.Create(CultureInfo.InvariantCulture, $"{baseName}{size}");
	}

	/// <summary>
	/// Whether a system value output has a fixed member name.
	/// </summary>
	public static bool HasSpecialInputOutputName(string semanticName)
	{
		return GetSpecialInputOutputName(semanticName).Length != 0;
	}

	/// <summary>
	/// The fixed member name of a system value output, or an empty string.
	/// </summary>
	public static string GetSpecialInputOutputName(string semanticName)
	{
		return semanticName.ToUpperInvariant() switch
		{
			"SV_DEPTH" => "oDepth",
			"SV_COVERAGE" => "oMask",
			"SV_DEPTHGREATEREQUAL" => "oDepthGE",
			"SV_DEPTHLESSEQUAL" => "oDepthLE",
			"SV_STENCILREF" => "oStencilRef",
			_ => string.Empty,
		};
	}

	/// <summary>
	/// Whether a special register operand has a fixed name.
	/// </summary>
	public static bool HasSpecialInputOutputName(UsilOperandType operandType)
	{
		return GetSpecialInputOutputName(operandType).Length != 0;
	}

	/// <summary>
	/// Whether a special register operand is a vector whose components are selected like those of a register, such as
	/// <c>vThreadID.xy</c>.
	/// </summary>
	public static bool HasComponentSelection(UsilOperandType operandType)
	{
		return operandType is UsilOperandType.InputThreadGroupID or UsilOperandType.InputThreadID or UsilOperandType.InputThreadIDInGroup;
	}

	/// <summary>
	/// The fixed name of a special register operand, or an empty string.
	/// </summary>
	public static string GetSpecialInputOutputName(UsilOperandType operandType)
	{
		return operandType switch
		{
			UsilOperandType.InputCoverageMask => "vCoverage",
			UsilOperandType.InputThreadGroupID => "vThreadGroupID",
			UsilOperandType.InputThreadID => "vThreadID",
			UsilOperandType.InputThreadIDInGroup => "vThreadIDInGroup",
			UsilOperandType.InputThreadIDInGroupFlattened => "vThreadIDInGroupFlattened",
			UsilOperandType.InputPrimitiveID => "vPrim",
			UsilOperandType.InputForkInstanceID => "vForkInstanceID",
			UsilOperandType.InputJoinInstanceID => "vJoinInstanceID",
			UsilOperandType.InputGSInstanceID => "vGSInstanceID",
			UsilOperandType.OutputControlPointID => "vOutputControlPointID",
			UsilOperandType.OutputDepth => "oDepth",
			UsilOperandType.OutputCoverageMask => "oMask",
			UsilOperandType.OutputDepthGreaterEqual => "oDepthGE",
			UsilOperandType.OutputDepthLessEqual => "oDepthLE",
			UsilOperandType.StencilRef => "oStencilRef",
			_ => string.Empty,
		};
	}
}
