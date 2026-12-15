using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// The stage declarations <see cref="HlslStageChainWriter"/> needs from its geometry, hull and domain programs.
/// </summary>
internal sealed partial class HlslStageChainWriter
{
	/// <summary>
	/// The first stage declaration that <paramref name="program"/> lacks to be written as a program of <paramref name="stage"/>,
	/// or null when it has every one the writer needs.
	/// </summary>
	/// <remarks>
	/// The declarations become attributes and parameters such as <c>[maxvertexcount]</c>, the input primitive,
	/// <c>[domain]</c>, <c>[partitioning]</c> or the size of an <c>InputPatch</c>. A program without one cannot be written
	/// faithfully: any value put in its place compiles into a different program that would still be reported as decompiled.
	/// A geometry program that never emits declares no output topology, and needs none, because every stream type
	/// compiles to the same program.
	/// </remarks>
	/// <param name="program">The converted program.</param>
	/// <param name="stage">The stage the program is written as: geometry, hull or domain.</param>
	public static string? FindMissingDeclaration(UShaderProgram program, UShaderFunctionType stage)
	{
		string name = stage.ToString().ToLowerInvariant();
		UsilStageInfo? info = program.StageInfo;
		if (info is null)
		{
			return $"The {name} program has no stage declarations.";
		}
		switch (stage)
		{
			case UShaderFunctionType.Geometry:
				if (info.InputVertexCount <= 0)
				{
					return "The geometry program declares no input primitive.";
				}
				if (info.MaxVertexCount <= 0)
				{
					return "The geometry program declares no maximum vertex count.";
				}
				if (info.OutputStreamType.Length == 0 && EmitsVertices(program))
				{
					return "The geometry program emits vertices but declares no output topology.";
				}
				return null;
			case UShaderFunctionType.Hull:
				if (info.InputControlPointCount <= 0 || info.OutputControlPointCount <= 0)
				{
					return "The hull program declares no input or output control point count.";
				}
				if (info.Domain.Length == 0 || info.Partitioning.Length == 0 || info.OutputTopology.Length == 0)
				{
					return "The hull program declares no tessellator domain, partitioning or output primitive.";
				}
				return null;
			case UShaderFunctionType.Domain:
				// A domain program that reads no control points declares a count of 0, so only the domain is required.
				return info.Domain.Length == 0 ? "The domain program declares no tessellator domain." : null;
			default:
				return $"A {name} program is not a geometry, hull or domain program.";
		}
	}

	/// <summary>
	/// Throws when <paramref name="program"/> lacks a stage declaration, see <see cref="FindMissingDeclaration"/>.
	/// </summary>
	/// <exception cref="InvalidOperationException">A declaration is missing.</exception>
	private static void ThrowIfIncomplete(UShaderProgram? program, UShaderFunctionType stage)
	{
		if (program is not null && FindMissingDeclaration(program, stage) is { } missing)
		{
			throw new InvalidOperationException(missing);
		}
	}

	/// <summary>
	/// The stage declarations of a program the constructor checked.
	/// </summary>
	private static UsilStageInfo GetStageInfo(UShaderProgram program)
	{
		return program.StageInfo ?? throw new InvalidOperationException("The program has no stage declarations.");
	}

	/// <summary>
	/// Whether a geometry program has any emit or cut instruction.
	/// </summary>
	private static bool EmitsVertices(UShaderProgram program)
	{
		return program.Instructions.Any(i => i.InstructionType is UsilInstructionType.EmitVertex or UsilInstructionType.CutPrimitive or UsilInstructionType.EmitVertexThenCut);
	}
}
