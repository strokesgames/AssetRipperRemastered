using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Readability;

/// <summary>
/// Builds small USIL programs by hand and writes them as HLSL, for tests of the readability passes.
/// </summary>
internal static class UsilTestPrograms
{
	public static UsilOperand Temp(int register, params int[] mask)
	{
		return Register(UsilOperandType.TempRegister, register, mask);
	}

	public static UsilOperand Input(int register, params int[] mask)
	{
		return Register(UsilOperandType.InputRegister, register, mask);
	}

	public static UsilOperand Output(int register, params int[] mask)
	{
		return Register(UsilOperandType.OutputRegister, register, mask);
	}

	/// <summary>
	/// A raw constant buffer read <c>cb[buffer][index]</c>, before the metadder names it.
	/// </summary>
	public static UsilOperand Constant(int buffer, int index, params int[] mask)
	{
		UsilOperand operand = Register(UsilOperandType.ConstantBuffer, buffer, mask);
		operand.ArrayIndex = index;
		return operand;
	}

	public static UsilOperand Float(params float[] values)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.ImmediateFloat;
		operand.ImmFloat = values;
		operand.Mask = [.. Enumerable.Range(0, values.Length)];
		return operand;
	}

	public static UsilOperand Negated(UsilOperand operand)
	{
		operand.Negative = true;
		return operand;
	}

	public static UsilInstruction Instruction(UsilInstructionType type, UsilOperand? dest, params UsilOperand[] sources)
	{
		UsilInstruction instruction = new();
		instruction.InstructionType = type;
		instruction.DestOperand = dest;
		instruction.SrcOperands = [.. sources];
		return instruction;
	}

	/// <summary>
	/// A program with the instructions and the temporary registers 0 to 7.
	/// </summary>
	public static UShaderProgram Program(params UsilInstruction[] instructions)
	{
		UShaderProgram program = new();
		program.ShaderFunctionType = UShaderFunctionType.Fragment;
		for (int i = 0; i < 8; i++)
		{
			program.Locals.Add(new UsilLocal("float4", $"tmp{i}", UsilLocalType.Vector4));
		}
		program.Instructions.AddRange(instructions);
		return program;
	}

	/// <summary>
	/// Runs every USIL pass, with or without the readable forms, and writes the function.
	/// </summary>
	public static string ApplyAndWrite(UShaderProgram program, ShaderParameters? parameters = null, bool readableForms = true)
	{
		UsilOptimizerApplier.Apply(program, parameters ?? new ShaderParameters(), readableForms);
		return Write(program);
	}

	/// <summary>
	/// Writes the function as it is.
	/// </summary>
	public static string Write(UShaderProgram program)
	{
		HlslFunctionInterface functionInterface = new("fout main()", "fout", [], []);
		return new UShaderFunctionToHlsl(program, functionInterface, 0).WriteFunction();
	}

	/// <summary>
	/// Parameters with one constant buffer in register 0 that holds the 4x4 matrix <c>_Matrix</c> at its start.
	/// </summary>
	public static ShaderParameters MatrixParameters()
	{
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("$Globals", 64, false,
		[
			new ConstantBufferParameter("_Matrix", ShaderParamType.Float, 4, 4, true, 0, 0),
		], []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("$Globals", 0, 0));
		return parameters;
	}

	private static UsilOperand Register(UsilOperandType type, int register, int[] mask)
	{
		UsilOperand operand = new();
		operand.OperandType = type;
		operand.RegisterIndex = register;
		operand.Mask = mask;
		return operand;
	}
}
