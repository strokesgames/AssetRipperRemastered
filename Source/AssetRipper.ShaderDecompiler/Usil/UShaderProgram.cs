namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// One shader function in USIL form: its locals, instructions, signature and resource declarations.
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
	/// The read-only resources (textures and buffers) by register.
	/// </summary>
	public Dictionary<int, UsilResource> Resources { get; } = [];

	/// <summary>
	/// The unordered access views by register.
	/// </summary>
	public Dictionary<int, UsilResource> Uavs { get; } = [];

	/// <summary>
	/// The samplers by register; the value is true for comparison samplers.
	/// </summary>
	public Dictionary<int, bool> Samplers { get; } = [];

	/// <summary>
	/// The declared size of each constant buffer register, in 16-byte vectors.
	/// </summary>
	public Dictionary<int, int> ConstantBufferSizes { get; } = [];

	/// <summary>
	/// The HLSL interpolation modifier of each pixel shader input register, such as nointerpolation; registers without a modifier are absent.
	/// </summary>
	public Dictionary<int, string> InputInterpolation { get; } = [];

	/// <summary>
	/// The source instructions the converter could not translate, as disassembly text.
	/// </summary>
	public List<string> UnsupportedInstructions { get; } = [];

	/// <summary>
	/// The Unity <c>#pragma require</c> features the program needs beyond Shader Model 5, such as WaveBasic. A pass with
	/// any of them is compiled with DXC, see <see cref="ShaderLab.ShaderModel6Pragmas"/>.
	/// </summary>
	public SortedSet<string> RequiredFeatures { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The thread group shared memory declarations of a compute program, by register.
	/// </summary>
	public Dictionary<int, UsilThreadGroupMemory> ThreadGroupMemory { get; } = [];

	/// <summary>
	/// The thread group size of a compute program (dcl_thread_group), or empty.
	/// </summary>
	public int[] ThreadGroupSize { get; set; } = [];

	/// <summary>
	/// Whether the pixel program runs the depth and stencil tests before it executes (<c>[earlydepthstencil]</c>).
	/// </summary>
	public bool ForceEarlyDepthStencil { get; set; }

	/// <summary>
	/// The declarations of a geometry, hull or domain program, or null for other stages.
	/// </summary>
	public UsilStageInfo? StageInfo { get; set; }
}
