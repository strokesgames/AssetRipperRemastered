using System.Buffers.Binary;

namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// The tokenized program of an SHDR (Shader Model 4) or SHEX (Shader Model 5) chunk.
/// </summary>
/// <remarks>
/// The token layout follows d3d11TokenizedProgramFormat.hpp. Every instruction is decoded within its declared length,
/// so an unknown opcode is kept as an instruction with no operands instead of breaking the rest of the program.
/// </remarks>
internal sealed class ShdrProgram
{
	private ShdrProgram(int majorVersion, int minorVersion, DxbcProgramType programType, IReadOnlyList<ShdrInstruction> instructions)
	{
		MajorVersion = majorVersion;
		MinorVersion = minorVersion;
		ProgramType = programType;
		Instructions = instructions;
	}

	/// <summary>
	/// The shader model major version.
	/// </summary>
	public int MajorVersion { get; }

	/// <summary>
	/// The shader model minor version.
	/// </summary>
	public int MinorVersion { get; }

	/// <summary>
	/// The pipeline stage the program runs in.
	/// </summary>
	public DxbcProgramType ProgramType { get; }

	/// <summary>
	/// The declarations and instructions in program order.
	/// </summary>
	public IReadOnlyList<ShdrInstruction> Instructions { get; }

	/// <summary>
	/// Parses the payload of an SHDR or SHEX chunk.
	/// </summary>
	public static ShdrProgram Parse(byte[] data)
	{
		if (data.Length < 8 || data.Length % 4 != 0)
		{
			throw new DxbcException($"The program chunk has an invalid size of {data.Length} bytes.");
		}

		uint[] tokens = new uint[data.Length / 4];
		for (int i = 0; i < tokens.Length; i++)
		{
			tokens[i] = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i * 4));
		}

		uint versionToken = tokens[0];
		int minor = (int)(versionToken & 0xF);
		int major = (int)((versionToken >> 4) & 0xF);
		DxbcProgramType programType = (DxbcProgramType)((versionToken >> 16) & 0xFFFF);
		uint declaredLength = tokens[1];
		int length = declaredLength <= tokens.Length ? (int)declaredLength : tokens.Length;

		ShdrTokenReader reader = new(tokens, 2, length);
		List<ShdrInstruction> instructions = [];
		while (reader.Position < length)
		{
			instructions.Add(ShdrInstruction.Read(reader, programType));
		}
		return new ShdrProgram(major, minor, programType, instructions);
	}
}

/// <summary>
/// A bounds-checked reader over program tokens.
/// </summary>
internal sealed class ShdrTokenReader
{
	private readonly uint[] data;
	private int end;

	/// <summary>
	/// Creates a reader over <paramref name="tokens"/> from <paramref name="position"/> up to <paramref name="limit"/>.
	/// </summary>
	public ShdrTokenReader(uint[] tokens, int position, int limit)
	{
		data = tokens;
		Position = position;
		end = Math.Min(limit, tokens.Length);
	}

	/// <summary>
	/// The index of the next token.
	/// </summary>
	public int Position { get; set; }

	/// <summary>
	/// The index after the last readable token.
	/// </summary>
	public int Limit
	{
		get => end;
		set => end = Math.Min(value, data.Length);
	}

	/// <summary>
	/// Whether another token can be read.
	/// </summary>
	public bool HasMore => Position < end;

	/// <summary>
	/// Reads one token.
	/// </summary>
	public uint Read()
	{
		if (Position >= end)
		{
			throw new DxbcException($"Unexpected end of instruction at token {Position}.");
		}
		return data[Position++];
	}
}

/// <summary>
/// One declaration or instruction.
/// </summary>
internal sealed class ShdrInstruction
{
	private const int CustomDataImmediateConstantBuffer = 3;

	private ShdrInstruction(uint token, Opcode opcode)
	{
		Token = token;
		Opcode = opcode;
	}

	/// <summary>
	/// The opcode token.
	/// </summary>
	public uint Token { get; }

	/// <summary>
	/// The opcode.
	/// </summary>
	public Opcode Opcode { get; }

	/// <summary>
	/// The opcode-specific control bits 11 to 23 of the opcode token.
	/// </summary>
	public uint Controls => (Token >> 11) & 0x1FFF;

	/// <summary>
	/// Whether the result is clamped to [0, 1].
	/// </summary>
	public bool Saturate => (Token & 0x2000) != 0;

	/// <summary>
	/// For conditional instructions (if, breakc, continuec, retc, discard, callc): true when the test is "nonzero".
	/// </summary>
	public bool TestNonZero => (Token & 0x40000) != 0;

	/// <summary>
	/// The return type of resinfo (0 = float, 1 = 1/float, 2 = uint) or sampleinfo (0 = float, 2 = uint).
	/// </summary>
	public int ResInfoReturnType => (int)((Token >> 11) & 0x3);

	/// <summary>
	/// The signed texel offsets of sample_aoffimmi and ld_aoffimmi.
	/// </summary>
	public int OffsetU { get; private set; }

	/// <summary>
	/// The signed V texel offset.
	/// </summary>
	public int OffsetV { get; private set; }

	/// <summary>
	/// The signed W texel offset.
	/// </summary>
	public int OffsetW { get; private set; }

	/// <summary>
	/// Whether any texel offset is set.
	/// </summary>
	public bool HasOffset => OffsetU != 0 || OffsetV != 0 || OffsetW != 0;

	/// <summary>
	/// The resource dimension from an extended opcode token, used by SM5 load and gather instructions.
	/// </summary>
	public ResourceDimension ExtendedResourceDimension { get; private set; }

	/// <summary>
	/// The per-component return types from an extended opcode token, or null.
	/// </summary>
	public ResourceReturnType[]? ExtendedReturnTypes { get; private set; }

	/// <summary>
	/// The operands. Empty for declarations whose payload is in <see cref="Declaration"/>.
	/// </summary>
	public List<ShdrOperand> Operands { get; } = [];

	/// <summary>
	/// The decoded declaration, or null for instructions.
	/// </summary>
	public ShdrDeclaration? Declaration { get; private set; }

	/// <summary>
	/// Whether the opcode is a declaration.
	/// </summary>
	public bool IsDeclaration => IsDeclarationOpcode(Opcode);

	/// <summary>
	/// Reads one instruction and moves the reader past it.
	/// </summary>
	public static ShdrInstruction Read(ShdrTokenReader reader, DxbcProgramType programType)
	{
		int start = reader.Position;
		int outerLimit = reader.Limit;
		uint token = reader.Read();
		Opcode opcode = (Opcode)(token & 0x7FF);
		ShdrInstruction instruction = new(token, opcode);

		int length;
		if (opcode == Opcode.customdata)
		{
			// Custom data stores its total length, including both header tokens, in the second token.
			uint totalLength = reader.Read();
			if (totalLength < 2 || totalLength > (uint)(outerLimit - start))
			{
				throw new DxbcException($"Custom data at token {start} has an invalid length of {totalLength}.");
			}
			length = (int)totalLength;
			reader.Limit = start + length;
			int dataClass = (int)(token >> 11);
			int dwordCount = length - 2;
			uint[] payload = new uint[dwordCount];
			for (int i = 0; i < dwordCount; i++)
			{
				payload[i] = reader.Read();
			}
			ShdrDeclaration declaration = new();
			declaration.CustomDataClass = dataClass;
			declaration.CustomData = payload;
			declaration.IsImmediateConstantBuffer = dataClass == CustomDataImmediateConstantBuffer;
			instruction.Declaration = declaration;
		}
		else
		{
			length = (int)((token >> 24) & 0x7F);
			if (length == 0 || length > outerLimit - start)
			{
				throw new DxbcException($"Instruction {opcode} at token {start} has an invalid length of {length}.");
			}
			reader.Limit = start + length;

			bool extended = (token & 0x80000000) != 0;
			while (extended)
			{
				uint extendedToken = reader.Read();
				extended = (extendedToken & 0x80000000) != 0;
				instruction.ReadExtendedOpcode(extendedToken);
			}

			if (IsDeclarationOpcode(opcode))
			{
				instruction.Declaration = ShdrDeclaration.Read(reader, instruction, programType);
			}
			else
			{
				while (reader.HasMore)
				{
					instruction.Operands.Add(ShdrOperand.Read(reader));
				}
			}
		}

		reader.Limit = outerLimit;
		reader.Position = start + length;
		return instruction;
	}

	private void ReadExtendedOpcode(uint extendedToken)
	{
		switch (extendedToken & 0x3F)
		{
			case 1:
				// Sample controls: three signed 4-bit texel offsets.
				OffsetU = SignExtend4((extendedToken >> 9) & 0xF);
				OffsetV = SignExtend4((extendedToken >> 13) & 0xF);
				OffsetW = SignExtend4((extendedToken >> 17) & 0xF);
				break;
			case 2:
				ExtendedResourceDimension = (ResourceDimension)((extendedToken >> 6) & 0x1F);
				break;
			case 3:
				ExtendedReturnTypes =
				[
					(ResourceReturnType)((extendedToken >> 6) & 0xF),
					(ResourceReturnType)((extendedToken >> 10) & 0xF),
					(ResourceReturnType)((extendedToken >> 14) & 0xF),
					(ResourceReturnType)((extendedToken >> 18) & 0xF),
				];
				break;
		}
	}

	/// <summary>
	/// Sign-extends a 4-bit two's complement value.
	/// </summary>
	public static int SignExtend4(uint value)
	{
		int result = (int)(value & 0xF);
		return result >= 8 ? result - 16 : result;
	}

	/// <summary>
	/// Whether <paramref name="opcode"/> is a declaration.
	/// </summary>
	public static bool IsDeclarationOpcode(Opcode opcode)
	{
		return opcode switch
		{
			Opcode.dcl_resource or
			Opcode.dcl_constantbuffer or
			Opcode.dcl_sampler or
			Opcode.dcl_indexrange or
			Opcode.dcl_outputtopology or
			Opcode.dcl_inputprimitive or
			Opcode.dcl_maxout or
			Opcode.dcl_tessellator_paritioning or
			Opcode.dcl_tessellator_domain or
			Opcode.dcl_tessellator_output_primitive or
			Opcode.dcl_thread_group or
			Opcode.dcl_input or
			Opcode.dcl_input_siv or
			Opcode.dcl_input_ps or
			Opcode.dcl_input_sgv or
			Opcode.dcl_input_ps_sgv or
			Opcode.dcl_input_ps_siv or
			Opcode.dcl_output or
			Opcode.dcl_output_sgv or
			Opcode.dcl_output_siv or
			Opcode.dcl_temps or
			Opcode.dcl_indexableTemp or
			Opcode.dcl_globalFlags or
			Opcode.dcl_interface or
			Opcode.dcl_function_body or
			Opcode.dcl_function_table or
			Opcode.dcl_input_control_point_count or
			Opcode.dcl_output_control_point_count or
			Opcode.hs_decls or
			Opcode.hs_join_phase or
			Opcode.hs_fork_phase or
			Opcode.hs_control_point_phase or
			Opcode.dcl_hs_fork_phase_instance_count or
			Opcode.dcl_hs_join_phase_instance_count or
			Opcode.customdata or
			Opcode.dcl_hs_max_tessfactor or
			Opcode.dcl_uav_typed or
			Opcode.dcl_uav_raw or
			Opcode.dcl_uav_structured or
			Opcode.dcl_resource_structured or
			Opcode.dcl_resource_raw or
			Opcode.dcl_tgsm_structured or
			Opcode.dcl_tgsm_raw or
			Opcode.dcl_stream or
			Opcode.dcl_gsinstances => true,
			_ => false,
		};
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		string name = Saturate ? $"{Opcode}_sat" : Opcode.ToString();
		if (Operands.Count == 0)
		{
			return name;
		}
		return $"{name} {string.Join(", ", Operands)}";
	}
}

/// <summary>
/// One operand of an instruction or declaration.
/// </summary>
internal sealed class ShdrOperand
{
	private static readonly char[] ComponentNames = ['x', 'y', 'z', 'w'];

	/// <summary>
	/// The register file or special operand.
	/// </summary>
	public Operand Type { get; private set; }

	/// <summary>
	/// The number of components: 0, 1 or 4.
	/// </summary>
	public int ComponentCount { get; private set; }

	/// <summary>
	/// For 4-component operands: 0 = write mask, 1 = swizzle, 2 = single component select.
	/// </summary>
	public int SelectionMode { get; private set; }

	/// <summary>
	/// The selected components. In mask mode the written components in order; in swizzle mode four entries; in select mode one entry.
	/// </summary>
	public int[] Swizzle { get; private set; } = [];

	/// <summary>
	/// Whether the source value is negated.
	/// </summary>
	public bool Negate { get; private set; }

	/// <summary>
	/// Whether the absolute value of the source is used.
	/// </summary>
	public bool Absolute { get; private set; }

	/// <summary>
	/// The minimum precision from the extended operand token (0 = default).
	/// </summary>
	public int MinPrecision { get; private set; }

	/// <summary>
	/// The raw bits of each 32-bit immediate lane. The type (float, int or uint) depends on the instruction.
	/// </summary>
	public uint[] ImmediateBits { get; private set; } = [];

	/// <summary>
	/// The raw bits of each 64-bit immediate lane.
	/// </summary>
	public ulong[] Immediate64Bits { get; private set; } = [];

	/// <summary>
	/// The index representation of each dimension.
	/// </summary>
	public OperandIndex[] IndexRepresentations { get; private set; } = [];

	/// <summary>
	/// The immediate part of each index dimension (0 for purely relative indices).
	/// </summary>
	public long[] IndexValues { get; private set; } = [];

	/// <summary>
	/// The relative register of each index dimension, or null.
	/// </summary>
	public ShdrOperand?[] RelativeIndices { get; private set; } = [];

	/// <summary>
	/// The number of index dimensions.
	/// </summary>
	public int IndexDimension => IndexValues.Length;

	/// <summary>
	/// The immediate value of index <paramref name="dimension"/> as an int, or 0 when the dimension does not exist.
	/// </summary>
	public int GetIndex(int dimension)
	{
		return dimension < IndexValues.Length ? unchecked((int)IndexValues[dimension]) : 0;
	}

	/// <summary>
	/// The relative register of index <paramref name="dimension"/>, or null.
	/// </summary>
	public ShdrOperand? GetRelative(int dimension)
	{
		return dimension < RelativeIndices.Length ? RelativeIndices[dimension] : null;
	}

	/// <summary>
	/// Reads one operand, including its relative index operands.
	/// </summary>
	public static ShdrOperand Read(ShdrTokenReader reader)
	{
		uint token = reader.Read();
		ShdrOperand operand = new();
		operand.Type = (Operand)((token >> 12) & 0xFF);
		int componentCode = (int)(token & 0x3);
		operand.ComponentCount = componentCode switch
		{
			0 => 0,
			1 => 1,
			2 => 4,
			_ => throw new DxbcException("N-component operands are not supported."),
		};

		if (operand.ComponentCount == 4)
		{
			operand.SelectionMode = (int)((token >> 2) & 0x3);
			switch (operand.SelectionMode)
			{
				case 0:
					{
						uint mask = (token >> 4) & 0xF;
						List<int> components = new(4);
						for (int i = 0; i < 4; i++)
						{
							if (((mask >> i) & 1) != 0)
							{
								components.Add(i);
							}
						}
						operand.Swizzle = [.. components];
					}
					break;
				case 1:
					operand.Swizzle =
					[
						(int)((token >> 4) & 3),
						(int)((token >> 6) & 3),
						(int)((token >> 8) & 3),
						(int)((token >> 10) & 3),
					];
					break;
				case 2:
					operand.Swizzle = [(int)((token >> 4) & 3)];
					break;
				default:
					throw new DxbcException($"Invalid component selection mode {operand.SelectionMode}.");
			}
		}

		bool extended = (token & 0x80000000) != 0;
		while (extended)
		{
			uint extendedToken = reader.Read();
			extended = (extendedToken & 0x80000000) != 0;
			if ((extendedToken & 0x3F) == 1)
			{
				uint modifier = (extendedToken >> 6) & 0xFF;
				operand.Negate = (modifier & 1) != 0;
				operand.Absolute = (modifier & 2) != 0;
				operand.MinPrecision = (int)((extendedToken >> 14) & 0x7);
			}
		}

		if (operand.Type == Operand.Immediate32)
		{
			int count = Math.Max(operand.ComponentCount, 1);
			uint[] bits = new uint[count];
			for (int i = 0; i < count; i++)
			{
				bits[i] = reader.Read();
			}
			operand.ImmediateBits = bits;
		}
		else if (operand.Type == Operand.Immediate64)
		{
			int count = operand.ComponentCount == 4 ? 2 : Math.Max(operand.ComponentCount, 1);
			ulong[] bits = new ulong[count];
			for (int i = 0; i < count; i++)
			{
				ulong low = reader.Read();
				ulong high = reader.Read();
				bits[i] = low | (high << 32);
			}
			operand.Immediate64Bits = bits;
		}

		int dimensions = (int)((token >> 20) & 0x3);
		operand.IndexRepresentations = new OperandIndex[dimensions];
		operand.IndexValues = new long[dimensions];
		operand.RelativeIndices = new ShdrOperand?[dimensions];
		for (int i = 0; i < dimensions; i++)
		{
			OperandIndex representation = (OperandIndex)((token >> (22 + 3 * i)) & 0x7);
			operand.IndexRepresentations[i] = representation;
			switch (representation)
			{
				case OperandIndex.Immediate32:
					operand.IndexValues[i] = reader.Read();
					break;
				case OperandIndex.Immediate64:
					operand.IndexValues[i] = ReadInt64(reader);
					break;
				case OperandIndex.IndexRelative:
					operand.RelativeIndices[i] = Read(reader);
					break;
				case OperandIndex.Immediate32Relative:
					operand.IndexValues[i] = reader.Read();
					operand.RelativeIndices[i] = Read(reader);
					break;
				case OperandIndex.Immediate64Relative:
					operand.IndexValues[i] = ReadInt64(reader);
					operand.RelativeIndices[i] = Read(reader);
					break;
				default:
					throw new DxbcException($"Unsupported operand index representation {representation}.");
			}
		}

		return operand;
	}

	private static long ReadInt64(ShdrTokenReader reader)
	{
		ulong low = reader.Read();
		ulong high = reader.Read();
		return unchecked((long)(low | (high << 32)));
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		string prefix = Type switch
		{
			Operand.Temp => "r",
			Operand.Input => "v",
			Operand.Output => "o",
			Operand.IndexableTemp => "x",
			Operand.Sampler => "s",
			Operand.Resource => "t",
			Operand.ConstantBuffer => "cb",
			Operand.ImmediateConstantBuffer => "icb",
			Operand.UnorderedAccessView => "u",
			Operand.ThreadGroupSharedMemory => "g",
			Operand.Null => "null",
			_ => Type.ToString(),
		};

		string body;
		if (Type == Operand.Immediate32)
		{
			body = $"l({string.Join(", ", ImmediateBits.Select(b => $"0x{b:X8}"))})";
		}
		else
		{
			System.Text.StringBuilder builder = new(prefix);
			for (int i = 0; i < IndexDimension; i++)
			{
				ShdrOperand? relative = RelativeIndices[i];
				string index = relative is null
					? IndexValues[i].ToString(System.Globalization.CultureInfo.InvariantCulture)
					: IndexValues[i] == 0 ? relative.ToString() : $"{relative} + {IndexValues[i].ToString(System.Globalization.CultureInfo.InvariantCulture)}";
				builder.Append(i == 0 && relative is null && Type is not (Operand.ConstantBuffer or Operand.ImmediateConstantBuffer) ? index : $"[{index}]");
			}
			if (Swizzle.Length > 0)
			{
				builder.Append('.');
				foreach (int component in Swizzle)
				{
					builder.Append(ComponentNames[component & 3]);
				}
			}
			body = builder.ToString();
		}

		if (Absolute)
		{
			body = $"|{body}|";
		}
		return Negate ? $"-{body}" : body;
	}
}
