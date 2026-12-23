using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using System.Runtime.Loader;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Compares two bodies that only calculate a number from one other number, with every value that there is.
/// </summary>
/// <remarks>
/// A native compiler divides by a constant with a multiplication and shifts. A wrong constant can give the right result for nearly all
/// numbers, so random ones are not enough there. All values of an argument with up to 32 bits take a few seconds. An argument with 64
/// bits gets <see cref="Samples"/> values, most of them where a quotient changes.
/// </remarks>
internal static class NumberFunctionComparison
{
	/// <summary>
	/// The number of values for an argument with 64 bits.
	/// </summary>
	public const int Samples = 50_000_000;

	private const string Holder = "NumberFunctions";

	/// <summary>
	/// The first parts of the names of instructions that neither fail nor use memory.
	/// </summary>
	private static readonly HashSet<string> Calculations = new(StringComparer.Ordinal)
	{
		"nop", "ldc", "ldloc", "stloc", "dup", "pop", "add", "sub", "mul", "and", "or", "xor", "shl", "shr", "neg", "not", "conv", "ceq", "cgt", "clt",
		"br", "brtrue", "brfalse", "beq", "bne", "bge", "bgt", "ble", "blt", "switch", "ret",
	};

	/// <summary>
	/// Whether a body does nothing but calculate its result from its one argument, without a loop that could make many rounds.
	/// </summary>
	public static bool IsNumberFunction(MethodDefinition method, CilMethodBody body)
	{
		body.Instructions.CalculateOffsets();
		return method.Signature is { ParameterTypes: [CorLibTypeSignature parameter], ReturnType: CorLibTypeSignature result, GenericParameterCount: 0 }
			&& GetBits(parameter) > 0 && GetBits(result) > 0 && body.ExceptionHandlers.Count == 0
			&& body.LocalVariables.All(l => l.VariableType is CorLibTypeSignature type && GetBits(type) > 0)
			&& Enumerable.Range(0, body.Instructions.Count).All(i => IsCalculation(body.Instructions, i, method));
	}

	/// <summary>
	/// Looks for a value with different results.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="first">A body of the method.</param>
	/// <param name="second">Another body of the method.</param>
	/// <returns>The value as bits, or null.</returns>
	public static long? FindDifference(MethodDefinition method, CilMethodBody first, CilMethodBody second)
	{
		CorLibTypeSignature parameter = (CorLibTypeSignature)method.Signature!.ParameterTypes[0];
		Func<long, long, long> find = Compile(method, first, second);
		int bits = GetBits(parameter);
		long? found = null;
		if (bits <= 32)
		{
			const int PartBits = 20;
			Parallel.For(0L, 1L << Math.Max(bits - PartBits, 0), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(Environment.ProcessorCount / 4, 1) }, (part, state) =>
			{
				long start = part << PartBits;
				long end = start + (1L << Math.Min(bits, PartBits));
				long value = find(start, end);
				if (value != end)
				{
					found = value;
					state.Stop();
				}
			});
			return found;
		}

		long[] divisors = [.. ValueHints.Read(first).Integers.Concat(ValueHints.Read(second).Integers).Where(i => i is not 0 and not -1).Distinct()];
		Random random = new(1);
		for (int i = 0; i < Samples; i++)
		{
			long value = random.NextInt64(long.MinValue, long.MaxValue) >> random.Next(64);
			if (i % 4 > 0 && divisors.Length > 0)
			{
				value = unchecked(value - value % divisors[random.Next(divisors.Length)] + random.Next(-1, 2));
			}
			if (find(value, unchecked(value + 1)) == value)
			{
				return value;
			}
		}
		return null;
	}

	/// <summary>
	/// Makes a function that looks for the first number in a range for which the bodies have different results. It gives back the end of
	/// the range, which is not a part of it, if there is none.
	/// </summary>
	private static Func<long, long, long> Compile(MethodDefinition method, CilMethodBody first, CilMethodBody second)
	{
		ModuleDefinition module = new("Numbers", KnownCorLibs.SystemRuntime_v8_0_0_0);
		AssemblyDefinition assembly = new("Numbers", new Version(1, 0, 0, 0));
		assembly.Modules.Add(module);
		CorLibTypeFactory core = module.CorLibTypeFactory;
		TypeDefinition type = new(null, Holder, TypeAttributes.Public, core.Object.Type);
		module.TopLevelTypes.Add(type);
		BodyTransplanter transplanter = new(module);
		CorLibTypeSignature parameter = core.FromElementType(method.Signature!.ParameterTypes[0].ElementType)!;
		CorLibTypeSignature result = core.FromElementType(method.Signature.ReturnType.ElementType)!;
		foreach ((string name, CilMethodBody body) in ((string, CilMethodBody)[])[("First", first), ("Second", second)])
		{
			MethodDefinition copy = new($"{name}Body", method.IsStatic ? MethodAttributes.Public | MethodAttributes.Static : MethodAttributes.Public, method.IsStatic ? MethodSignature.CreateStatic(result, [parameter]) : MethodSignature.CreateInstance(result, [parameter]));
			type.Methods.Add(copy);
			transplanter.Replace(copy, body);

			MethodDefinition caller = new(name, MethodAttributes.Public | MethodAttributes.Static, MethodSignature.CreateStatic(core.Int64, [core.Int64]));
			type.Methods.Add(caller);
			caller.CilMethodBody = new CilMethodBody();
			CilInstructionCollection il = caller.CilMethodBody.Instructions;
			if (!method.IsStatic)
			{
				il.Add(CilOpCodes.Ldnull);
			}
			il.Add(CilOpCodes.Ldarg_0);
			Convert(caller.CilMethodBody, core, parameter, true);
			il.Add(CilOpCodes.Call, copy);
			Convert(caller.CilMethodBody, core, result, false);
			il.Add(CilOpCodes.Ret);
		}

		AddSearch(type, core);
		using MemoryStream stream = new();
		module.Write(stream);
		stream.Position = 0;
		Type loaded = new AssemblyLoadContext(Holder, true).LoadFromStream(stream).GetType(Holder, true)!;
		return loaded.GetMethod("Find")!.CreateDelegate<Func<long, long, long>>();
	}

	/// <summary>
	/// Adds the loop over all numbers. It is a part of the new module, because the compiler of the runtime makes one fast piece of it.
	/// </summary>
	private static void AddSearch(TypeDefinition type, CorLibTypeFactory core)
	{
		MethodDefinition find = new("Find", MethodAttributes.Public | MethodAttributes.Static, MethodSignature.CreateStatic(core.Int64, [core.Int64, core.Int64]));
		find.ImplAttributes |= (MethodImplAttributes)0x200;
		type.Methods.Add(find);
		CilMethodBody body = new();
		find.CilMethodBody = body;
		CilInstruction start = new(CilOpCodes.Ldarg_0);
		CilInstruction end = new(CilOpCodes.Ldarg_0);
		CilInstructionCollection il = body.Instructions;
		il.Add(start);
		il.Add(CilOpCodes.Call, type.Methods.Single(m => m.Name == "First"));
		il.Add(CilOpCodes.Ldarg_0);
		il.Add(CilOpCodes.Call, type.Methods.Single(m => m.Name == "Second"));
		il.Add(CilOpCodes.Bne_Un, end.CreateLabel());
		il.Add(CilOpCodes.Ldarg_0);
		il.Add(CilOpCodes.Ldc_I4_1);
		il.Add(CilOpCodes.Conv_I8);
		il.Add(CilOpCodes.Add);
		il.Add(CilOpCodes.Starg, find.Parameters[0]);
		il.Add(CilOpCodes.Ldarg_0);
		il.Add(CilOpCodes.Ldarg_1);
		il.Add(CilOpCodes.Bne_Un, start.CreateLabel());
		il.Add(end);
		il.Add(CilOpCodes.Ret);
	}

	/// <summary>
	/// Adds the conversion of 64 bits to a number, or of a number to 64 bits.
	/// </summary>
	private static void Convert(CilMethodBody body, CorLibTypeFactory core, CorLibTypeSignature type, bool isArgument)
	{
		CilInstructionCollection il = body.Instructions;
		if (type.ElementType is ElementType.R4 or ElementType.R8)
		{
			// The number has the bits of an integer, so they go through a variable that is read as the other type.
			bool isWide = type.ElementType is ElementType.R8;
			CorLibTypeSignature bits = isWide ? core.Int64 : core.Int32;
			CilLocalVariable variable = new(isArgument ? bits : type);
			body.LocalVariables.Add(variable);
			if (isArgument && !isWide)
			{
				il.Add(CilOpCodes.Conv_I4);
			}
			il.Add(CilOpCodes.Stloc, variable);
			il.Add(CilOpCodes.Ldloca, variable);
			il.Add(isArgument ? isWide ? CilOpCodes.Ldind_R8 : CilOpCodes.Ldind_R4 : isWide ? CilOpCodes.Ldind_I8 : CilOpCodes.Ldind_I4);
			if (!isArgument)
			{
				il.Add(CilOpCodes.Conv_I8);
			}
			return;
		}
		il.Add(isArgument ? type.ElementType switch
		{
			ElementType.Boolean or ElementType.U1 => CilOpCodes.Conv_U1,
			ElementType.I1 => CilOpCodes.Conv_I1,
			ElementType.I2 => CilOpCodes.Conv_I2,
			ElementType.U2 or ElementType.Char => CilOpCodes.Conv_U2,
			ElementType.I4 or ElementType.U4 => CilOpCodes.Conv_I4,
			_ => CilOpCodes.Conv_I8,
		} : CilOpCodes.Conv_I8);
	}

	private static bool IsCalculation(CilInstructionCollection instructions, int index, MethodDefinition method)
	{
		CilInstruction instruction = instructions[index];
		string mnemonic = instruction.OpCode.Mnemonic.Split('.')[0];
		if (instruction.Operand is ICilLabel label && label.Offset <= instruction.Offset || instruction.Operand is IEnumerable<ICilLabel> labels && labels.Any(l => l.Offset <= instruction.Offset))
		{
			return false;
		}
		return mnemonic switch
		{
			"ldarg" => instruction.GetParameter(method.Parameters).Index >= 0,
			// Another divisor could be zero for some values.
			"div" or "rem" => GetConstant(instructions, index - 1) is not 0 and not -1,
			_ => Calculations.Contains(mnemonic) && !instruction.OpCode.Mnemonic.Contains(".ovf", StringComparison.Ordinal),
		};
	}

	/// <summary>
	/// The constant that an instruction loads, or zero.
	/// </summary>
	private static long GetConstant(CilInstructionCollection instructions, int index)
	{
		if (index > 0 && instructions[index].OpCode.Code is CilCode.Conv_I8 or CilCode.Conv_U8)
		{
			index--;
		}
		return index < 0 ? 0 : instructions[index].IsLdcI4() ? instructions[index].GetLdcI4Constant() : instructions[index].Operand as long? ?? 0;
	}

	private static int GetBits(CorLibTypeSignature type)
	{
		return type.ElementType switch
		{
			ElementType.Boolean => 1,
			ElementType.I1 or ElementType.U1 => 8,
			ElementType.I2 or ElementType.U2 or ElementType.Char => 16,
			ElementType.I4 or ElementType.U4 or ElementType.R4 => 32,
			ElementType.I8 or ElementType.U8 or ElementType.R8 => 64,
			_ => 0,
		};
	}
}
