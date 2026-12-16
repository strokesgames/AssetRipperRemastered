using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Converts the compiled kernel programs of one kind of renderer.
/// </summary>
/// <remarks>
/// <see cref="ComputeShaderDecompilation"/> tries the renderers in <see cref="ComputeRenderer.Preference"/> that the shader has
/// and a backend supports, so a backend for another graphics API only has to be added to <see cref="ComputeKernelBackends.All"/>
/// and its renderer to the preference. A backend returns either a USIL program (<see cref="UsilComputeKernel"/>), which the
/// compute shader writer declares and writes like Direct3D programs, or HLSL text (<see cref="TextComputeKernel"/>) from a
/// translator that writes HLSL itself.
/// </remarks>
internal interface IComputeKernelBackend
{
	/// <summary>
	/// Whether the backend converts the programs of <paramref name="renderer"/>.
	/// </summary>
	bool Supports(int renderer);

	/// <summary>
	/// Converts one program of <paramref name="kernel"/>.
	/// </summary>
	/// <param name="kernel">The kernel, whose name is the name of the written function.</param>
	/// <param name="program">The program to convert.</param>
	/// <exception cref="Exception">The program cannot be converted; the message is the reason.</exception>
	ComputeConvertedKernel Convert(ComputeKernelSource kernel, ComputeKernelProgram program);

	/// <summary>
	/// Converts one program of <paramref name="kernel"/> again, keeping the views named in <paramref name="plainCounterViews"/>
	/// <c>RWStructuredBuffer</c>s with counters, because other programs of the shader use them otherwise (see
	/// <see cref="ComputeCounterBufferConsensus"/>).
	/// </summary>
	/// <remarks>
	/// Backends whose programs declare which views are append or consume buffers convert the program as before.
	/// </remarks>
	/// <exception cref="Exception">The program cannot be converted; the message is the reason.</exception>
	ComputeConvertedKernel Convert(ComputeKernelSource kernel, ComputeKernelProgram program, IReadOnlySet<string> plainCounterViews)
	{
		return Convert(kernel, program);
	}
}

/// <summary>
/// A converted kernel program.
/// </summary>
/// <param name="Profile">The compile profile of the written kernel, such as cs_5_0.</param>
/// <param name="OriginalContainer">The original DXBC container, for comparisons with the recompiled program, or null.</param>
internal abstract record class ComputeConvertedKernel(string Profile, byte[]? OriginalContainer);

/// <summary>
/// A kernel program converted to USIL, which the compute shader writer declares and writes.
/// </summary>
/// <param name="Program">The USIL program, a compute function.</param>
/// <param name="Parameters">The parameters with the HLSL registers of the program, which name and declare its resources.</param>
/// <param name="Profile">The compile profile of the written kernel, such as cs_5_0.</param>
/// <param name="OriginalContainer">The original DXBC container, for comparisons with the recompiled program, or null.</param>
/// <param name="Notes">Approximations the conversion made, such as built-ins Direct3D does not have; the kernel is partial when
/// any exist, with these as the reasons.</param>
/// <param name="PackedGlobals">Whether the compiler laid out <c>$Globals</c> for this kernel alone, so that the kernels get one
/// layout, see <see cref="ComputeGlobalsLayout"/>.</param>
internal sealed record class UsilComputeKernel(UShaderProgram Program, ShaderParameters Parameters, string Profile, byte[]? OriginalContainer, IReadOnlyList<string> Notes, bool PackedGlobals)
	: ComputeConvertedKernel(Profile, OriginalContainer);

/// <summary>
/// A kernel program translated to HLSL text: its declarations and its kernel function.
/// </summary>
/// <param name="Declarations">The declarations the function needs; those every kernel declares the same way are written once.</param>
/// <param name="Lines">The kernel function with its attributes, preceded by what must stay next to it: the <c>// ERROR:</c> lines
/// of untranslated constructs, constants and helper functions.</param>
/// <param name="Unsupported">The constructs that were not translated; the kernel is partial when any exist.</param>
/// <param name="Assumptions">Values assumed without evidence; the kernel is partial when any exist, with these as the reasons.</param>
/// <param name="RequiredFeatures">The <c>#pragma require</c> features the kernel needs beyond Shader Model 5, such as WaveBasic.</param>
/// <param name="Profile">The compile profile of the written kernel, such as cs_5_0.</param>
internal sealed record class TextComputeKernel(
	IReadOnlyList<ComputeTextDeclaration> Declarations,
	IReadOnlyList<string> Lines,
	IReadOnlyList<string> Unsupported,
	IReadOnlyList<string> Assumptions,
	IReadOnlyCollection<string> RequiredFeatures,
	string Profile)
	: ComputeConvertedKernel(Profile, null);

/// <summary>
/// The compute kernel backends.
/// </summary>
internal static class ComputeKernelBackends
{
	/// <summary>
	/// Every backend.
	/// </summary>
	public static IReadOnlyList<IComputeKernelBackend> All { get; } =
	[
		new DirectXComputeKernelBackend(),
		new VulkanComputeKernelBackend(),
		new MetalComputeKernelBackend(),
		new GlesComputeKernelBackend(),
	];

	/// <summary>
	/// The backend of a renderer, or null.
	/// </summary>
	public static IComputeKernelBackend? Find(int renderer)
	{
		return All.FirstOrDefault(b => b.Supports(renderer));
	}
}
