using AssetRipper.ShaderDecompiler.Dxil.Llvm;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// The stage properties of a DXIL entry point: the geometry, hull and domain shader states and the thread group size of
/// a compute shader.
/// </summary>
/// <remarks>
/// <para>
/// They are the fifth operand of the <c>dx.entryPoints</c> tuple, a list of tag and value pairs (DxilMDHelper in DXC):
/// tag 1 is the geometry shader state (input primitive, maximum vertex count, active stream mask, output topology,
/// instance count), tag 2 the domain shader state (domain, input control point count), tag 3 the hull shader state
/// (patch constant function, input and output control point counts, domain, partitioning, output primitive, maximum
/// tessellation factor) and tag 4 the thread group size.
/// </para>
/// <para>
/// The enumerations keep DXIL's numbering, which for the input primitive is the same as DXBC's
/// (<see cref="DirectX.Primitive"/>): 1 point, 2 line, 3 triangle, 6 line with adjacency, 7 triangle with adjacency and
/// 8 to 39 patches of 1 to 32 control points.
/// </para>
/// </remarks>
internal sealed class DxilStageProperties
{
	private const int GeometryStateTag = 1;
	private const int DomainStateTag = 2;
	private const int HullStateTag = 3;
	private const int NumThreadsTag = 4;

	/// <summary>
	/// The geometry shader input primitive, or 0.
	/// </summary>
	public int InputPrimitive { get; private set; }

	/// <summary>
	/// The maximum number of vertices a geometry shader emits.
	/// </summary>
	public int MaxVertexCount { get; private set; }

	/// <summary>
	/// The streams a geometry shader writes, one bit per stream.
	/// </summary>
	public int ActiveStreamMask { get; private set; }

	/// <summary>
	/// The geometry shader output topology: 1 point list, 2 line list, 3 line strip, 4 triangle list, 5 triangle strip, or 0.
	/// </summary>
	public int OutputTopology { get; private set; }

	/// <summary>
	/// The number of geometry shader instances.
	/// </summary>
	public int InstanceCount { get; private set; }

	/// <summary>
	/// The tessellator domain: 1 isoline, 2 tri, 3 quad, or 0.
	/// </summary>
	public int TessellatorDomain { get; private set; }

	/// <summary>
	/// The tessellator partitioning: 1 integer, 2 pow2, 3 fractional odd, 4 fractional even, or 0.
	/// </summary>
	public int TessellatorPartitioning { get; private set; }

	/// <summary>
	/// The tessellator output primitive: 1 point, 2 line, 3 triangle clockwise, 4 triangle counterclockwise, or 0.
	/// </summary>
	public int TessellatorOutputPrimitive { get; private set; }

	/// <summary>
	/// The number of input control points of a hull or domain shader.
	/// </summary>
	public int InputControlPointCount { get; private set; }

	/// <summary>
	/// The number of output control points of a hull shader.
	/// </summary>
	public int OutputControlPointCount { get; private set; }

	/// <summary>
	/// The maximum tessellation factor of a hull shader, or null.
	/// </summary>
	public float? MaxTessFactor { get; private set; }

	/// <summary>
	/// The patch constant function of a hull shader, or null.
	/// </summary>
	public LlvmFunction? PatchConstantFunction { get; private set; }

	/// <summary>
	/// The thread group size of a compute shader, or empty.
	/// </summary>
	public int[] ThreadGroupSize { get; private set; } = [];

	/// <summary>
	/// Reads the property list of an entry point; a missing list gives no properties.
	/// </summary>
	public static DxilStageProperties Read(LlvmMetadataNode? list)
	{
		DxilStageProperties properties = new();
		if (list is null)
		{
			return properties;
		}
		for (int i = 0; i + 1 < list.Operands.Length; i += 2)
		{
			LlvmMetadataNode? state = list.GetNode(i + 1);
			switch (list.GetInteger(i, -1))
			{
				case GeometryStateTag when state is not null:
					properties.InputPrimitive = (int)state.GetInteger(0);
					properties.MaxVertexCount = (int)state.GetInteger(1);
					properties.ActiveStreamMask = (int)state.GetInteger(2);
					properties.OutputTopology = (int)state.GetInteger(3);
					properties.InstanceCount = (int)state.GetInteger(4);
					break;
				case DomainStateTag when state is not null:
					properties.TessellatorDomain = (int)state.GetInteger(0);
					properties.InputControlPointCount = (int)state.GetInteger(1);
					break;
				case HullStateTag when state is not null:
					properties.PatchConstantFunction = state.Get(0) is LlvmMetadataValue { Value: LlvmFunction function } ? function : null;
					properties.InputControlPointCount = (int)state.GetInteger(1);
					properties.OutputControlPointCount = (int)state.GetInteger(2);
					properties.TessellatorDomain = (int)state.GetInteger(3);
					properties.TessellatorPartitioning = (int)state.GetInteger(4);
					properties.TessellatorOutputPrimitive = (int)state.GetInteger(5);
					properties.MaxTessFactor = state.Get(6) is LlvmMetadataValue { Value: LlvmConstant { Kind: LlvmConstantKind.Float } factor }
						? BitConverter.Int32BitsToSingle(unchecked((int)factor.GetRegisterBits()))
						: null;
					break;
				case NumThreadsTag when state is not null:
					properties.ThreadGroupSize = [(int)state.GetInteger(0, 1), (int)state.GetInteger(1, 1), (int)state.GetInteger(2, 1)];
					break;
			}
		}
		return properties;
	}

	/// <summary>
	/// The HLSL keyword of the tessellator domain, or empty.
	/// </summary>
	public string DomainKeyword => TessellatorDomain switch
	{
		1 => "isoline",
		2 => "tri",
		3 => "quad",
		_ => string.Empty,
	};

	/// <summary>
	/// The HLSL keyword of the tessellator partitioning, or empty.
	/// </summary>
	public string PartitioningKeyword => TessellatorPartitioning switch
	{
		1 => "integer",
		2 => "pow2",
		3 => "fractional_odd",
		4 => "fractional_even",
		_ => string.Empty,
	};

	/// <summary>
	/// The HLSL keyword of the tessellator output primitive, or empty.
	/// </summary>
	public string OutputPrimitiveKeyword => TessellatorOutputPrimitive switch
	{
		1 => "point",
		2 => "line",
		3 => "triangle_cw",
		4 => "triangle_ccw",
		_ => string.Empty,
	};

	/// <summary>
	/// The HLSL stream type of the geometry shader output topology, or empty.
	/// </summary>
	public string OutputStreamType => OutputTopology switch
	{
		1 => "PointStream",
		2 or 3 => "LineStream",
		4 or 5 => "TriangleStream",
		_ => string.Empty,
	};
}
