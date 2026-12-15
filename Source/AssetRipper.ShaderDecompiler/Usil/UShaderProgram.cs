namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// One shader function in USIL form: its locals, instructions and signature.
/// </summary>
internal sealed class UShaderProgram
{
	/// <summary>
	/// The kind of function.
	/// </summary>
	public UShaderFunctionType ShaderFunctionType { get; set; } = UShaderFunctionType.Unknown;

	/// <summary>
	/// The local variables.
	/// </summary>
	public List<UsilLocal> Locals { get; } = [];

	/// <summary>
	/// The instructions.
	/// </summary>
	public List<UsilInstruction> Instructions { get; } = [];

	/// <summary>
	/// The inputs.
	/// </summary>
	public List<UsilInputOutput> Inputs { get; } = [];

	/// <summary>
	/// The outputs.
	/// </summary>
	public List<UsilInputOutput> Outputs { get; } = [];

	/// <summary>
	/// The resource registers declared as raw (byte address) buffers.
	/// </summary>
	public HashSet<int> RawResourceRegisters { get; } = [];

	/// <summary>
	/// The resource registers declared as structured buffers, with their stride in bytes.
	/// </summary>
	public Dictionary<int, int> StructuredResourceStrides { get; } = [];

	/// <summary>
	/// The source instructions the converter could not translate, as disassembly text.
	/// </summary>
	public List<string> UnsupportedInstructions { get; } = [];
}
