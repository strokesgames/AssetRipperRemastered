using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Runs random IL on this runtime and evaluates it to terms, and checks that both give the same number or exception.
/// </summary>
/// <remarks>
/// The runtime knows nothing about terms, so a wrong meaning of an instruction shows here even if the machine code side has the same
/// mistake. The environment variable <c>ASSETRIPPER_IL_ROUNDS</c> sets the number of programs per seed for a longer run.
/// </remarks>
internal class IlNumberFuzzTests
{
	private const int DefaultRounds = 1500;
	private const int CallsPerProgram = 12;
	private static readonly long[] SpecialValues =
	[
		0, 1, 2, 3, 7, 10, 31, 32, 63, 64, 127, 128, 255, 256, 32767, 32768, 65535, 65536, int.MaxValue, 0x80000000, uint.MaxValue, 0x100000000,
		long.MaxValue, long.MinValue, int.MinValue, short.MinValue, sbyte.MinValue, -1, -2, -10,
	];
	private static readonly double[] SpecialNumbers = [0, -0.0, 1, -1, 0.5, 2, 3, 1e10, -1e10, 1e300, double.NaN, double.PositiveInfinity, double.NegativeInfinity, int.MaxValue, 0.1];

	[Test]
	[Arguments(1)]
	[Arguments(2)]
	[Arguments(3)]
	[Arguments(4)]
	public async Task EveryInstructionComputesWhatTheRuntimeComputes(int seed)
	{
		int rounds = int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_IL_ROUNDS"), out int value) ? value : DefaultRounds;
		SampleGame game = new();
		ProofSamples samples = new(game);
		Random random = new(seed);
		string? problem = null;
		int returned = 0;
		int thrown = 0;
		for (int round = 0; round < rounds && problem is null; round++)
		{
			NumberProgram program = new(random);
			ManagedMethod method = samples.AddMethod($"Program{round}", game.Int64, game.Int32, game.Int32, game.Int64, game.Int64, game.Single, game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Double));
			problem = program.Run(game, method, ref returned, ref thrown);
			problem = problem is null ? null : $"seed {seed}, round {round}: {problem}";
		}

		using (Assert.Multiple())
		{
			await Assert.That(problem).IsNull();
			await Assert.That(returned).IsGreaterThan(rounds * CallsPerProgram / 2);
			await Assert.That(thrown).IsGreaterThan(rounds / 20).Because("divisions have to fail now and then");
		}
	}

	/// <summary>
	/// One random method without memory that returns a number of 64 bits.
	/// </summary>
	private sealed class NumberProgram
	{
		private readonly Random random;
		private readonly List<CilInstruction> code = [];
		private readonly List<IlStackKind> stack = [];

		public NumberProgram(Random random)
		{
			this.random = random;
			int steps = random.Next(4, 14);
			for (int i = 0; i < steps; i++)
			{
				AddStep();
			}
			AddChoice();
			Finish();
		}

		public string? Run(SampleGame game, ManagedMethod method, ref int returned, ref int thrown)
		{
			DynamicMethod compiled = Compile();
			for (int i = 0; i < CallsPerProgram; i++)
			{
				object[] arguments = [unchecked((int)PickNumber()), unchecked((int)PickNumber()), PickNumber(), PickNumber(), (float)PickFloat(), PickFloat()];
				string expected;
				try
				{
					expected = ((long)compiled.Invoke(null, arguments)!).ToString("x");
					returned++;
				}
				catch (TargetInvocationException exception)
				{
					expected = exception.InnerException!.GetType().Name;
					thrown++;
				}
				string actual = Evaluate(game, method, arguments);
				if (actual != expected)
				{
					return $"{string.Join("; ", code.Select(c => c.ToString()))}\nwith {string.Join(", ", arguments)} gives {actual} instead of {expected}";
				}
			}
			return null;
		}

		/// <summary>
		/// Evaluates the path that particular arguments take and computes the value of the result.
		/// </summary>
		private string Evaluate(SampleGame game, ManagedMethod method, object[] arguments)
		{
			TermFactory terms = new(EngineLimits.Default);
			Dictionary<Term, UInt128> inputs = [];
			ImmutableArray<IlSlot>.Builder slots = ImmutableArray.CreateBuilder<IlSlot>();
			for (int i = 0; i < arguments.Length; i++)
			{
				ManagedType type = method.ArgumentTypes[i];
				Term argument = terms.Argument(i, type);
				inputs.Add(argument, arguments[i] switch
				{
					int number => unchecked((uint)number),
					long number => unchecked((ulong)number),
					float number => BitConverter.SingleToUInt32Bits(number),
					double number => BitConverter.DoubleToUInt64Bits(number),
					_ => throw new NotSupportedException(),
				});
				slots.Add(new IlSlot(type, IlConversions.FromLocation(terms, argument, type)));
			}
			KnownInputs values = new(inputs);
			EffectRecorder recorder = new(terms, 0, [], []);
			IlContext context = new(game.Model, new ModelMembers(game.Model), new SampleTypeLayout(game.Model), terms, recorder);
			IlState state = new(method, new IlCode(ProofSample.CreateBody(code, [])), 0, slots.ToImmutable(), []);
			IlExit exit = new IlEvaluator(context, values, new HashSet<int>()).Run(state, new HashSet<int>());
			foreach (Effect effect in recorder.Effects)
			{
				if (values.Decide(effect.Arguments[0]))
				{
					return $"{effect.Exception}Exception";
				}
			}
			return ((ulong)new TermEvaluator(inputs).Evaluate(exit.Value!)).ToString("x");
		}

		private DynamicMethod Compile()
		{
			DynamicMethod method = new("Program", typeof(long), [typeof(int), typeof(int), typeof(long), typeof(long), typeof(float), typeof(double)]);
			ILGenerator generator = method.GetILGenerator();
			Label[] labels = [.. code.Select(_ => generator.DefineLabel())];
			for (int i = 0; i < code.Count; i++)
			{
				generator.MarkLabel(labels[i]);
				OpCode opCode = Translate(code[i].OpCode);
				switch (code[i].Operand)
				{
					case null:
						generator.Emit(opCode);
						break;
					case int target when code[i].IsBranch():
						generator.Emit(opCode, labels[target]);
						break;
					case int number:
						generator.Emit(opCode, number);
						break;
					case long number:
						generator.Emit(opCode, number);
						break;
					case float number:
						generator.Emit(opCode, number);
						break;
					case double number:
						generator.Emit(opCode, number);
						break;
					case byte index:
						generator.Emit(opCode, index);
						break;
				}
			}
			return method;
		}

		private static OpCode Translate(CilOpCode opCode)
		{
			foreach (FieldInfo field in typeof(OpCodes).GetFields())
			{
				if (field.GetValue(null) is OpCode result && result.Name == opCode.Mnemonic)
				{
					return result;
				}
			}
			throw new NotSupportedException(opCode.Mnemonic);
		}

		private void AddStep()
		{
			if (stack.Count == 0 || (stack.Count < 4 && random.Next(3) == 0))
			{
				Push();
				return;
			}
			IlStackKind top = stack[^1];
			bool isFloat = top is IlStackKind.Float32 or IlStackKind.Float64;
			bool isPair = stack.Count > 1 && stack[^2] == top;
			switch (random.Next(6))
			{
				case 0 when !isFloat:
					Add(random.Next(2) == 0 ? CilOpCodes.Neg : CilOpCodes.Not);
					break;
				case 0:
					Add(CilOpCodes.Neg);
					break;
				case 1:
					AddConversion(isFloat);
					break;
				case 2 when top is IlStackKind.Int32 or IlStackKind.Int64:
					AddShift(top);
					break;
				case 3 when isPair:
					Add(Pick(CilOpCodes.Ceq, CilOpCodes.Clt, CilOpCodes.Clt_Un, CilOpCodes.Cgt, CilOpCodes.Cgt_Un));
					stack.RemoveRange(stack.Count - 2, 2);
					stack.Add(IlStackKind.Int32);
					break;
				default:
					if (!isPair)
					{
						Push(top);
					}
					Add(isFloat
						? Pick(CilOpCodes.Add, CilOpCodes.Sub, CilOpCodes.Mul, CilOpCodes.Div)
						: Pick(CilOpCodes.Add, CilOpCodes.Sub, CilOpCodes.Mul, CilOpCodes.And, CilOpCodes.Or, CilOpCodes.Xor, CilOpCodes.Div, CilOpCodes.Div_Un, CilOpCodes.Rem, CilOpCodes.Rem_Un));
					stack.RemoveAt(stack.Count - 1);
					break;
			}
		}

		private void AddConversion(bool isFloat)
		{
			(CilOpCode opCode, IlStackKind kind) = isFloat
				? Pick((CilOpCodes.Conv_R4, IlStackKind.Float32), (CilOpCodes.Conv_R8, IlStackKind.Float64))
				: Pick((CilOpCodes.Conv_I1, IlStackKind.Int32), (CilOpCodes.Conv_U1, IlStackKind.Int32), (CilOpCodes.Conv_I2, IlStackKind.Int32), (CilOpCodes.Conv_U2, IlStackKind.Int32),
					(CilOpCodes.Conv_I4, IlStackKind.Int32), (CilOpCodes.Conv_U4, IlStackKind.Int32), (CilOpCodes.Conv_I8, IlStackKind.Int64), (CilOpCodes.Conv_U8, IlStackKind.Int64),
					(CilOpCodes.Conv_R8, IlStackKind.Float64));
			Add(opCode);
			stack[^1] = kind;
		}

		/// <summary>
		/// Shifts by a count that C# has cut to the width.
		/// </summary>
		private void AddShift(IlStackKind kind)
		{
			Add(CilOpCodes.Ldarg_1);
			Add(CilOpCodes.Ldc_I4, kind is IlStackKind.Int32 ? 31 : 63);
			Add(CilOpCodes.And);
			Add(Pick(CilOpCodes.Shl, CilOpCodes.Shr, CilOpCodes.Shr_Un));
		}

		/// <summary>
		/// Goes one of two ways and leaves another number on the stack on each.
		/// </summary>
		private void AddChoice()
		{
			IlStackKind kind = Pick(IlStackKind.Int32, IlStackKind.Int64, IlStackKind.Float32, IlStackKind.Float64);
			Push(kind);
			Push(kind);
			int branch = code.Count;
			CilOpCode comparison = Pick(CilOpCodes.Beq, CilOpCodes.Bne_Un, CilOpCodes.Blt, CilOpCodes.Blt_Un, CilOpCodes.Ble, CilOpCodes.Ble_Un, CilOpCodes.Bgt, CilOpCodes.Bgt_Un, CilOpCodes.Bge, CilOpCodes.Bge_Un);
			Add(comparison, branch + 3);
			stack.RemoveRange(stack.Count - 2, 2);
			Add(CilOpCodes.Ldc_I4_7);
			Add(CilOpCodes.Br, branch + 4);
			Add(CilOpCodes.Ldc_I4_8);
			stack.Add(IlStackKind.Int32);
		}

		/// <summary>
		/// Combines everything on the stack into one number of 64 bits.
		/// </summary>
		private void Finish()
		{
			for (int i = stack.Count - 1; i >= 0; i--)
			{
				if (stack[i] is IlStackKind.Float32 or IlStackKind.Float64)
				{
					// Which bits a result has that is not a number is open, so only a comparison of it is used.
					Push(stack[i]);
					Add(CilOpCodes.Cgt);
				}
				Add(CilOpCodes.Conv_I8);
				if (i > 0)
				{
					// The third argument collects the numbers, because the next one can be a floating-point number.
					Add(CilOpCodes.Ldarg_2);
					Add(CilOpCodes.Xor);
					Add(CilOpCodes.Starg_S, (byte)2);
				}
			}
			Add(CilOpCodes.Ldarg_2);
			Add(CilOpCodes.Add);
			Add(CilOpCodes.Ret);
		}

		/// <summary>
		/// Loads an argument or a constant.
		/// </summary>
		/// <remarks>
		/// The smallest number is never a constant, only the value of an argument. The optimizer of .NET 11.0.1 replaces
		/// <c>-(x / int.MinValue)</c> by <c>x / int.MinValue</c>, which is wrong if both are the smallest number.
		/// </remarks>
		private void Push(IlStackKind? wanted = null)
		{
			IlStackKind kind = wanted ?? Pick(IlStackKind.Int32, IlStackKind.Int32, IlStackKind.Int64, IlStackKind.Float32, IlStackKind.Float64);
			bool isConstant = random.Next(3) == 0;
			switch (kind)
			{
				case IlStackKind.Int32:
					Add(isConstant ? CilOpCodes.Ldc_I4 : Pick(CilOpCodes.Ldarg_0, CilOpCodes.Ldarg_1), isConstant ? int.Max(unchecked((int)PickNumber()), -int.MaxValue) : null);
					break;
				case IlStackKind.Int64:
					Add(isConstant ? CilOpCodes.Ldc_I8 : Pick(CilOpCodes.Ldarg_2, CilOpCodes.Ldarg_3), isConstant ? long.Max(PickNumber(), -long.MaxValue) : null);
					break;
				case IlStackKind.Float32:
					Add(isConstant ? CilOpCodes.Ldc_R4 : CilOpCodes.Ldarg_S, isConstant ? (object)(float)PickFloat() : (byte)4);
					break;
				default:
					Add(isConstant ? CilOpCodes.Ldc_R8 : CilOpCodes.Ldarg_S, isConstant ? (object)PickFloat() : (byte)5);
					break;
			}
			stack.Add(kind);
		}

		private void Add(CilOpCode opCode, object? operand = null)
		{
			code.Add(new CilInstruction(opCode, operand));
		}

		private T Pick<T>(params ImmutableArray<T> choices)
		{
			return choices[random.Next(choices.Length)];
		}

		private long PickNumber()
		{
			return random.Next(3) == 0 ? random.NextInt64(long.MinValue, long.MaxValue) : SpecialValues[random.Next(SpecialValues.Length)];
		}

		private double PickFloat()
		{
			return random.Next(3) == 0 ? (random.NextDouble() - 0.5) * 1000 : SpecialNumbers[random.Next(SpecialNumbers.Length)];
		}
	}

	/// <summary>
	/// Decides conditions for particular arguments.
	/// </summary>
	private sealed class KnownInputs : IIlDecisions
	{
		private readonly Dictionary<Term, UInt128> inputs;

		public KnownInputs(Dictionary<Term, UInt128> inputs)
		{
			this.inputs = inputs;
		}

		public bool Decide(Term condition)
		{
			return new TermEvaluator(inputs).Evaluate(condition) != UInt128.Zero;
		}
	}
}
