using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// The execution mode of a fragment entry point that promises the depth it writes is not less than the rasterized depth.
	/// </summary>
	private const uint DepthGreaterMode = 14;

	/// <summary>
	/// The execution mode of a fragment entry point that promises the depth it writes is not greater than the rasterized depth.
	/// </summary>
	private const uint DepthLessMode = 15;

	/// <summary>
	/// The execution mode of a fragment entry point that runs the depth and stencil tests before the program.
	/// </summary>
	private const uint EarlyFragmentTestsMode = 9;

	/// <summary>
	/// The <c>#pragma require</c> feature of the basic wave functions.
	/// </summary>
	private const string WaveBasicFeature = "WaveBasic";

	/// <summary>
	/// Declares the input built-ins that are not an input register: the coverage mask and the wave lane built-ins.
	/// </summary>
	/// <returns>The variable, or null when the built-in is not one of them.</returns>
	private Variable? DeclareSpecialInput(SpirvBuiltIn builtIn, SpirvType type)
	{
		switch (builtIn)
		{
			case SpirvBuiltIn.SampleMask when entryPoint.Model == SpirvExecutionModel.Fragment:
				{
					// gl_SampleMaskIn is an array of one int; SV_Coverage is one uint.
					SpirvType element = type.Kind == SpirvTypeKind.Array ? module.GetType(type.ElementType) : type;
					NeedsShaderModel5 = true;
					return Variable.SpecialInput(UsilOperandType.InputCoverageMask, element, builtIn, UsilValueKind.UInt);
				}
			case SpirvBuiltIn.SubgroupSize:
				return DeclareWaveBuiltIn(type, builtIn, "WaveGetLaneCount");
			case SpirvBuiltIn.SubgroupLocalInvocationId:
				return DeclareWaveBuiltIn(type, builtIn, "WaveGetLaneIndex");
			default:
				return DeclareComputeInput(builtIn, type);
		}
	}

	/// <summary>
	/// A wave built-in, which HLSL reads with a function: a temporary that the function writes at the start of the program.
	/// </summary>
	private Variable DeclareWaveBuiltIn(SpirvType type, SpirvBuiltIn builtIn, string function)
	{
		Variable variable = Variable.Temporary(type, UsilValueKind.UInt, builtIn);
		variable.Register = AllocateTemporary();
		variableRegisters.Add(variable.Register);
		UsilIntrinsic intrinsic = new(function, UsilValueKind.UInt);
		intrinsic.RequiredFeature = WaveBasicFeature;
		Program.RequiredFeatures.Add(WaveBasicFeature);
		Emit(UsilInstructionType.Intrinsic, RegisterOperand(UsilOperandType.TempRegister, variable.Register, [0])).Intrinsic = intrinsic;
		return variable;
	}

	/// <summary>
	/// Declares the output built-ins that have their own Direct3D output: the coverage mask, the stencil reference and the
	/// depth, as a conservative depth when the entry point promises a direction.
	/// </summary>
	/// <returns>The variable, or null when the built-in is not one of them.</returns>
	private Variable? DeclareSpecialOutput(SpirvBuiltIn builtIn, SpirvType type)
	{
		switch (builtIn)
		{
			case SpirvBuiltIn.FragDepth:
				{
					(UsilOperandType operand, string semantic, int systemValue) = GetDepthOutput();
					Program.Outputs.Add(new UsilInputOutput("float", HlslDepthName(operand), semantic, -1, 1, true, UsilValueKind.Float, semantic, 0, systemValue));
					return Variable.SpecialOutput(operand, type, builtIn);
				}
			case SpirvBuiltIn.SampleMask:
				{
					SpirvType element = type.Kind == SpirvTypeKind.Array ? module.GetType(type.ElementType) : type;
					Program.Outputs.Add(new UsilInputOutput("uint", "oMask", "SV_Coverage", -1, 1, true, UsilValueKind.UInt, "SV_Coverage", 0, 66));
					NeedsShaderModel5 = true;
					return Variable.SpecialOutput(UsilOperandType.OutputCoverageMask, element, builtIn, UsilValueKind.UInt);
				}
			case SpirvBuiltIn.FragStencilRef:
				Program.Outputs.Add(new UsilInputOutput("uint", "oStencilRef", "SV_StencilRef", -1, 1, true, UsilValueKind.UInt, "SV_StencilRef", 0, 69));
				NeedsShaderModel5 = true;
				return Variable.SpecialOutput(UsilOperandType.StencilRef, type, builtIn, GetKind(type));
			default:
				return null;
		}
	}

	/// <summary>
	/// Keeps the early fragment tests mode as <see cref="UShaderProgram.ForceEarlyDepthStencil"/>, which the HLSL writer
	/// writes as <c>[earlydepthstencil]</c> on the entry function.
	/// </summary>
	/// <remarks>
	/// Without it, a program that writes to buffers or images would also write for pixels that fail the depth test. The
	/// attribute needs Shader Model 5, like the DXBC flag it compiles to.
	/// </remarks>
	private void ApplyExecutionModes()
	{
		foreach (SpirvInstruction mode in module.ExecutionModes)
		{
			if (mode.OperandCount >= 2 && mode[0] == entryPoint.Function && mode[1] == EarlyFragmentTestsMode)
			{
				Program.ForceEarlyDepthStencil = true;
				NeedsShaderModel5 = true;
			}
		}
		ApplyThreadGroupSize();
	}

	/// <summary>
	/// The depth output of the entry point: SV_DepthGreaterEqual or SV_DepthLessEqual when it declares DepthGreater or
	/// DepthLess, which keep early depth testing possible, otherwise SV_Depth.
	/// </summary>
	private (UsilOperandType Operand, string Semantic, int SystemValue) GetDepthOutput()
	{
		foreach (SpirvInstruction mode in module.ExecutionModes)
		{
			if (mode.OperandCount < 2 || mode[0] != entryPoint.Function)
			{
				continue;
			}
			if (mode[1] == DepthGreaterMode)
			{
				NeedsShaderModel5 = true;
				return (UsilOperandType.OutputDepthGreaterEqual, "SV_DepthGreaterEqual", 67);
			}
			if (mode[1] == DepthLessMode)
			{
				NeedsShaderModel5 = true;
				return (UsilOperandType.OutputDepthLessEqual, "SV_DepthLessEqual", 68);
			}
		}
		return (UsilOperandType.OutputDepth, "SV_Depth", 65);
	}

	private static string HlslDepthName(UsilOperandType operand)
	{
		return operand switch
		{
			UsilOperandType.OutputDepthGreaterEqual => "oDepthGE",
			UsilOperandType.OutputDepthLessEqual => "oDepthLE",
			_ => "oDepth",
		};
	}

	/// <summary>
	/// Whether the next index of <paramref name="path"/> selects the only element of a built-in that SPIR-V declares as an
	/// array of one, such as the coverage mask, whose variable holds the element.
	/// </summary>
	private bool IsSingleElementArrayIndex(Variable variable, AccessPath path, int position)
	{
		return variable.BuiltIn == SpirvBuiltIn.SampleMask && position < path.Indices.Length && path.Indices[position].IsConstant
			&& path.Indices[position].Constant == 0 && GetComponentCount(variable.Type) == 1;
	}
}
