using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

/// <summary>
/// The arithmetic with constants that takes place when the code of a method gets its arguments.
/// </summary>
internal class TermTransferTests
{
	private static readonly float[] Singles = [0f, -0f, 1f, -1f, 2f, 0.1f, -33.3f, 1e-20f, 1e20f, float.MaxValue, float.MinValue, 1.17549435E-38f, 1e-40f, float.Epsilon, float.PositiveInfinity, float.NegativeInfinity, float.NaN];
	private static readonly double[] Doubles = [0d, -0d, 1d, -1d, 2d, 0.1d, -33.3d, 1e-200d, 1e200d, double.MaxValue, double.MinValue, 2.2250738585072014E-308d, 1e-310d, double.Epsilon, double.PositiveInfinity, double.NegativeInfinity, double.NaN];

	private readonly SampleGame game = new();
	private readonly TermFactory source = new(EngineLimits.Default);
	private readonly TermFactory target = new(EngineLimits.Default);

	/// <summary>
	/// Nothing is computed that a processor, a compiler or a mode of either could see in another way: no NaN, whose bits differ, no infinity,
	/// and no number that some of them round to zero. The sign of zero counts.
	/// </summary>
	[Test]
	public async Task OnlyOrdinaryNumbersAreComputed()
	{
		int computed = 0;
		int left = 0;
		using (Assert.Multiple())
		{
			foreach (TermKind kind in new[] { TermKind.FloatAdd, TermKind.FloatMultiply, TermKind.FloatDivide })
			{
				foreach (float x in Singles)
				{
					foreach (float y in Singles)
					{
						float expected = kind switch { TermKind.FloatAdd => x + y, TermKind.FloatMultiply => x * y, _ => x / y };
						bool isOrdinary = IsOrdinary(x) && IsOrdinary(y) && IsOrdinary(expected);
						await Check(kind, BitConverter.SingleToUInt32Bits(x), BitConverter.SingleToUInt32Bits(y), BitConverter.SingleToUInt32Bits(expected), 32, isOrdinary);
					}
				}
				foreach (double x in Doubles)
				{
					foreach (double y in Doubles)
					{
						double expected = kind switch { TermKind.FloatAdd => x + y, TermKind.FloatMultiply => x * y, _ => x / y };
						bool isOrdinary = (x == 0 || double.IsNormal(x)) && (y == 0 || double.IsNormal(y)) && (expected == 0 || double.IsNormal(expected));
						await Check(kind, BitConverter.DoubleToUInt64Bits(x), BitConverter.DoubleToUInt64Bits(y), BitConverter.DoubleToUInt64Bits(expected), 64, isOrdinary);
					}
				}
			}
			await Assert.That(computed).IsGreaterThan(300);
			await Assert.That(left).IsGreaterThan(300);
		}

		async Task Check(TermKind kind, ulong x, ulong y, ulong expected, int width, bool isOrdinary)
		{
			ManagedType type = game.FindSystemType(width == 32 ? "Single" : "Double");
			Term first = source.Argument(0, type);
			Term second = source.Argument(1, type);
			TermTransfer transfer = new(target);
			transfer.Set(first, target.Constant(x, width));
			transfer.Set(second, target.Constant(y, width));
			Term result = transfer.Get(source.FloatOperation(kind, first, second));
			bool isSimple = (kind is TermKind.FloatMultiply && (IsOne(x) || IsOne(y))) || (kind is TermKind.FloatDivide && IsOne(y));
			if (isOrdinary)
			{
				computed++;
				await Assert.That(result).IsEqualTo(target.Constant(expected, width)).Because($"{kind} {x:x} {y:x}");
			}
			else if (!isSimple)
			{
				left++;
				await Assert.That(result.IsConstant).IsFalse().Because($"{kind} {x:x} {y:x} is {result}");
			}

			bool IsOne(ulong bits)
			{
				return bits == (width == 32 ? BitConverter.SingleToUInt32Bits(1f) : BitConverter.DoubleToUInt64Bits(1d));
			}
		}
	}

	/// <summary>
	/// The product of a method is computed before it is added to something, as its source says it. A compiler that did both at once would get
	/// another number, and then the two are not the same.
	/// </summary>
	[Test]
	public async Task EachOperationIsRoundedOnItsOwn()
	{
		ManagedType type = game.Single;
		Term sum = source.FloatOperation(TermKind.FloatAdd, source.FloatOperation(TermKind.FloatMultiply, source.Argument(0, type), source.Argument(1, type)), source.Argument(2, type));
		TermTransfer transfer = new(target);
		float x = 1.0000001f;
		float z = -1.0000002f;
		transfer.Set(source.Argument(0, type), Number(x));
		transfer.Set(source.Argument(1, type), Number(x));
		transfer.Set(source.Argument(2, type), Number(z));
		float expected = (float)(x * x) + z;

		using (Assert.Multiple())
		{
			await Assert.That(expected).IsNotEqualTo(MathF.FusedMultiplyAdd(x, x, z));
			await Assert.That(transfer.Get(sum)).IsEqualTo(Number(expected));
		}
	}

	/// <summary>
	/// A conversion can change a number, so nothing is computed across one.
	/// </summary>
	[Test]
	public async Task AValueThatIsNoConstantStays()
	{
		ManagedType type = game.Single;
		TermTransfer transfer = new(target);
		Term other = target.Argument(3, type);
		transfer.Set(source.Argument(0, type), other);
		transfer.Set(source.Argument(1, type), Number(3f));

		await Assert.That(transfer.Get(source.FloatOperation(TermKind.FloatDivide, source.Argument(0, type), source.Argument(1, type))))
			.IsEqualTo(target.FloatOperation(TermKind.FloatDivide, other, Number(3f)));
	}

	private Term Number(float value)
	{
		return target.Constant(BitConverter.SingleToUInt32Bits(value), 32);
	}

	private static bool IsOrdinary(float value)
	{
		return value == 0 || float.IsNormal(value);
	}
}
