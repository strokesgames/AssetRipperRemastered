using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// The kind of a <see cref="MetalDeclaration"/>, which also decides the order of declarations in the output.
/// </summary>
internal enum MetalDeclarationKind
{
	/// <summary>
	/// A struct used by buffers, locals or helper functions.
	/// </summary>
	Struct,
	/// <summary>
	/// A cbuffer.
	/// </summary>
	ConstantBuffer,
	/// <summary>
	/// A loose uniform, which HLSL puts into <c>$Globals</c>.
	/// </summary>
	Global,
	/// <summary>
	/// A texture or read-write texture.
	/// </summary>
	Texture,
	/// <summary>
	/// A sampler state.
	/// </summary>
	Sampler,
	/// <summary>
	/// A structured buffer.
	/// </summary>
	Buffer,
	/// <summary>
	/// A <c>static const</c> value, such as an immediate constant array.
	/// </summary>
	Constant,
	/// <summary>
	/// A <c>groupshared</c> variable of a compute kernel.
	/// </summary>
	GroupShared,
	/// <summary>
	/// A helper function.
	/// </summary>
	Function,
}

/// <summary>
/// One HLSL declaration a translated stage needs.
/// </summary>
/// <param name="Kind">The kind.</param>
/// <param name="Name">The declared name; declarations of the same kind and name are merged across stages and variants.</param>
/// <param name="Lines">The HLSL lines, indented relative to the declaration.</param>
internal sealed record class MetalDeclaration(MetalDeclarationKind Kind, string Name, IReadOnlyList<string> Lines)
{
	/// <summary>
	/// The declaration as one string, for comparisons.
	/// </summary>
	public string Text => string.Join('\n', Lines);

	/// <summary>
	/// Whether two declarations are the same text.
	/// </summary>
	public bool SameAs(MetalDeclaration other)
	{
		return Kind == other.Kind && string.Equals(Text, other.Text, StringComparison.Ordinal);
	}
}

/// <summary>
/// A member of a stage input or output struct.
/// </summary>
/// <param name="Name">The member name.</param>
/// <param name="Type">The member type.</param>
/// <param name="Semantic">The HLSL semantic, such as <c>TEXCOORD0</c> or <c>SV_POSITION</c>.</param>
/// <param name="Interpolation">The HLSL interpolation modifiers, such as <c>nointerpolation</c>, or an empty string.</param>
/// <param name="ArrayLength">The array length, 0 when the member is not an array.</param>
internal sealed record class MetalIoMember(string Name, MslType Type, string Semantic, string Interpolation, int ArrayLength)
{
	/// <summary>
	/// The member declaration, with its semantic when <paramref name="withSemantic"/> is set.
	/// </summary>
	public string Declare(bool withSemantic)
	{
		string prefix = Interpolation.Length > 0 && withSemantic ? Interpolation + " " : string.Empty;
		string array = ArrayLength > 0 ? $"[{ArrayLength}]" : string.Empty;
		string semantic = withSemantic ? $" : {Semantic}" : string.Empty;
		return $"{prefix}{Type.GetHlslName()} {Name}{array}{semantic};";
	}
}

/// <summary>
/// The stage input or output struct of a translated entry function.
/// </summary>
/// <param name="ParameterName">For an input, the name of the entry parameter; empty for an output.</param>
/// <param name="Members">The members in declaration order.</param>
internal sealed record class MetalIoStruct(string ParameterName, IReadOnlyList<MetalIoMember> Members);

/// <summary>
/// An entry function parameter with a system value semantic, such as <c>uint mtl_VertexID : SV_VertexID</c>.
/// </summary>
/// <param name="Type">The HLSL type.</param>
/// <param name="Name">The parameter name.</param>
/// <param name="Semantic">The semantic.</param>
internal sealed record class MetalEntryParameter(string Type, string Name, string Semantic);

/// <summary>
/// One MSL entry function translated to HLSL, in pieces the pass writer combines with the other stage.
/// </summary>
internal sealed class MetalStageTranslation
{
	/// <summary>
	/// Creates an empty translation.
	/// </summary>
	public MetalStageTranslation(ShaderType stage)
	{
		Stage = stage;
	}

	/// <summary>
	/// The stage.
	/// </summary>
	public ShaderType Stage { get; }

	/// <summary>
	/// The declarations the entry function and helpers need, in dependency order.
	/// </summary>
	public List<MetalDeclaration> Declarations { get; } = [];

	/// <summary>
	/// The stage input struct, or null when the entry function has no stage input.
	/// </summary>
	public MetalIoStruct? Input { get; set; }

	/// <summary>
	/// The stage output struct, or null when the entry function returns nothing.
	/// </summary>
	public MetalIoStruct? Output { get; set; }

	/// <summary>
	/// The system value parameters.
	/// </summary>
	public List<MetalEntryParameter> SpecialParameters { get; } = [];

	/// <summary>
	/// HLSL attributes written before the entry function, such as <c>[earlydepthstencil]</c>.
	/// </summary>
	public List<string> FunctionAttributes { get; } = [];

	/// <summary>
	/// Lines that run before the body, such as converting the fragment position to Metal's convention.
	/// </summary>
	public List<string> Prologue { get; } = [];

	/// <summary>
	/// The body statements, indented relative to the function body.
	/// </summary>
	public List<string> Body { get; } = [];

	/// <summary>
	/// The MSL constructs that could not be translated; the stage is partial when any exist.
	/// </summary>
	public List<string> Unsupported { get; } = [];

	/// <summary>
	/// Remarks written as comments into the HLSL, such as how a system value maps to Direct3D. They do not change the behavior.
	/// </summary>
	public List<string> Notes { get; } = [];

	/// <summary>
	/// Values assumed for function constants the translation does not know. The code they guard may differ from the original, so
	/// the stage is reported as partial with these as the reasons.
	/// </summary>
	public List<string> Assumptions { get; } = [];

	/// <summary>
	/// Whether the HLSL needs Shader Model 5.
	/// </summary>
	public bool RequiresShaderModel5 { get; set; }

	/// <summary>
	/// Whether the HLSL uses wave or quad intrinsics, which need Shader Model 6 and DXC.
	/// </summary>
	public bool RequiresWaveOperations { get; set; }
}
