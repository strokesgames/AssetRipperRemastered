using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Results;

namespace AssetRipper.ShaderDecompiler.Validation;

/// <summary>
/// Compares a recompiled Direct3D program with the original one a stage was decompiled from.
/// </summary>
/// <remarks>
/// The comparison covers what Unity relies on when it binds a shader: the input and output signatures, the constant
/// buffer layouts Unity recorded and the registers of every resource Unity binds by name. The instruction counts and
/// opcode histograms show how close the generated code is, since equal code compiles to nearly the same instructions.
/// </remarks>
public static class ProgramComparer
{
	private const int MaxMismatchesPerCategory = 3;

	private const int ConstantBufferInput = 0;
	private const int TextureInput = 2;
	private const int SamplerInput = 3;

	/// <summary>
	/// Compares the recompiled program with the original program of <paramref name="stage"/>.
	/// </summary>
	/// <param name="stage">A stage decompiled with <see cref="ShaderDecompilerOptions.KeepOriginalPrograms"/> set.</param>
	/// <param name="recompiled">The DXBC container D3DCompile produced from the decompiled source.</param>
	/// <returns>The comparison, or null when the stage has no original program or a container cannot be parsed.</returns>
	public static ProgramMatch? Compare(StageReport stage, byte[] recompiled)
	{
		if (stage.OriginalProgram is null || recompiled.Length == 0)
		{
			return null;
		}
		try
		{
			DxbcContainer original = DxbcContainer.Parse(stage.OriginalProgram);
			DxbcContainer compiled = DxbcContainer.Parse(recompiled);
			return Compare(original, compiled, stage.Parameters ?? new ShaderParameters());
		}
		catch (DxbcException)
		{
			return null;
		}
	}

	internal static ProgramMatch Compare(DxbcContainer original, DxbcContainer recompiled, ShaderParameters parameters)
	{
		List<string> mismatches = [];
		bool inputs = SignaturesMatch(original.InputSignature, recompiled.InputSignature, "input", mismatches);
		bool outputs = SignaturesMatch(original.OutputSignature, recompiled.OutputSignature, "output", mismatches);
		bool patchConstants = SignaturesMatch(original.PatchConstantSignature ?? DxbcSignature.Empty, recompiled.PatchConstantSignature ?? DxbcSignature.Empty, "patch constant", mismatches);
		bool stageDeclarations = StageDeclarationComparer.Matches(original.Program, recompiled.Program, mismatches);

		Dictionary<Opcode, int> originalOpcodes = CountOpcodes(original.Program);
		Dictionary<Opcode, int> recompiledOpcodes = CountOpcodes(recompiled.Program);
		int originalCount = originalOpcodes.Values.Sum();
		int recompiledCount = recompiledOpcodes.Values.Sum();
		int difference = 0;
		Dictionary<string, int> differences = new(StringComparer.Ordinal);
		foreach (Opcode opcode in originalOpcodes.Keys.Union(recompiledOpcodes.Keys))
		{
			int delta = recompiledOpcodes.GetValueOrDefault(opcode) - originalOpcodes.GetValueOrDefault(opcode);
			difference += Math.Abs(delta);
			if (delta != 0)
			{
				differences.Add(opcode.ToString(), delta);
			}
		}
		double similarity = originalCount + recompiledCount == 0 ? 1 : 1 - (double)difference / (originalCount + recompiledCount);

		DxbcResourceDefinitions? resources = recompiled.ResourceDefinitions;
		(int variables, int variablesMatched, bool sizesMatch) = CompareConstantBuffers(parameters, resources, mismatches);
		(int bindings, int bindingsMatched) = CompareBindings(parameters, resources, mismatches);

		return new ProgramMatch(inputs, outputs, originalCount, recompiledCount, similarity, variables, variablesMatched, sizesMatch, bindings, bindingsMatched, mismatches, differences, patchConstants, stageDeclarations);
	}

	private static bool SignaturesMatch(DxbcSignature original, DxbcSignature recompiled, string kind, List<string> mismatches)
	{
		bool matches = original.Elements.Count == recompiled.Elements.Count;
		for (int i = 0; matches && i < original.Elements.Count; i++)
		{
			DxbcSignatureElement a = original.Elements[i];
			DxbcSignatureElement b = recompiled.Elements[i];
			matches = string.Equals(a.SemanticName, b.SemanticName, StringComparison.OrdinalIgnoreCase)
				&& a.SemanticIndex == b.SemanticIndex
				&& a.Register == b.Register
				&& a.Mask == b.Mask
				&& a.ComponentType == b.ComponentType
				&& a.SystemValue == b.SystemValue;
		}
		if (!matches)
		{
			mismatches.Add($"{kind} signature: {Describe(original)} vs {Describe(recompiled)}");
		}
		return matches;

		static string Describe(DxbcSignature signature)
		{
			return string.Join(' ', signature.Elements.Select(e => $"{e.SemanticName}{e.SemanticIndex}@{e.Register}.{e.Mask:X}t{e.ComponentType}"));
		}
	}

	private static Dictionary<Opcode, int> CountOpcodes(ShdrProgram program)
	{
		Dictionary<Opcode, int> counts = [];
		foreach (ShdrInstruction instruction in program.Instructions)
		{
			if (instruction.IsDeclaration || instruction.Opcode is Opcode.nop or Opcode.customdata)
			{
				continue;
			}
			counts[instruction.Opcode] = counts.GetValueOrDefault(instruction.Opcode) + 1;
		}
		return counts;
	}

	private static (int Variables, int Matched, bool SizesMatch) CompareConstantBuffers(ShaderParameters parameters, DxbcResourceDefinitions? resources, List<string> mismatches)
	{
		int variables = 0;
		int matched = 0;
		bool sizesMatch = true;
		int reported = 0;
		foreach (ConstantBuffer buffer in parameters.ConstantBuffers)
		{
			DxbcConstantBufferDescription? compiled = resources?.ConstantBuffers.FirstOrDefault(c => string.Equals(c.Name, buffer.Name, StringComparison.Ordinal));
			if (compiled is null || RoundUp(compiled.Size) != RoundUp(buffer.Size))
			{
				sizesMatch = false;
				Report(mismatches, ref reported, $"cbuffer {buffer.Name}: size {buffer.Size} vs {(compiled is null ? "missing" : compiled.Size.ToString(System.Globalization.CultureInfo.InvariantCulture))}");
			}
			foreach (ConstantBufferParameter parameter in buffer.Parameters)
			{
				if (parameter.Name.Contains('.', StringComparison.Ordinal))
				{
					continue;
				}
				variables++;
				if (FindOffset(compiled, parameter.Name) == parameter.Index)
				{
					matched++;
				}
				else
				{
					Report(mismatches, ref reported, $"{buffer.Name}.{parameter.Name}: offset {parameter.Index} vs {FindOffset(compiled, parameter.Name)}");
				}
			}
			foreach (StructParameter structParameter in buffer.Structs)
			{
				variables++;
				if (FindOffset(compiled, structParameter.Name) == structParameter.Index)
				{
					matched++;
				}
				else
				{
					Report(mismatches, ref reported, $"{buffer.Name}.{structParameter.Name}: offset {structParameter.Index} vs {FindOffset(compiled, structParameter.Name)}");
				}
			}
		}
		return (variables, matched, sizesMatch);

		static int FindOffset(DxbcConstantBufferDescription? buffer, string name)
		{
			DxbcConstantBufferVariable? variable = buffer?.Variables.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.Ordinal));
			return variable?.StartOffset ?? -1;
		}

		static int RoundUp(int size)
		{
			return (size + 15) & ~15;
		}
	}

	private static (int Bindings, int Matched) CompareBindings(ShaderParameters parameters, DxbcResourceDefinitions? resources, List<string> mismatches)
	{
		List<(string Name, int InputType, int Register)> expected = [];
		foreach (BufferBinding binding in parameters.ConstantBufferBindings)
		{
			expected.Add((binding.Name, ConstantBufferInput, binding.Index));
		}
		foreach (TextureParameter texture in parameters.Textures)
		{
			expected.Add((texture.Name, TextureInput, texture.Index));
			if (texture.SamplerIndex >= 0)
			{
				expected.Add(($"sampler{texture.Name}", SamplerInput, texture.SamplerIndex));
			}
		}
		foreach (SamplerParameter sampler in parameters.Samplers)
		{
			expected.Add((InlineSamplerNames.GetName(sampler.Sampler), SamplerInput, sampler.BindPoint));
		}
		foreach (BufferBinding buffer in parameters.Buffers)
		{
			expected.Add((buffer.Name, -1, buffer.Index));
		}
		foreach (UavParameter uav in parameters.Uavs)
		{
			expected.Add((uav.Name, -1, uav.Index));
		}

		int matched = 0;
		int reported = 0;
		foreach ((string name, int inputType, int register) in expected)
		{
			DxbcResourceBinding? binding = resources?.Bindings.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.Ordinal)
				&& (inputType < 0 ? b.InputType is not (ConstantBufferInput or SamplerInput) : b.InputType == inputType));
			if (binding is not null && binding.BindPoint == register)
			{
				matched++;
			}
			else
			{
				Report(mismatches, ref reported, $"binding {name}: register {register} vs {(binding is null ? "missing" : binding.BindPoint.ToString(System.Globalization.CultureInfo.InvariantCulture))}");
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
