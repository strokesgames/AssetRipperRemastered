using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Dxil.Llvm;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Results;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Validation;

/// <summary>
/// Compares a program recompiled with DXC with the original DXIL program a stage was decompiled from, as
/// <see cref="ProgramComparer"/> does for DXBC programs.
/// </summary>
/// <remarks>
/// <para>
/// The comparison covers the signatures (the ISG1, OSG1 and PSG1 parts), the stage properties of the entry point (the
/// geometry, hull and domain shader states and the thread group size), the constant buffer layouts and resource registers
/// Unity recorded, and the instructions. The layouts and names come from the recompiled module's metadata: the resource
/// lists of <c>dx.entryPoints</c> and the field offsets of <c>dx.typeAnnotations</c>, which DXC keeps unless reflection is
/// stripped.
/// </para>
/// <para>
/// Instructions are counted in every function with a body (a hull shader's patch constant function included) by
/// operation: the DXIL operation of each <c>dx.op</c> call, and the LLVM operation of every other instruction, with
/// float and integer arithmetic told apart. Branches and returns are left out, because how a compiler lays out its
/// blocks says nothing about what the program computes.
/// </para>
/// </remarks>
public static class DxilProgramComparer
{
	private const int MaxMismatchesPerCategory = 3;

	/// <summary>
	/// The tag of a field's name in a field annotation of <c>dx.typeAnnotations</c>.
	/// </summary>
	private const int FieldNameTag = 6;

	/// <summary>
	/// The tag of a field's constant buffer offset in a field annotation of <c>dx.typeAnnotations</c>.
	/// </summary>
	private const int FieldOffsetTag = 3;

	/// <summary>
	/// Whether <paramref name="program"/> is a DXIL container.
	/// </summary>
	public static bool IsDxil(byte[]? program)
	{
		return program is not null && DxilContainer.IsDxil(program);
	}

	/// <summary>
	/// The profile a DXIL program was compiled for, such as <c>gs_6_0</c>, or null when it is not a DXIL container.
	/// </summary>
	public static string? GetProfile(byte[]? program)
	{
		if (!IsDxil(program))
		{
			return null;
		}
		try
		{
			DxilContainer container = DxilContainer.Parse(program);
			string? prefix = container.ShaderKind switch
			{
				DxilShaderKind.Vertex => "vs",
				DxilShaderKind.Pixel => "ps",
				DxilShaderKind.Geometry => "gs",
				DxilShaderKind.Hull => "hs",
				DxilShaderKind.Domain => "ds",
				DxilShaderKind.Compute => "cs",
				_ => null,
			};
			return prefix is null ? null : string.Create(CultureInfo.InvariantCulture, $"{prefix}_{container.MajorVersion}_{container.MinorVersion}");
		}
		catch (DxilException)
		{
			return null;
		}
	}

	/// <summary>
	/// Compares the recompiled program with the original DXIL program of <paramref name="stage"/>.
	/// </summary>
	/// <param name="stage">A stage decompiled with <see cref="ShaderDecompilerOptions.KeepOriginalPrograms"/> set.</param>
	/// <param name="recompiled">The DXIL container DXC produced from the decompiled source.</param>
	/// <returns>The comparison, or null when the stage has no original DXIL program or a container cannot be read.</returns>
	public static ProgramMatch? Compare(StageReport stage, byte[] recompiled)
	{
		if (!IsDxil(stage.OriginalProgram) || recompiled.Length == 0)
		{
			return null;
		}
		return Compare(stage.OriginalProgram!, recompiled, stage.Parameters ?? new ShaderParameters());
	}

	/// <summary>
	/// Compares two DXIL containers; <paramref name="parameters"/> are the Unity parameters of the original.
	/// </summary>
	internal static ProgramMatch? Compare(byte[] original, byte[] recompiled, ShaderParameters parameters)
	{
		try
		{
			DxilContainer originalContainer = DxilContainer.Parse(original);
			DxilContainer recompiledContainer = DxilContainer.Parse(recompiled);
			LlvmModule originalModule = LlvmModuleReader.Read(originalContainer.Bitcode);
			LlvmModule recompiledModule = LlvmModuleReader.Read(recompiledContainer.Bitcode);
			DxilModuleInfo originalInfo = DxilModuleInfo.Read(originalModule);
			DxilModuleInfo recompiledInfo = DxilModuleInfo.Read(recompiledModule);

			List<string> mismatches = [];
			bool inputs = SignaturesMatch(originalContainer, recompiledContainer, "ISG1", "input", mismatches);
			bool outputs = SignaturesMatch(originalContainer, recompiledContainer, "OSG1", "output", mismatches);
			bool patchConstants = SignaturesMatch(originalContainer, recompiledContainer, "PSG1", "patch constant", mismatches);
			List<string> expectedProperties = DescribeProperties(originalContainer.ShaderKind, originalInfo.StageProperties);
			List<string> actualProperties = DescribeProperties(recompiledContainer.ShaderKind, recompiledInfo.StageProperties);
			bool stageDeclarations = originalContainer.ShaderKind == recompiledContainer.ShaderKind && expectedProperties.SequenceEqual(actualProperties, StringComparer.Ordinal);
			if (!stageDeclarations)
			{
				mismatches.Add($"stage properties: {originalContainer.ShaderKind} {string.Join(", ", expectedProperties)} vs {recompiledContainer.ShaderKind} {string.Join(", ", actualProperties)}");
			}

			Dictionary<string, int> originalOperations = CountOperations(originalModule);
			Dictionary<string, int> recompiledOperations = CountOperations(recompiledModule);
			int originalCount = originalOperations.Values.Sum();
			int recompiledCount = recompiledOperations.Values.Sum();
			int difference = 0;
			Dictionary<string, int> differences = new(StringComparer.Ordinal);
			foreach (string operation in originalOperations.Keys.Union(recompiledOperations.Keys, StringComparer.Ordinal))
			{
				int delta = recompiledOperations.GetValueOrDefault(operation) - originalOperations.GetValueOrDefault(operation);
				difference += Math.Abs(delta);
				if (delta != 0)
				{
					differences.Add(operation, delta);
				}
			}
			double similarity = originalCount + recompiledCount == 0 ? 1 : 1 - (double)difference / (originalCount + recompiledCount);

			// DXC moves the names and layouts to the reflection module of the STAT part unless it keeps them in the program.
			LlvmModule reflection = ReadReflectionModule(recompiledContainer) ?? recompiledModule;
			List<DxilResource> resources = DxilModuleInfo.ReadResourceList(reflection);
			Dictionary<string, Dictionary<string, int>> layouts = ReadConstantBufferLayouts(reflection);
			(int variables, int variablesMatched, bool sizesMatch) = CompareConstantBuffers(parameters, resources, layouts, mismatches);
			(int bindings, int bindingsMatched) = CompareBindings(parameters, resources, mismatches);
			return new ProgramMatch(inputs, outputs, originalCount, recompiledCount, similarity, variables, variablesMatched, sizesMatch, bindings, bindingsMatched, mismatches, differences, patchConstants, stageDeclarations);
		}
		catch (Exception ex) when (ex is DxilException or DxbcException)
		{
			return null;
		}
	}

	private static bool SignaturesMatch(DxilContainer original, DxilContainer recompiled, string part, string kind, List<string> mismatches)
	{
		DxbcSignature expected = ReadSignature(original, part);
		DxbcSignature actual = ReadSignature(recompiled, part);
		bool matches = expected.Elements.Count == actual.Elements.Count;
		for (int i = 0; matches && i < expected.Elements.Count; i++)
		{
			DxbcSignatureElement a = expected.Elements[i];
			DxbcSignatureElement b = actual.Elements[i];
			matches = string.Equals(a.SemanticName, b.SemanticName, StringComparison.OrdinalIgnoreCase)
				&& a.SemanticIndex == b.SemanticIndex
				&& a.Register == b.Register
				&& a.Mask == b.Mask
				&& a.ComponentType == b.ComponentType
				&& a.SystemValue == b.SystemValue
				&& a.Stream == b.Stream;
		}
		if (!matches)
		{
			mismatches.Add($"{kind} signature: {Describe(expected)} vs {Describe(actual)}");
		}
		return matches;

		static string Describe(DxbcSignature signature)
		{
			return string.Join(' ', signature.Elements.Select(e => $"{e.SemanticName}{e.SemanticIndex}@{e.Register}.{e.Mask:X}t{e.ComponentType}"));
		}
	}

	/// <summary>
	/// The reflection module of the STAT part, which has the layout of the DXIL part, or null when there is none.
	/// </summary>
	private static LlvmModule? ReadReflectionModule(DxilContainer container)
	{
		if (container.GetChunk("STAT") is not { Length: >= 24 } part)
		{
			return null;
		}
		uint offset = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(part.AsSpan(16));
		uint size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(part.AsSpan(20));
		ulong start = 8UL + offset;
		if (start > (ulong)part.Length || size > (ulong)part.Length - start)
		{
			return null;
		}
		return LlvmModuleReader.Read(part.AsSpan((int)start, (int)size).ToArray());
	}

	private static DxbcSignature ReadSignature(DxilContainer container, string part)
	{
		return container.GetChunk(part) is { } data ? DxbcSignature.Parse(data, part) : DxbcSignature.Empty;
	}

	/// <summary>
	/// The stage properties of a program as text, such as <c>maxvertexcount 9</c>.
	/// </summary>
	internal static List<string> DescribeProperties(DxilShaderKind kind, DxilStageProperties properties)
	{
		List<string> result = [];
		switch (kind)
		{
			case DxilShaderKind.Geometry:
				result.Add($"inputprimitive {properties.InputPrimitive.ToString(CultureInfo.InvariantCulture)}");
				result.Add($"maxvertexcount {properties.MaxVertexCount.ToString(CultureInfo.InvariantCulture)}");
				result.Add($"streams {properties.ActiveStreamMask.ToString(CultureInfo.InvariantCulture)}");
				result.Add($"outputtopology {properties.OutputTopology.ToString(CultureInfo.InvariantCulture)}");
				result.Add($"instances {properties.InstanceCount.ToString(CultureInfo.InvariantCulture)}");
				break;
			case DxilShaderKind.Hull:
				result.Add($"inputcontrolpoints {properties.InputControlPointCount.ToString(CultureInfo.InvariantCulture)}");
				result.Add($"outputcontrolpoints {properties.OutputControlPointCount.ToString(CultureInfo.InvariantCulture)}");
				result.Add($"domain {properties.DomainKeyword}");
				result.Add($"partitioning {properties.PartitioningKeyword}");
				result.Add($"outputtopology {properties.OutputPrimitiveKeyword}");
				result.Add($"maxtessfactor {properties.MaxTessFactor?.ToString("R", CultureInfo.InvariantCulture) ?? "none"}");
				break;
			case DxilShaderKind.Domain:
				result.Add($"domain {properties.DomainKeyword}");
				result.Add($"inputcontrolpoints {properties.InputControlPointCount.ToString(CultureInfo.InvariantCulture)}");
				break;
			case DxilShaderKind.Compute:
				result.Add($"numthreads {string.Join(' ', properties.ThreadGroupSize.Select(s => s.ToString(CultureInfo.InvariantCulture)))}");
				break;
		}
		return result;
	}

	/// <summary>
	/// Counts the instructions of every function with a body by operation.
	/// </summary>
	internal static Dictionary<string, int> CountOperations(LlvmModule module)
	{
		Dictionary<string, int> counts = new(StringComparer.Ordinal);
		foreach (LlvmFunction function in module.Functions)
		{
			if (function.IsDeclaration)
			{
				continue;
			}
			foreach (LlvmBasicBlock block in function.Blocks)
			{
				foreach (LlvmInstruction instruction in block.Instructions)
				{
					if (GetOperationName(instruction) is { } name)
					{
						counts[name] = counts.GetValueOrDefault(name) + 1;
					}
				}
			}
		}
		return counts;
	}

	private static string? GetOperationName(LlvmInstruction instruction)
	{
		switch (instruction.Opcode)
		{
			case LlvmOpcode.Branch or LlvmOpcode.Return or LlvmOpcode.Unreachable or LlvmOpcode.Other:
				return null;
			case LlvmOpcode.Call when instruction.Callee is { } callee:
				if (callee.Name.StartsWith("dx.op.", StringComparison.Ordinal) && instruction.Arguments.Length > 0
					&& instruction.Arguments[0] is LlvmConstant { Kind: LlvmConstantKind.Integer } opcode)
				{
					return ((DxilOpCode)opcode.IntegerValue).ToString();
				}
				return callee.Name;
			case LlvmOpcode.Binary:
				{
					LlvmType type = instruction.Type;
					string prefix = type.IsFloatingPoint ? "f" : string.Empty;
					return prefix + ((LlvmBinaryOpcode)instruction.SubOpcode).ToString().ToLowerInvariant();
				}
			case LlvmOpcode.Cast:
				return ((LlvmCastOpcode)instruction.SubOpcode).ToString().ToLowerInvariant();
			case LlvmOpcode.Compare:
				return (int)instruction.SubOpcode >= (int)LlvmPredicate.IntEqual ? "icmp" : "fcmp";
			default:
				return instruction.Opcode.ToString().ToLowerInvariant();
		}
	}

	/// <summary>
	/// The top-level field offsets of each constant buffer of a module, by the name of its struct type.
	/// </summary>
	/// <remarks>
	/// <c>dx.typeAnnotations</c> holds tuples whose first operand is a tag (0 for struct annotations) followed by pairs of
	/// a struct value and its annotation: the struct size, then one tag and value list per field.
	/// </remarks>
	private static Dictionary<string, Dictionary<string, int>> ReadConstantBufferLayouts(LlvmModule module)
	{
		Dictionary<string, Dictionary<string, int>> layouts = new(StringComparer.Ordinal);
		foreach (LlvmMetadata? item in module.GetNamedMetadata("dx.typeAnnotations"))
		{
			if (item is not LlvmMetadataNode node || node.GetInteger(0, -1) != 0)
			{
				continue;
			}
			for (int i = 1; i + 1 < node.Operands.Length; i += 2)
			{
				if (node.Get(i) is not LlvmMetadataValue { Value: { } structValue } || node.GetNode(i + 1) is not { } annotation)
				{
					continue;
				}
				Dictionary<string, int> fields = new(StringComparer.Ordinal);
				for (int f = 1; f < annotation.Operands.Length; f++)
				{
					if (annotation.GetNode(f) is not { } field)
					{
						continue;
					}
					string? name = null;
					int offset = -1;
					for (int t = 0; t + 1 < field.Operands.Length; t += 2)
					{
						switch (field.GetInteger(t, -1))
						{
							case FieldNameTag:
								name = field.GetString(t + 1);
								break;
							case FieldOffsetTag:
								offset = (int)field.GetInteger(t + 1, -1);
								break;
						}
					}
					if (name is not null && offset >= 0)
					{
						fields.TryAdd(name, offset);
					}
				}
				layouts.TryAdd(structValue.Type.Name, fields);
			}
		}
		return layouts;
	}

	private static (int Variables, int Matched, bool SizesMatch) CompareConstantBuffers(ShaderParameters parameters, List<DxilResource> recompiled, Dictionary<string, Dictionary<string, int>> layouts, List<string> mismatches)
	{
		int variables = 0;
		int matched = 0;
		bool sizesMatch = true;
		int reported = 0;
		foreach (ConstantBuffer buffer in parameters.ConstantBuffers)
		{
			DxilResource? compiled = recompiled.FirstOrDefault(r => r.Class == DxilResourceClass.ConstantBuffer && string.Equals(r.Name, buffer.Name, StringComparison.Ordinal));
			if (compiled is null || RoundUp(compiled.SizeInBytes) != RoundUp(buffer.Size))
			{
				sizesMatch = false;
				Report(mismatches, ref reported, $"cbuffer {buffer.Name}: size {buffer.Size} vs {(compiled is null ? "missing" : compiled.SizeInBytes.ToString(CultureInfo.InvariantCulture))}");
			}
			Dictionary<string, int>? fields = compiled is null ? null : FindLayout(layouts, compiled);
			foreach ((string name, int offset) in buffer.Parameters.Where(p => !p.Name.Contains('.', StringComparison.Ordinal)).Select(p => (p.Name, p.Index))
				.Concat(buffer.Structs.Select(s => (s.Name, s.Index))))
			{
				variables++;
				int actual = fields?.GetValueOrDefault(name, -1) ?? -1;
				if (actual == offset)
				{
					matched++;
				}
				else
				{
					Report(mismatches, ref reported, $"{buffer.Name}.{name}: offset {offset} vs {actual}");
				}
			}
		}
		return (variables, matched, sizesMatch);

		static int RoundUp(int size)
		{
			return (size + 15) & ~15;
		}
	}

	/// <summary>
	/// The field offsets of a constant buffer: the layout of its struct type, or of the type DXC lays it out with
	/// (<c>hostlayout.</c> plus the name).
	/// </summary>
	private static Dictionary<string, int>? FindLayout(Dictionary<string, Dictionary<string, int>> layouts, DxilResource buffer)
	{
		string typeName = buffer.TypeName;
		if (layouts.TryGetValue(typeName, out Dictionary<string, int>? fields))
		{
			return fields;
		}
		const string HostLayout = "hostlayout.";
		string plain = typeName.StartsWith(HostLayout, StringComparison.Ordinal) ? typeName[HostLayout.Length..] : HostLayout + typeName;
		return layouts.GetValueOrDefault(plain);
	}

	private static (int Bindings, int Matched) CompareBindings(ShaderParameters parameters, List<DxilResource> recompiled, List<string> mismatches)
	{
		List<(string Name, DxilResourceClass? Class, int Register)> expected = [];
		foreach (BufferBinding binding in parameters.ConstantBufferBindings)
		{
			expected.Add((binding.Name, DxilResourceClass.ConstantBuffer, binding.Index));
		}
		foreach (TextureParameter texture in parameters.Textures)
		{
			expected.Add((texture.Name, DxilResourceClass.ShaderResource, texture.Index));
			if (texture.SamplerIndex >= 0)
			{
				expected.Add(($"sampler{texture.Name}", DxilResourceClass.Sampler, texture.SamplerIndex));
			}
		}
		foreach (SamplerParameter sampler in parameters.Samplers)
		{
			expected.Add((InlineSamplerNames.GetName(sampler.Sampler), DxilResourceClass.Sampler, sampler.BindPoint));
		}
		foreach (BufferBinding buffer in parameters.Buffers)
		{
			expected.Add((buffer.Name, null, buffer.Index));
		}
		foreach (UavParameter uav in parameters.Uavs)
		{
			expected.Add((uav.Name, null, uav.Index));
		}

		int matched = 0;
		int reported = 0;
		foreach ((string name, DxilResourceClass? resourceClass, int register) in expected)
		{
			DxilResource? binding = recompiled.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal)
				&& (resourceClass is { } expectedClass ? r.Class == expectedClass : r.Class is DxilResourceClass.ShaderResource or DxilResourceClass.UnorderedAccess));
			if (binding is not null && binding.LowerBound == register)
			{
				matched++;
			}
			else
			{
				Report(mismatches, ref reported, $"binding {name}: register {register} vs {(binding is null ? "missing" : binding.LowerBound.ToString(CultureInfo.InvariantCulture))}");
			}
		}
		return (expected.Count, matched);
	}

	private static void Report(List<string> mismatches, ref int reported, string text)
	{
		if (reported < MaxMismatchesPerCategory)
		{
			mismatches.Add(text);
		}
		reported++;
	}
}
