namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// The payload of a declaration instruction.
/// </summary>
/// <remarks>
/// Only the fields that belong to the declaration's opcode are set; the others keep their defaults.
/// </remarks>
internal sealed class ShdrDeclaration
{
	private static readonly string[] SystemValueNames =
	[
		"undefined",
		"position",
		"clip_distance",
		"cull_distance",
		"rendertarget_array_index",
		"viewport_array_index",
		"vertex_id",
		"primitive_id",
		"instance_id",
		"is_front_face",
		"sampleIndex",
		"finalQuadUeq0EdgeTessFactor",
		"finalQuadVeq0EdgeTessFactor",
		"finalQuadUeq1EdgeTessFactor",
		"finalQuadVeq1EdgeTessFactor",
		"finalQuadUInsideTessFactor",
		"finalQuadVInsideTessFactor",
		"finalTriUeq0EdgeTessFactor",
		"finalTriVeq0EdgeTessFactor",
		"finalTriWeq0EdgeTessFactor",
		"finalTriInsideTessFactor",
		"finalLineDetailTessFactor",
		"finalLineDensityTessFactor",
	];

	/// <summary>
	/// The declared register, for declarations that have one.
	/// </summary>
	public ShdrOperand? Operand { get; set; }

	/// <summary>
	/// The resource or UAV dimension.
	/// </summary>
	public ResourceDimension ResourceDimension { get; set; }

	/// <summary>
	/// The sample count of multisampled resources.
	/// </summary>
	public int SampleCount { get; set; }

	/// <summary>
	/// The per-component return types of typed resources and UAVs.
	/// </summary>
	public ResourceReturnType[] ReturnTypes { get; set; } = [];

	/// <summary>
	/// The constant buffer access pattern.
	/// </summary>
	public ConstantBufferType ConstantBufferType { get; set; }

	/// <summary>
	/// The sampler mode (default or comparison).
	/// </summary>
	public SamplerMode SamplerMode { get; set; }

	/// <summary>
	/// The interpolation mode of pixel shader inputs.
	/// </summary>
	public InterpolationMode Interpolation { get; set; }

	/// <summary>
	/// The system value number of siv/sgv declarations.
	/// </summary>
	public int SystemValue { get; set; } = -1;

	/// <summary>
	/// The name of <see cref="SystemValue"/>, or "unknown_N" when it is outside the known table.
	/// </summary>
	public string SystemValueName => SystemValue < 0 ? string.Empty : SystemValue < SystemValueNames.Length ? SystemValueNames[SystemValue] : $"unknown_{SystemValue}";

	/// <summary>
	/// The number of temporary registers (dcl_temps).
	/// </summary>
	public int TempCount { get; set; }

	/// <summary>
	/// The indexable temp register number (dcl_indexableTemp).
	/// </summary>
	public int IndexableTempRegister { get; set; }

	/// <summary>
	/// The number of elements of the indexable temp array.
	/// </summary>
	public int IndexableTempCount { get; set; }

	/// <summary>
	/// The number of components of each indexable temp element.
	/// </summary>
	public int IndexableTempComponents { get; set; }

	/// <summary>
	/// The structure stride of structured buffers and thread group memory.
	/// </summary>
	public int Stride { get; set; }

	/// <summary>
	/// The element or byte count of thread group memory and index ranges; also the count of dcl_maxout, dcl_gsinstances,
	/// the control point count declarations and the hull shader phase instance counts.
	/// </summary>
	public int Count { get; set; }

	/// <summary>
	/// The input primitive of a geometry shader (dcl_inputprimitive).
	/// </summary>
	public Primitive InputPrimitive { get; set; }

	/// <summary>
	/// The output topology of a geometry shader (dcl_outputtopology).
	/// </summary>
	public PrimitiveTopology OutputTopology { get; set; }

	/// <summary>
	/// The tessellator domain (dcl_tessellator_domain).
	/// </summary>
	public TessDomain TessellatorDomain { get; set; }

	/// <summary>
	/// The tessellator partitioning (dcl_tessellator_partitioning).
	/// </summary>
	public TessPartitioning TessellatorPartitioning { get; set; }

	/// <summary>
	/// The tessellator output primitive (dcl_tessellator_output_primitive).
	/// </summary>
	public TessOutputPrimitive TessellatorOutputPrimitive { get; set; }

	/// <summary>
	/// The maximum tessellation factor of a hull shader (dcl_hs_max_tessfactor).
	/// </summary>
	public float MaxTessFactor { get; set; }

	/// <summary>
	/// The global flags (dcl_globalFlags).
	/// </summary>
	public int GlobalFlags { get; set; }

	/// <summary>
	/// The thread group size of compute shaders.
	/// </summary>
	public int[] ThreadGroupSize { get; set; } = [];

	/// <summary>
	/// The custom data class (3 = immediate constant buffer).
	/// </summary>
	public int CustomDataClass { get; set; }

	/// <summary>
	/// The raw custom data dwords.
	/// </summary>
	public uint[] CustomData { get; set; } = [];

	/// <summary>
	/// Whether the custom data is an immediate constant buffer.
	/// </summary>
	public bool IsImmediateConstantBuffer { get; set; }

	/// <summary>
	/// Decodes the declaration payload of <paramref name="instruction"/>.
	/// </summary>
	public static ShdrDeclaration Read(ShdrTokenReader reader, ShdrInstruction instruction, DxbcProgramType programType)
	{
		ShdrDeclaration result = new();
		uint token = instruction.Token;
		switch (instruction.Opcode)
		{
			case Opcode.dcl_resource:
				result.ResourceDimension = (ResourceDimension)((token >> 11) & 0x1F);
				result.SampleCount = (int)((token >> 16) & 0x7F);
				result.Operand = ShdrOperand.Read(reader);
				result.ReturnTypes = ReadReturnTypes(reader);
				break;
			case Opcode.dcl_uav_typed:
				result.ResourceDimension = (ResourceDimension)((token >> 11) & 0x1F);
				result.Operand = ShdrOperand.Read(reader);
				result.ReturnTypes = ReadReturnTypes(reader);
				break;
			case Opcode.dcl_constantbuffer:
				result.ConstantBufferType = (ConstantBufferType)((token >> 11) & 0x1);
				result.Operand = ShdrOperand.Read(reader);
				break;
			case Opcode.dcl_sampler:
				result.SamplerMode = (SamplerMode)((token >> 11) & 0xF);
				result.Operand = ShdrOperand.Read(reader);
				break;
			case Opcode.dcl_input:
			case Opcode.dcl_output:
				result.Operand = ShdrOperand.Read(reader);
				break;
			case Opcode.dcl_input_ps:
				result.Interpolation = (InterpolationMode)((token >> 11) & 0xF);
				result.Operand = ShdrOperand.Read(reader);
				break;
			case Opcode.dcl_input_siv:
			case Opcode.dcl_input_sgv:
			case Opcode.dcl_input_ps_siv:
			case Opcode.dcl_input_ps_sgv:
			case Opcode.dcl_output_siv:
			case Opcode.dcl_output_sgv:
				if (instruction.Opcode is Opcode.dcl_input_ps_siv or Opcode.dcl_input_ps_sgv || (instruction.Opcode == Opcode.dcl_input_siv && programType == DxbcProgramType.Pixel))
				{
					result.Interpolation = (InterpolationMode)((token >> 11) & 0xF);
				}
				result.Operand = ShdrOperand.Read(reader);
				result.SystemValue = (int)(reader.Read() & 0xFFFF);
				break;
			case Opcode.dcl_temps:
				result.TempCount = (int)reader.Read();
				break;
			case Opcode.dcl_indexableTemp:
				result.IndexableTempRegister = (int)reader.Read();
				result.IndexableTempCount = (int)reader.Read();
				result.IndexableTempComponents = (int)reader.Read();
				break;
			case Opcode.dcl_globalFlags:
				result.GlobalFlags = (int)((token >> 11) & 0x1FFF);
				break;
			case Opcode.dcl_indexrange:
				result.Operand = ShdrOperand.Read(reader);
				result.Count = (int)reader.Read();
				break;
			case Opcode.dcl_thread_group:
				result.ThreadGroupSize = [(int)reader.Read(), (int)reader.Read(), (int)reader.Read()];
				break;
			case Opcode.dcl_resource_raw:
			case Opcode.dcl_uav_raw:
				result.Operand = ShdrOperand.Read(reader);
				break;
			case Opcode.dcl_resource_structured:
			case Opcode.dcl_uav_structured:
				result.Operand = ShdrOperand.Read(reader);
				result.Stride = (int)reader.Read();
				break;
			case Opcode.dcl_tgsm_raw:
				result.Operand = ShdrOperand.Read(reader);
				result.Count = (int)reader.Read();
				break;
			case Opcode.dcl_tgsm_structured:
				result.Operand = ShdrOperand.Read(reader);
				result.Stride = (int)reader.Read();
				result.Count = (int)reader.Read();
				break;
			// Geometry, hull and domain shader declarations: most keep their value in the opcode token.
			case Opcode.dcl_inputprimitive:
				result.InputPrimitive = (Primitive)((token >> 11) & 0x3F);
				break;
			case Opcode.dcl_outputtopology:
				result.OutputTopology = (PrimitiveTopology)((token >> 11) & 0x3F);
				break;
			case Opcode.dcl_input_control_point_count:
			case Opcode.dcl_output_control_point_count:
				result.Count = (int)((token >> 11) & 0x3F);
				break;
			case Opcode.dcl_tessellator_domain:
				result.TessellatorDomain = (TessDomain)((token >> 11) & 0x3);
				break;
			case Opcode.dcl_tessellator_paritioning:
				result.TessellatorPartitioning = (TessPartitioning)((token >> 11) & 0x7);
				break;
			case Opcode.dcl_tessellator_output_primitive:
				result.TessellatorOutputPrimitive = (TessOutputPrimitive)((token >> 11) & 0x7);
				break;
			case Opcode.dcl_maxout:
			case Opcode.dcl_gsinstances:
			case Opcode.dcl_hs_fork_phase_instance_count:
			case Opcode.dcl_hs_join_phase_instance_count:
				result.Count = (int)reader.Read();
				break;
			case Opcode.dcl_hs_max_tessfactor:
				result.MaxTessFactor = BitConverter.UInt32BitsToSingle(reader.Read());
				break;
			case Opcode.dcl_stream:
				result.Operand = ShdrOperand.Read(reader);
				break;
		}
		return result;
	}

	private static ResourceReturnType[] ReadReturnTypes(ShdrTokenReader reader)
	{
		if (!reader.HasMore)
		{
			return [];
		}
		uint token = reader.Read();
		return
		[
			(ResourceReturnType)(token & 0xF),
			(ResourceReturnType)((token >> 4) & 0xF),
			(ResourceReturnType)((token >> 8) & 0xF),
			(ResourceReturnType)((token >> 12) & 0xF),
		];
	}
}
