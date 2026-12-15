using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// The geometry, hull and domain shader parts of the DXBC to USIL conversion.
/// </summary>
/// <remarks>
/// <para>
/// Geometry shader vertices and the control points of hull and domain shaders are two-dimensional inputs
/// (<c>v[vertex][register]</c>, <c>vicp</c>, <c>vocp</c>); they become <see cref="UsilOperandType.InputControlPointRegister"/>
/// and <see cref="UsilOperandType.OutputControlPointRegister"/> operands whose array index is the vertex. Patch constants
/// (<c>vpc</c>, and the outputs of fork and join phases) become <see cref="UsilOperandType.PatchConstantRegister"/>
/// operands indexed by register, which keeps the relative indexing that fork phases use for tessellation factors.
/// </para>
/// <para>
/// A hull shader is split at its phase markers: the declarations before the first phase are shared, the control point
/// phase becomes this converter's program, and each fork or join phase becomes its own program in
/// <see cref="UsilStageInfo.Phases"/>, because every phase has its own temporary registers. The phases share the
/// declarations, so the declarations that only their uses show are recovered from all of them together.
/// </para>
/// </remarks>
internal sealed partial class DirectXProgramToUsil
{
	/// <summary>
	/// Whether output operands are patch constants, which is the case in the fork and join phases of a hull shader.
	/// </summary>
	private bool outputsArePatchConstants;

	private UsilStageInfo StageInfo => Shader.StageInfo ??= new UsilStageInfo();

	/// <summary>
	/// Whether the program is a geometry, hull or domain program.
	/// </summary>
	private bool IsGeometryOrTessellationStage => Shader.ShaderFunctionType is UShaderFunctionType.Geometry or UShaderFunctionType.Hull or UShaderFunctionType.Domain;

	private void ConvertHull()
	{
		List<ShdrInstruction> shared = [];
		List<ShdrInstruction>? controlPoint = null;
		List<(List<ShdrInstruction> Instructions, bool IsJoin)> phases = [];
		List<ShdrInstruction> current = shared;
		foreach (ShdrInstruction instruction in container.Program.Instructions)
		{
			switch (instruction.Opcode)
			{
				case Opcode.hs_decls:
					current = shared;
					break;
				case Opcode.hs_control_point_phase:
					controlPoint = [];
					current = controlPoint;
					break;
				case Opcode.hs_fork_phase:
				case Opcode.hs_join_phase:
					current = [];
					phases.Add((current, instruction.Opcode == Opcode.hs_join_phase));
					break;
				default:
					current.Add(instruction);
					break;
			}
		}

		UsilStageInfo info = StageInfo;
		info.HasControlPointPhase = controlPoint is not null;
		foreach (ShdrInstruction instruction in shared)
		{
			ConvertInstruction(instruction);
		}
		foreach (ShdrInstruction instruction in controlPoint ?? [])
		{
			ConvertInstruction(instruction);
		}
		ConvertSignature(container.InputSignature, false);
		ConvertSignature(container.OutputSignature, true);
		ConvertStageSignatures();

		List<DirectXProgramToUsil> converters = [this];
		foreach ((List<ShdrInstruction> instructions, bool isJoin) in phases)
		{
			DirectXProgramToUsil phase = new(container);
			phase.outputsArePatchConstants = true;
			phase.Shader.ShaderFunctionType = UShaderFunctionType.Hull;
			foreach (ShdrInstruction instruction in shared)
			{
				// The resources, constant buffers and immediate constants are declared once for all phases.
				if (!IsStageDeclaration(instruction.Opcode))
				{
					phase.ConvertInstruction(instruction);
				}
			}
			int instanceCount = 1;
			foreach (ShdrInstruction instruction in instructions)
			{
				if (instruction.Opcode is Opcode.dcl_hs_fork_phase_instance_count or Opcode.dcl_hs_join_phase_instance_count)
				{
					instanceCount = Math.Max(instruction.Declaration?.Count ?? 1, 1);
				}
				phase.ConvertInstruction(instruction);
			}
			info.Phases.Add(new UsilHullPhase(phase.Shader, isJoin, instanceCount));
			converters.Add(phase);
		}

		// The phases are written with the control point program's declarations, so the uses in all of them decide the views.
		ResolveMemoryAccessesTogether(converters);
		foreach (DirectXProgramToUsil phase in converters.Skip(1))
		{
			Shader.UnsupportedInstructions.AddRange(phase.Shader.UnsupportedInstructions);
		}
	}

	/// <summary>
	/// Adds the patch constant signature of hull and domain shaders and the output streams of geometry shaders.
	/// </summary>
	private void ConvertStageSignatures()
	{
		switch (Shader.ShaderFunctionType)
		{
			case UShaderFunctionType.Hull:
			case UShaderFunctionType.Domain:
				{
					UsilStageInfo info = StageInfo;
					bool isOutput = Shader.ShaderFunctionType == UShaderFunctionType.Hull;
					foreach (DxbcSignatureElement element in container.PatchConstantSignature?.Elements ?? [])
					{
						info.PatchConstants.Add(CreateInputOutput(element, isOutput));
					}
				}
				break;
			case UShaderFunctionType.Geometry:
				if (container.OutputSignature.Elements.Any(e => e.Stream != 0))
				{
					foreach (DxbcSignatureElement element in container.OutputSignature.Elements)
					{
						StageInfo.OutputStreams.Add(element.Stream);
					}
				}
				break;
		}
	}

	/// <summary>
	/// Whether <paramref name="opcode"/> declares a property of the stage rather than a resource.
	/// </summary>
	private static bool IsStageDeclaration(Opcode opcode)
	{
		return opcode is Opcode.dcl_inputprimitive or Opcode.dcl_outputtopology or Opcode.dcl_maxout or Opcode.dcl_gsinstances
			or Opcode.dcl_stream or Opcode.dcl_input_control_point_count or Opcode.dcl_output_control_point_count
			or Opcode.dcl_tessellator_domain or Opcode.dcl_tessellator_paritioning or Opcode.dcl_tessellator_output_primitive
			or Opcode.dcl_hs_max_tessfactor;
	}

	private void DeclareStage(ShdrInstruction inst)
	{
		ShdrDeclaration declaration = inst.Declaration!;
		UsilStageInfo info = StageInfo;
		switch (inst.Opcode)
		{
			case Opcode.dcl_inputprimitive:
				(info.InputPrimitive, info.InputVertexCount) = GetInputPrimitive(declaration.InputPrimitive);
				break;
			case Opcode.dcl_outputtopology:
				info.OutputStreamType = declaration.OutputTopology switch
				{
					PrimitiveTopology.linelist or PrimitiveTopology.linestrip => "LineStream",
					PrimitiveTopology.trianglelist or PrimitiveTopology.trianglestrip => "TriangleStream",
					_ => "PointStream",
				};
				break;
			case Opcode.dcl_maxout:
				info.MaxVertexCount = declaration.Count;
				break;
			case Opcode.dcl_gsinstances:
				info.InstanceCount = declaration.Count;
				break;
			case Opcode.dcl_stream:
				info.Streams.Add(declaration.Operand?.GetIndex(0) ?? 0);
				break;
			case Opcode.dcl_input_control_point_count:
				info.InputControlPointCount = declaration.Count;
				break;
			case Opcode.dcl_output_control_point_count:
				info.OutputControlPointCount = declaration.Count;
				break;
			case Opcode.dcl_tessellator_domain:
				info.Domain = declaration.TessellatorDomain switch
				{
					TessDomain.domain_isoline => "isoline",
					TessDomain.domain_quad => "quad",
					_ => "tri",
				};
				break;
			case Opcode.dcl_tessellator_paritioning:
				info.Partitioning = declaration.TessellatorPartitioning switch
				{
					TessPartitioning.pow2 => "pow2",
					TessPartitioning.fractional_odd => "fractional_odd",
					TessPartitioning.fractional_even => "fractional_even",
					_ => "integer",
				};
				break;
			case Opcode.dcl_tessellator_output_primitive:
				info.OutputTopology = declaration.TessellatorOutputPrimitive switch
				{
					TessOutputPrimitive.point => "point",
					TessOutputPrimitive.line => "line",
					TessOutputPrimitive.triangle_ccw => "triangle_ccw",
					_ => "triangle_cw",
				};
				break;
			case Opcode.dcl_hs_max_tessfactor:
				info.MaxTessFactor = declaration.MaxTessFactor;
				break;
		}
	}

	/// <summary>
	/// The HLSL keyword and vertex count of a geometry shader input primitive; patches have no keyword.
	/// </summary>
	internal static (string Keyword, int VertexCount) GetInputPrimitive(Primitive primitive)
	{
		return primitive switch
		{
			Primitive.point => ("point", 1),
			Primitive.line => ("line", 2),
			Primitive.triangle => ("triangle", 3),
			Primitive.lineadj => ("lineadj", 4),
			Primitive.triangleadj => ("triangleadj", 6),
			>= Primitive.patch1 and <= Primitive.patch32 => (string.Empty, primitive - Primitive.patch1 + 1),
			_ => throw new DxbcException($"The geometry shader input primitive {primitive} is not supported."),
		};
	}

	private void StreamInstruction(ShdrInstruction inst, UsilInstructionType type)
	{
		// Shader Model 4 has no stream operand; its only stream is 0.
		int stream = inst.Operands.Count > 0 && inst.Operands[0].Type == Operand.Stream ? inst.Operands[0].GetIndex(0) : 0;
		UsilInstruction usilInst = new();
		usilInst.InstructionType = type;
		usilInst.SrcOperands.Add(new UsilOperand(stream));
		Instructions.Add(usilInst);
	}

	private void FillControlPoint(UsilOperand result, ShdrOperand source, UsilOperandType type)
	{
		if (source.GetRelative(1) is not null)
		{
			throw new DxbcException("A relative register index into control points is not supported.");
		}
		result.OperandType = type;
		result.RegisterIndex = source.GetIndex(1);
		result.ArrayIndex = source.GetIndex(0);
		if (source.GetRelative(0) is { } relative)
		{
			result.ArrayRelative = Fill(relative, relative.Swizzle, ImmediateKind.Int);
		}
	}

	private void FillPatchConstant(UsilOperand result, ShdrOperand source)
	{
		result.OperandType = UsilOperandType.PatchConstantRegister;
		result.ArrayIndex = source.GetIndex(0);
		if (source.GetRelative(0) is { } relative)
		{
			result.ArrayRelative = Fill(relative, relative.Swizzle, ImmediateKind.Int);
		}
	}
}
