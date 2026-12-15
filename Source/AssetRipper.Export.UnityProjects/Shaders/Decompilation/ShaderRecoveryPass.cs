using AssetRipper.ShaderDecompiler.Results;

namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// The report of one pass of a decompiled shader.
/// </summary>
/// <param name="SubShader">The index of the sub-shader.</param>
/// <param name="Index">The index of the pass in its sub-shader.</param>
/// <param name="Kind">Pass, UsePass or GrabPass.</param>
/// <param name="Name">The pass name.</param>
/// <param name="Status">The outcome.</param>
/// <param name="VariantsFound">The number of keyword variants the pass has for the decompiled platform.</param>
/// <param name="VariantsEmitted">The number of keyword variants written.</param>
/// <param name="VariantsPartial">The number of written variants that are partial.</param>
/// <param name="VariantsFailed">The number of written variants that failed.</param>
/// <param name="UnsupportedStages">Stages the decompiler does not convert, such as geometry programs.</param>
/// <param name="Reasons">Why the pass, its variants or their stages are partial or failed, each with how often it occurred.</param>
public sealed record class ShaderRecoveryPass(
	int SubShader,
	int Index,
	string Kind,
	string Name,
	DecompilationStatus Status,
	int VariantsFound,
	int VariantsEmitted,
	int VariantsPartial,
	int VariantsFailed,
	IReadOnlyList<string> UnsupportedStages,
	IReadOnlyList<ReasonCount> Reasons);

/// <summary>
/// A reason and how often it occurred.
/// </summary>
/// <param name="Reason">The reason.</param>
/// <param name="Count">How often it occurred.</param>
public readonly record struct ReasonCount(string Reason, int Count);
