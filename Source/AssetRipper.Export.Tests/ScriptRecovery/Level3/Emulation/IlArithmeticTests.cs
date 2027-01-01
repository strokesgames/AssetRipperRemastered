using AsmResolver.PE.DotNet.Cil;
using System.Reflection.Emit;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Checks what the IL machine calculates against the runtime of these tests.
/// </summary>
internal class IlArithmeticTests
{
	private const int Runs = 400;

	private static readonly Type[] Types = [typeof(int), typeof(long), typeof(float), typeof(double)];

	/// <summary>
	/// The instructions for two numbers, and whether they also work with a fraction.
	/// </summary>
	public static IEnumerable<(CilCode Code, bool WorksWithFractions)> Calculations =>
	[
		(CilCode.Add, true), (CilCode.Sub, true), (CilCode.Mul, true), (CilCode.Div, true), (CilCode.Rem, true),
		(CilCode.And, false), (CilCode.Or, false), (CilCode.Xor, false), (CilCode.Div_Un, false), (CilCode.Rem_Un, false),
		(CilCode.Add_Ovf, false), (CilCode.Add_Ovf_Un, false), (CilCode.Sub_Ovf, false), (CilCode.Sub_Ovf_Un, false), (CilCode.Mul_Ovf, false), (CilCode.Mul_Ovf_Un, false),
		(CilCode.Ceq, true), (CilCode.Clt, true), (CilCode.Clt_Un, true), (CilCode.Cgt, true), (CilCode.Cgt_Un, true),
	];

	/// <summary>
	/// The instructions that make a number of another type.
	/// </summary>
	public static IEnumerable<CilCode> Conversions => Enum.GetValues<CilCode>().Where(IlArithmetic.IsConversion);

	/// <summary>
	/// Two numbers give the same result, or the same exception.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Calculations))]
	public async Task CalculationsAreThoseOfTheRuntime(CilCode code, bool worksWithFractions)
	{
		List<string> differences = [];
		Random random = new(1);
		foreach (Type type in worksWithFractions ? Types : Types[..2])
		{
			Type result = code is CilCode.Ceq or CilCode.Clt or CilCode.Clt_Un or CilCode.Cgt or CilCode.Cgt_Un ? typeof(int) : type;
			Func<object, object, object> run = Create(code, type, type, result);
			for (int i = 0; i < Runs; i++)
			{
				object a = CreateValue(random, type);
				object b = random.Next(4) == 0 ? a : CreateValue(random, type);
				if (code is CilCode.Div or CilCode.Rem && b is -1 or -1L)
				{
					// The smallest number divided by this one stops the processor.
					continue;
				}
				string expected = Describe(() => run.Invoke(a, b));
				string actual = Describe(() => ToObject(Calculate(code, ToValue(a), ToValue(b)), result));
				if (expected != actual)
				{
					differences.Add($"{a} {code} {b}: {actual} instead of {expected}");
				}
			}
		}
		await Assert.That(differences).IsEmpty();
	}

	/// <summary>
	/// A number becomes the same one of another type, or the same exception. Numbers with a fraction that do not fit are left out: no rule says what they become.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(Conversions))]
	public async Task ConversionsAreThoseOfTheRuntime(CilCode code)
	{
		List<string> differences = [];
		Random random = new(1);
		bool isChecked = code.ToString().Contains("Ovf", StringComparison.Ordinal);
		Type result = code is CilCode.Conv_R4 ? typeof(float) : code is CilCode.Conv_R8 or CilCode.Conv_R_Un ? typeof(double)
			: code.ToString().Replace("_Un", "", StringComparison.Ordinal)[^1] is '8' or 'I' or 'U' ? typeof(long) : typeof(int);
		foreach (Type type in Types)
		{
			if (code is CilCode.Conv_R_Un && (type == typeof(float) || type == typeof(double)))
			{
				continue;
			}
			Func<object, object, object> run = Create(code, type, null, result);
			for (int i = 0; i < Runs; i++)
			{
				object value = CreateValue(random, type);
				if (!isChecked && result != typeof(float) && result != typeof(double) && value is float or double && !(Math.Abs(Convert.ToDouble(value, null)) < 100))
				{
					value = type == typeof(float) ? (object)(float)(random.Next(0, 100) + 0.7) : random.Next(0, 100) + 0.7;
				}
				if (value is < 0f or < 0d && code.ToString().Contains('U', StringComparison.Ordinal) && !isChecked)
				{
					continue;
				}
				string expected = Describe(() => run.Invoke(value, value));
				string actual = Describe(() => ToObject(IlArithmetic.Convert(code, ToValue(value), n => new InvalidOperationException(n)), result));
				if (expected != actual)
				{
					differences.Add($"{code} of {value} ({type.Name}): {actual} instead of {expected}");
				}
			}
		}
		await Assert.That(differences).IsEmpty();
	}

	private static NativeValue Calculate(CilCode code, NativeValue a, NativeValue b)
	{
		return code switch
		{
			CilCode.Ceq => NativeValue.Of(IlArithmetic.IsEqual(a, b) ? 1 : 0),
			CilCode.Clt => NativeValue.Of(IlArithmetic.IsLess(a, b, false, false) ? 1 : 0),
			CilCode.Clt_Un => NativeValue.Of(IlArithmetic.IsLess(a, b, true, true) ? 1 : 0),
			CilCode.Cgt => NativeValue.Of(IlArithmetic.IsLess(b, a, false, false) ? 1 : 0),
			CilCode.Cgt_Un => NativeValue.Of(IlArithmetic.IsLess(b, a, true, true) ? 1 : 0),
			_ => IlArithmetic.Calculate(code, a, b, n => new InvalidOperationException(n)),
		};
	}

	/// <summary>
	/// Makes a method that only has one instruction and its operands.
	/// </summary>
	private static Func<object, object, object> Create(CilCode code, Type first, Type? second, Type result)
	{
		OpCode instruction = (OpCode)typeof(OpCodes).GetField(code.ToString())!.GetValue(null)!;
		DynamicMethod method = new("Run", typeof(object), [typeof(object), typeof(object)]);
		ILGenerator il = method.GetILGenerator();
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Unbox_Any, first);
		if (second is not null)
		{
			il.Emit(OpCodes.Ldarg_1);
			il.Emit(OpCodes.Unbox_Any, second);
		}
		il.Emit(instruction);
		il.Emit(OpCodes.Box, result);
		il.Emit(OpCodes.Ret);
		return method.CreateDelegate<Func<object, object, object>>();
	}

	private static string Describe(Func<object> run)
	{
		try
		{
			return run.Invoke() switch
			{
				float single => float.IsNaN(single) ? "NaN" : $"{BitConverter.SingleToInt32Bits(single):X}",
				double real => double.IsNaN(real) ? "NaN" : $"{BitConverter.DoubleToInt64Bits(real):X}",
				object other => $"{other}",
			};
		}
		catch (InvalidOperationException exception)
		{
			return exception.Message;
		}
		catch (ArithmeticException exception)
		{
			return exception.GetType().Name;
		}
	}

	private static NativeValue ToValue(object value)
	{
		return value switch
		{
			int number => NativeValue.Of(number),
			long number => NativeValue.Of(number),
			float number => NativeValue.Of(number),
			_ => NativeValue.Of((double)value),
		};
	}

	private static object ToObject(NativeValue value, Type type)
	{
		return type == typeof(int) ? (object)value.Int32 : type == typeof(long) ? (object)value.Wide : type == typeof(float) ? (object)value.Single : value.Real;
	}

	private static object CreateValue(Random random, Type type)
	{
		long[] whole = [0, 1, -1, 2, 7, 127, 128, 255, 256, 32767, 32768, 65535, 65536, int.MaxValue, int.MinValue, uint.MaxValue, long.MaxValue, long.MinValue];
		double[] real = [0, -0.0, 1, -1, 0.5, 254.9, 255.5, -128.5, -129, 65535.5, 2147483647, 2147483648, -2147483649, 4294967295.5, 9.2e18, 9.3e18, 1.9e19, double.NaN, double.PositiveInfinity, double.NegativeInfinity];
		long number = random.Next(2) == 0 ? whole[random.Next(whole.Length)] : random.NextInt64(long.MinValue, long.MaxValue) >> random.Next(64);
		double fraction = random.Next(2) == 0 ? real[random.Next(real.Length)] : random.Next(-100000, 100000) / 16.0;
		return unchecked(type == typeof(int) ? (object)(int)number : type == typeof(long) ? (object)number : type == typeof(float) ? (object)(float)fraction : fraction);
	}
}
