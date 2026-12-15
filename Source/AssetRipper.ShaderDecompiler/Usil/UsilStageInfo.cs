namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// What a geometry, hull or domain program declares besides its instructions and signatures: its primitive types,
/// vertex and control point counts, tessellator settings, and the patch constant phases of a hull program.
/// </summary>
/// <remarks>
/// <para>
/// The values are kept as the HLSL keywords of the attributes and parameters they become, such as <c>triangle</c>,
/// <c>TriangleStream</c>, <c>tri</c> or <c>fractional_odd</c>, so that any converter can fill them.
/// </para>
/// <para>
/// A hull program is one <see cref="UShaderProgram"/> for its control point phase (or, when the program passes its control
/// points through unchanged, one without instructions) plus one program per fork or join phase in <see cref="Phases"/>.
/// The phases read and write the patch constants as <see cref="UsilOperandType.PatchConstantRegister"/> operands.
/// </para>
/// </remarks>
internal sealed class UsilStageInfo
{
	/// <summary>
	/// The geometry shader input primitive: <c>point</c>, <c>line</c>, <c>triangle</c>, <c>lineadj</c> or
	/// <c>triangleadj</c>, or empty for a patch of <see cref="InputVertexCount"/> control points.
	/// </summary>
	public string InputPrimitive { get; set; } = string.Empty;

	/// <summary>
	/// The number of vertices of the geometry shader input primitive.
	/// </summary>
	public int InputVertexCount { get; set; }

	/// <summary>
	/// The geometry shader output stream type: <c>PointStream</c>, <c>LineStream</c> or <c>TriangleStream</c>.
	/// </summary>
	public string OutputStreamType { get; set; } = string.Empty;

	/// <summary>
	/// The maximum number of vertices a geometry shader emits per invocation.
	/// </summary>
	public int MaxVertexCount { get; set; }

	/// <summary>
	/// The number of geometry shader instances, or 0 when the program is not instanced.
	/// </summary>
	public int InstanceCount { get; set; }

	/// <summary>
	/// The streams a geometry shader declares (Shader Model 5); empty when it only has the default stream.
	/// </summary>
	public List<int> Streams { get; } = [];

	/// <summary>
	/// The stream of each output, by its index in <see cref="UShaderProgram.Outputs"/>; empty when every output is in stream 0.
	/// </summary>
	public List<int> OutputStreams { get; } = [];

	/// <summary>
	/// The tessellator domain: <c>isoline</c>, <c>tri</c> or <c>quad</c>.
	/// </summary>
	public string Domain { get; set; } = string.Empty;

	/// <summary>
	/// The tessellator partitioning: <c>integer</c>, <c>pow2</c>, <c>fractional_odd</c> or <c>fractional_even</c>.
	/// </summary>
	public string Partitioning { get; set; } = string.Empty;

	/// <summary>
	/// The tessellator output topology: <c>point</c>, <c>line</c>, <c>triangle_cw</c> or <c>triangle_ccw</c>.
	/// </summary>
	public string OutputTopology { get; set; } = string.Empty;

	/// <summary>
	/// The number of input control points of a hull or domain program.
	/// </summary>
	public int InputControlPointCount { get; set; }

	/// <summary>
	/// The number of output control points of a hull program.
	/// </summary>
	public int OutputControlPointCount { get; set; }

	/// <summary>
	/// The maximum tessellation factor a hull program declares, or null.
	/// </summary>
	public float? MaxTessFactor { get; set; }

	/// <summary>
	/// Whether the hull program has a control point phase; without one it passes its input control points through.
	/// </summary>
	public bool HasControlPointPhase { get; set; }

	/// <summary>
	/// The patch constant signature: outputs of a hull program, inputs of a domain program.
	/// </summary>
	public List<UsilInputOutput> PatchConstants { get; } = [];

	/// <summary>
	/// The fork and join phases of a hull program, in program order.
	/// </summary>
	public List<UsilHullPhase> Phases { get; } = [];

	/// <summary>
	/// The stream of output <paramref name="outputIndex"/>.
	/// </summary>
	public int GetOutputStream(int outputIndex)
	{
		return outputIndex < OutputStreams.Count ? OutputStreams[outputIndex] : 0;
	}

	/// <summary>
	/// The number of patch constant registers: one more than the highest register of the patch constant signature.
	/// </summary>
	public int PatchConstantRegisterCount => PatchConstants.Count == 0 ? 0 : PatchConstants.Max(p => p.Register) + 1;

	/// <summary>
	/// A copy with the same declarations and signatures, without phases, for a stub of the same stage.
	/// </summary>
	public UsilStageInfo CloneWithoutCode()
	{
		UsilStageInfo copy = new();
		copy.InputPrimitive = InputPrimitive;
		copy.InputVertexCount = InputVertexCount;
		copy.OutputStreamType = OutputStreamType;
		copy.MaxVertexCount = MaxVertexCount;
		copy.InstanceCount = InstanceCount;
		copy.Streams.AddRange(Streams);
		copy.OutputStreams.AddRange(OutputStreams);
		copy.Domain = Domain;
		copy.Partitioning = Partitioning;
		copy.OutputTopology = OutputTopology;
		copy.InputControlPointCount = InputControlPointCount;
		copy.OutputControlPointCount = OutputControlPointCount;
		copy.MaxTessFactor = MaxTessFactor;
		copy.HasControlPointPhase = true;
		copy.PatchConstants.AddRange(PatchConstants);
		return copy;
	}
}

/// <summary>
/// One fork or join phase of a hull program.
/// </summary>
/// <param name="Program">The phase's instructions and locals.</param>
/// <param name="IsJoin">Whether this is a join phase, which runs after every fork phase and reads their results.</param>
/// <param name="InstanceCount">How many times the phase runs; each instance reads its number from the instance ID.</param>
internal sealed record class UsilHullPhase(UShaderProgram Program, bool IsJoin, int InstanceCount);
