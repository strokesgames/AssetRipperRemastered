using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// The optional operands of an image instruction, from its image operands mask.
	/// </summary>
	private sealed class ImageOperands
	{
		public uint? Bias { get; set; }
		public uint? Lod { get; set; }
		public uint? GradientX { get; set; }
		public uint? GradientY { get; set; }
		public uint? ConstOffset { get; set; }
		public uint? Offset { get; set; }
		public uint? Sample { get; set; }
		public bool HasUnsupported { get; set; }
	}

	private static ImageOperands ReadImageOperands(SpirvInstruction instruction, int maskIndex)
	{
		ImageOperands result = new();
		if (maskIndex >= instruction.OperandCount)
		{
			return result;
		}
		SpirvImageOperands mask = (SpirvImageOperands)instruction[maskIndex];
		int next = maskIndex + 1;
		uint Take(ref int position)
		{
			return instruction[position++];
		}

		if (mask.HasFlag(SpirvImageOperands.Bias))
		{
			result.Bias = Take(ref next);
		}
		if (mask.HasFlag(SpirvImageOperands.Lod))
		{
			result.Lod = Take(ref next);
		}
		if (mask.HasFlag(SpirvImageOperands.Grad))
		{
			result.GradientX = Take(ref next);
			result.GradientY = Take(ref next);
		}
		if (mask.HasFlag(SpirvImageOperands.ConstOffset))
		{
			result.ConstOffset = Take(ref next);
		}
		if (mask.HasFlag(SpirvImageOperands.Offset))
		{
			result.Offset = Take(ref next);
		}
		if (mask.HasFlag(SpirvImageOperands.ConstOffsets))
		{
			Take(ref next);
			result.HasUnsupported = true;
		}
		if (mask.HasFlag(SpirvImageOperands.Sample))
		{
			result.Sample = Take(ref next);
		}
		if ((mask & ~(SpirvImageOperands.Bias | SpirvImageOperands.Lod | SpirvImageOperands.Grad | SpirvImageOperands.ConstOffset | SpirvImageOperands.Offset | SpirvImageOperands.ConstOffsets | SpirvImageOperands.Sample)) != 0)
		{
			result.HasUnsupported = true;
		}
		return result;
	}

	/// <summary>
	/// The constant texel offset of an instruction.
	/// </summary>
	private int[]? GetTexelOffset(ImageOperands operands)
	{
		if (operands.ConstOffset is not { } offset)
		{
			return null;
		}
		UsilOperand value = Read(offset);
		if (value.OperandType != UsilOperandType.ImmediateInt)
		{
			return null;
		}
		int[] result = new int[3];
		for (int i = 0; i < Math.Min(3, value.ImmInt.Length); i++)
		{
			result[i] = value.ImmInt[i];
		}
		return result;
	}

	private UsilOperand ResourceOperand(int register, int count, bool writable = false)
	{
		UsilOperand operand = RegisterOperand(writable ? UsilOperandType.UavRegister : UsilOperandType.ResourceRegister, register, Lanes(count));
		return operand;
	}

	private void ConvertImageSample(SpirvInstruction instruction)
	{
		SpirvValue image = GetValue(instruction[2]);
		if (image.Texture < 0 || image.Sampler < 0)
		{
			Unsupported(instruction, "the sampled image is not a known texture and sampler");
			values[instruction[1]] = CreateZero(GetResultType(instruction));
			return;
		}
		bool comparison = instruction.Op is SpirvOp.ImageSampleDrefImplicitLod or SpirvOp.ImageSampleDrefExplicitLod;
		UsilResource? resource = Program.Resources.GetValueOrDefault(image.Texture);
		int coordinates = resource?.SampleCoordinateCount ?? 2;
		UsilOperand address = Read(instruction[3], coordinates);
		int next = 4;
		UsilOperand? reference = null;
		if (comparison)
		{
			reference = Read(instruction[4], 1);
			next = 5;
			comparisonSamplers.Add(image.Sampler);
		}
		ImageOperands operands = ReadImageOperands(instruction, next);
		UsilOperand dest = DefineResult(instruction);
		UsilOperand texture = ResourceOperand(image.Texture, dest.Mask.Length);
		UsilOperand sampler = RegisterOperand(UsilOperandType.SamplerRegister, image.Sampler, Lanes(4));

		UsilInstruction usil;
		if (comparison)
		{
			if (operands.Lod is { } level && !(module.TryGetConstantValue(level, out uint bits) && bits == 0))
			{
				Notes.Add("A comparison sample at a level other than 0 is sampled at level 0.");
			}
			if (operands.GradientX is not null || operands.Bias is not null)
			{
				Notes.Add("A comparison sample with gradients or a bias is sampled without them.");
			}
			usil = instruction.Op == SpirvOp.ImageSampleDrefExplicitLod
				? Emit(UsilInstructionType.SampleComparisonLODZero, dest, address, texture, sampler, reference!)
				: Emit(UsilInstructionType.SampleComparison, dest, address, texture, sampler, reference!);
		}
		else if (operands.GradientX is { } gradientX && operands.GradientY is { } gradientY)
		{
			int gradients = resource?.OffsetCount ?? 2;
			usil = Emit(UsilInstructionType.SampleDerivative, dest, address, texture, sampler, Read(gradientX, gradients), Read(gradientY, gradients));
		}
		else if (operands.Lod is { } lod)
		{
			usil = Emit(UsilInstructionType.SampleLOD, dest, address, texture, sampler, Read(lod, 1));
		}
		else if (operands.Bias is { } bias)
		{
			usil = Emit(UsilInstructionType.SampleLODBias, dest, address, texture, sampler, Read(bias, 1));
		}
		else
		{
			usil = Emit(UsilInstructionType.Sample, dest, address, texture, sampler);
		}
		usil.ConvertsNormalMapToRgb = !comparison && NormalMapTextures.Contains(image.Texture);
		usil.TexelOffset = GetTexelOffset(operands);
		if (operands.Offset is not null || operands.HasUnsupported)
		{
			Unsupported(instruction, "dynamic texel offsets and some image operands are not supported; the sample ignores them");
		}
	}

	private void ConvertImageFetch(SpirvInstruction instruction)
	{
		SpirvValue image = GetValue(instruction[2]);
		if (image.Texture < 0 || !Program.Resources.TryGetValue(image.Texture, out UsilResource? resource))
		{
			Unsupported(instruction, "the image is not a known texture");
			values[instruction[1]] = CreateZero(GetResultType(instruction));
			return;
		}
		ImageOperands operands = ReadImageOperands(instruction, 4);
		bool hasLevel = !resource.IsBuffer && !resource.IsMultisampled;
		int loadCount = resource.LoadCoordinateCount;
		int coordinates = hasLevel ? loadCount - 1 : loadCount;
		UsilOperand address;
		if (hasLevel)
		{
			UsilOperand packed = NewTemporary(loadCount);
			EmitMove(RegisterOperand(UsilOperandType.TempRegister, packed.RegisterIndex, Lanes(coordinates)), Read(instruction[3], coordinates));
			EmitMove(RegisterOperand(UsilOperandType.TempRegister, packed.RegisterIndex, [coordinates]), operands.Lod is { } lod ? Read(lod, 1) : IntImmediate(0));
			address = Copy(packed);
		}
		else
		{
			address = Read(instruction[3], coordinates);
		}
		UsilOperand dest = DefineResult(instruction);
		UsilOperand texture = ResourceOperand(image.Texture, dest.Mask.Length);
		UsilInstruction usil = resource.IsMultisampled
			? Emit(UsilInstructionType.LoadResourceMultisampled, dest, address, texture, operands.Sample is { } sample ? Read(sample, 1) : IntImmediate(0))
			: Emit(UsilInstructionType.LoadResource, dest, address, texture);
		usil.TexelOffset = GetTexelOffset(operands);
		if (operands.Offset is not null || operands.HasUnsupported)
		{
			Unsupported(instruction, "dynamic texel offsets are not supported; the load ignores them");
		}
	}

	private void ConvertImageGather(SpirvInstruction instruction)
	{
		SpirvValue image = GetValue(instruction[2]);
		if (image.Texture < 0 || image.Sampler < 0)
		{
			Unsupported(instruction, "the sampled image is not a known texture and sampler");
			values[instruction[1]] = CreateZero(GetResultType(instruction));
			return;
		}
		UsilResource? resource = Program.Resources.GetValueOrDefault(image.Texture);
		UsilOperand address = Read(instruction[3], resource?.SampleCoordinateCount ?? 2);
		UsilOperand dest = DefineResult(instruction);
		UsilOperand texture = ResourceOperand(image.Texture, dest.Mask.Length);
		UsilOperand sampler = RegisterOperand(UsilOperandType.SamplerRegister, image.Sampler, Lanes(4));
		ImageOperands operands = ReadImageOperands(instruction, 5);
		UsilInstruction usil;
		if (instruction.Op == SpirvOp.ImageDrefGather)
		{
			comparisonSamplers.Add(image.Sampler);
			usil = Emit(UsilInstructionType.GatherComparison, dest, address, texture, sampler, Read(instruction[4], 1), new UsilOperand(0));
			NeedsShaderModel5 = true;
		}
		else
		{
			int channel = module.TryGetConstantValue(instruction[4], out uint component) ? (int)component : 0;
			usil = Emit(UsilInstructionType.Gather, dest, address, texture, sampler, new UsilOperand(channel));
			NeedsShaderModel5 |= channel != 0 || operands.ConstOffset is not null;
		}
		usil.TexelOffset = GetTexelOffset(operands);
		if (operands.Offset is not null || operands.HasUnsupported)
		{
			Unsupported(instruction, "dynamic texel offsets are not supported; the gather ignores them");
		}
	}

	private (int Register, UsilResource? Resource, bool Writable) FindImage(uint id)
	{
		SpirvValue image = GetValue(id);
		if (image.Texture < 0)
		{
			return (-1, null, false);
		}
		if (image.ImageType is { Sampled: 2 } storage && storage.Dim != SpirvDim.SubpassData)
		{
			// A storage image is a view; a texture can have the same register number in its own register space.
			return Program.Uavs.TryGetValue(image.Texture, out UsilResource? view) ? (image.Texture, view, true) : (image.Texture, null, false);
		}
		if (Program.Resources.TryGetValue(image.Texture, out UsilResource? resource))
		{
			return (image.Texture, resource, false);
		}
		return Program.Uavs.TryGetValue(image.Texture, out UsilResource? uav) ? (image.Texture, uav, true) : (image.Texture, null, false);
	}

	private void ConvertImageQuerySize(SpirvInstruction instruction)
	{
		(int register, UsilResource? resource, bool writable) = FindImage(instruction[2]);
		if (resource is null || writable)
		{
			Unsupported(instruction, "size queries are only supported on sampled textures");
			values[instruction[1]] = CreateZero(GetResultType(instruction));
			return;
		}
		UsilOperand dest = DefineResult(instruction);
		UsilOperand texture = instruction.Op == SpirvOp.ImageQueryLevels
			? RegisterOperand(UsilOperandType.ResourceRegister, register, [3])
			: ResourceOperand(register, dest.Mask.Length);
		UsilOperand level = instruction.Op == SpirvOp.ImageQuerySizeLod ? Read(instruction[3], 1) : IntImmediate(0);
		Emit(UsilInstructionType.ResourceDimensionInfo, dest, texture, level, new UsilOperand(2));
	}

	private void ConvertImageQuerySamples(SpirvInstruction instruction)
	{
		(int register, UsilResource? resource, _) = FindImage(instruction[2]);
		if (resource is null)
		{
			Unsupported(instruction, "the image is not a known texture");
			values[instruction[1]] = CreateZero(GetResultType(instruction));
			return;
		}
		UsilOperand dest = DefineResult(instruction);
		UsilInstruction usil = Emit(UsilInstructionType.SampleCountInfo, dest, ResourceOperand(register, 1));
		usil.IsIntUnsigned = true;
	}

	private void ConvertImageQueryLod(SpirvInstruction instruction)
	{
		SpirvValue image = GetValue(instruction[2]);
		if (image.Texture < 0 || image.Sampler < 0)
		{
			Unsupported(instruction, "the sampled image is not a known texture and sampler");
			values[instruction[1]] = CreateZero(GetResultType(instruction));
			return;
		}
		UsilResource? resource = Program.Resources.GetValueOrDefault(image.Texture);
		UsilOperand dest = DefineResult(instruction);
		Emit(UsilInstructionType.LevelOfDetail, dest, Read(instruction[3], resource?.SampleCoordinateCount ?? 2), ResourceOperand(image.Texture, dest.Mask.Length), RegisterOperand(UsilOperandType.SamplerRegister, image.Sampler, Lanes(4)));
	}

	private void ConvertImageRead(SpirvInstruction instruction)
	{
		(int register, UsilResource? resource, bool writable) = FindImage(instruction[2]);
		if (resource is not null && subpassImages.Contains(register))
		{
			ConvertSubpassRead(instruction, register, resource);
			return;
		}
		if (resource is null || !writable)
		{
			Unsupported(instruction, "the image is not a known storage image");
			values[instruction[1]] = CreateZero(GetResultType(instruction));
			return;
		}
		int coordinates = resource.IsBuffer ? 1 : resource.SampleCoordinateCount;
		int components = ElementComponents(resource);
		UsilOperand dest = DefineResult(instruction);
		if (components >= dest.Mask.Length)
		{
			Emit(UsilInstructionType.LoadUavTyped, dest, Read(instruction[3], coordinates), ResourceOperand(register, dest.Mask.Length, true));
			return;
		}
		// The channels the format does not have read as 0, and alpha as 1.
		UsilOperand texel = NewTemporary(components);
		Emit(UsilInstructionType.LoadUavTyped, texel, Read(instruction[3], coordinates), ResourceOperand(register, components, true));
		UsilValueKind kind = GetKind(GetResultType(instruction));
		for (int lane = 0; lane < dest.Mask.Length; lane++)
		{
			UsilOperand source = lane < components ? Select(Copy(texel), [lane])
				: lane == 3 ? (kind == UsilValueKind.Float ? FloatImmediate(1.0f) : IntImmediate(1, 1, kind))
				: IntImmediate(0, 1, kind);
			EmitMove(RegisterOperand(dest.OperandType, dest.RegisterIndex, [dest.Mask[lane]]), source);
		}
	}

	/// <summary>
	/// The number of components of a view's element type.
	/// </summary>
	private static int ElementComponents(UsilResource resource)
	{
		char last = resource.ElementType[^1];
		return last is >= '1' and <= '4' ? last - '0' : 1;
	}

	/// <summary>
	/// The number of channels of a storage image's format, or 4 when the format is unknown.
	/// </summary>
	private int GetStorageImageComponents(SpirvType image)
	{
		if (!module.Definitions.TryGetValue(image.Id, out SpirvInstruction? declaration) || declaration.OperandCount < 8)
		{
			return 4;
		}
		return declaration[7] switch
		{
			3 or 9 or 14 or 15 or 19 or 20 or 24 or 28 or 29 or 33 or 38 or 39 => 1,
			6 or 7 or 12 or 13 or 17 or 18 or 25 or 26 or 27 or 35 or 36 or 37 => 2,
			8 => 3,
			_ => 4,
		};
	}

	/// <summary>
	/// Reads a subpass input as the texel of the texture at the pixel being shaded, offset by the coordinate operand, which
	/// is how Unity reads framebuffer inputs on APIs without them.
	/// </summary>
	private void ConvertSubpassRead(SpirvInstruction instruction, int register, UsilResource resource)
	{
		UsilOperand position = GetFragmentPosition();
		bool multisampled = resource.IsMultisampled;
		UsilOperand address = NewTemporary(multisampled ? 2 : 3);
		UsilOperand pixel = RegisterOperand(UsilOperandType.TempRegister, address.RegisterIndex, [0, 1]);
		Emit(UsilInstructionType.FloatToInt, pixel, Select(position, [0, 1]));
		UsilOperand offset = Read(instruction[3], 2);
		if (!(offset.OperandType == UsilOperandType.ImmediateInt && offset.ImmInt.All(i => i == 0)))
		{
			EmitInteger(UsilInstructionType.Add, false, Copy(pixel), Copy(pixel), offset);
		}
		if (!multisampled)
		{
			EmitMove(RegisterOperand(UsilOperandType.TempRegister, address.RegisterIndex, [2]), IntImmediate(0));
		}
		ImageOperands operands = ReadImageOperands(instruction, 4);
		UsilOperand dest = DefineResult(instruction);
		UsilOperand texture = ResourceOperand(register, dest.Mask.Length);
		if (multisampled)
		{
			Emit(UsilInstructionType.LoadResourceMultisampled, dest, Copy(address), texture, operands.Sample is { } sample ? Read(sample, 1) : IntImmediate(0));
		}
		else
		{
			Emit(UsilInstructionType.LoadResource, dest, Copy(address), texture);
		}
	}

	/// <summary>
	/// The fragment position input, declared when the program does not read it itself.
	/// </summary>
	private UsilOperand GetFragmentPosition()
	{
		foreach (Variable variable in variables.Values)
		{
			if (variable.Kind == VariableKind.Input && variable.BuiltIn == SpirvBuiltIn.FragCoord)
			{
				return RegisterOperand(UsilOperandType.InputRegister, variable.Register, Lanes(4));
			}
		}
		if (fragmentPositionRegister < 0)
		{
			fragmentPositionRegister = inputRegisterCount++;
			Program.Inputs.Add(new UsilInputOutput("float4", "sv_position", "SV_POSITION", fragmentPositionRegister, 0xF, false, UsilValueKind.Float, "SV_POSITION", 0, 1));
		}
		return RegisterOperand(UsilOperandType.InputRegister, fragmentPositionRegister, Lanes(4));
	}

	private void ConvertImageWrite(SpirvInstruction instruction)
	{
		(int register, UsilResource? resource, bool writable) = FindImage(instruction[0]);
		if (resource is null || !writable)
		{
			Unsupported(instruction, "the image is not a known storage image");
			return;
		}
		int coordinates = resource.IsBuffer ? 1 : resource.SampleCoordinateCount;
		int components = ElementComponents(resource);
		Emit(UsilInstructionType.StoreUavTyped, null, ResourceOperand(register, components, true), Read(instruction[1], coordinates), Read(instruction[2], components));
	}
}
