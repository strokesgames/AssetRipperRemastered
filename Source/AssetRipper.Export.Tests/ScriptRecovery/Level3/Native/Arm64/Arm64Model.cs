using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Executes one instruction on terms, starting with an unknown value in every register, flag and place in memory, and then computes the
/// values for particular inputs.
/// </summary>
internal sealed class Arm64Model : Arm64Machine
{
	private readonly Term[] general = new Term[32];
	private readonly Term[] vectors = new Term[32];
	private readonly List<(Term Leaf, Func<Arm64Processor, UInt128> GetValue)> inputs = [];
	private readonly List<(Term Leaf, Term Address)> loads = [];
	private readonly List<(Term Address, Term Value)> stores = [];

	public override NativeFlags Flags { get; set; }

	public Arm64Model(in Arm64Code code)
		: base(new TermFactory(EngineLimits.Default))
	{
		for (int i = 0; i < general.Length; i++)
		{
			int register = i;
			general[i] = AddInput(64, p => p.X[register]);
			vectors[i] = AddInput(128, p => p.V[register]);
		}
		Term n = AddInput(1, p => p.N ? 1u : 0u);
		Term z = AddInput(1, p => p.Z ? 1u : 0u);
		Term c = AddInput(1, p => p.C ? 1u : 0u);
		Term v = AddInput(1, p => p.O ? 1u : 0u);
		// The carry flag of the terms says the opposite.
		Flags = NativeFlags.Create(Terms, Terms.Not(c), z, n, v, Terms.Undefined(1));
		if (code.Operation is Arm64Operation.DivideSigned or Arm64Operation.DivideUnsigned)
		{
			Arm64IntegerSemantics.Divide(this, code);
		}
		else
		{
			Arm64Semantics.Execute(this, code);
		}
	}

	protected override Term Read(NativeRegister register)
	{
		return (register.IsVector ? vectors : general)[register.Index];
	}

	protected override void Write(NativeRegister register, Term value)
	{
		(register.IsVector ? vectors : general)[register.Index] = value;
	}

	public override Term Load(Term address, int width)
	{
		Term value = Terms.Symbol(1, loads.Count, width, null);
		loads.Add((value, address));
		return value;
	}

	public override void Store(Term address, Term value)
	{
		stores.Add((address, value));
	}

	public override Term CreateImageAddress(ulong address)
	{
		return Terms.Constant(address, 64);
	}

	/// <summary>
	/// Compares the values that the terms have for some inputs with those of the reference.
	/// </summary>
	/// <returns>What is different, or null.</returns>
	public string? Compare(Arm64Processor before, Arm64Processor after)
	{
		Dictionary<Term, UInt128> values = inputs.ToDictionary(i => i.Leaf, i => i.GetValue(before));
		foreach ((Term leaf, Term address) in loads)
		{
			values.Add(leaf, before.Read((ulong)Evaluate(address), leaf.Width / 8));
		}
		for (int i = 0; i < general.Length; i++)
		{
			if (CompareValue($"x{i}", general[i], after.X[i]) is { } difference)
			{
				return difference;
			}
			if (CompareValue($"v{i}", vectors[i], after.V[i]) is { } vectorDifference)
			{
				return vectorDifference;
			}
		}
		foreach ((Arm64Condition condition, bool flag) in new[] { (Arm64Condition.Negative, after.N), (Arm64Condition.Equal, after.Z), (Arm64Condition.CarrySet, after.C), (Arm64Condition.Overflow, after.O) })
		{
			if (CompareValue(condition.ToString(), Arm64Conditions.Get(Terms, Flags, condition), flag ? 1u : 0u) is { } difference)
			{
				return difference;
			}
		}
		for (int i = 0; i < 16; i++)
		{
			if (CompareValue(((Arm64Condition)i).ToString(), Arm64Conditions.Get(Terms, Flags, (Arm64Condition)i), after.Holds(i) ? 1u : 0u) is { } difference)
			{
				return difference;
			}
		}
		SortedDictionary<ulong, byte> written = [];
		foreach ((Term address, Term value) in stores)
		{
			ulong start = (ulong)Evaluate(address);
			UInt128 bits = Evaluate(value);
			for (int i = 0; i < value.Width / 8; i++)
			{
				written[unchecked(start + (ulong)i)] = (byte)((bits >> (i * 8)) & 0xFF);
			}
		}
		return written.SequenceEqual(after.Written) ? null : $"memory is {string.Join(" ", written)} instead of {string.Join(" ", after.Written)}";

		string? CompareValue(string name, Term term, UInt128 expected)
		{
			UInt128 value = Evaluate(term);
			return InstructionModel.AreSameNumbers(value, expected) ? null : $"{name} is {value:x} instead of {expected:x} from {term}";
		}

		UInt128 Evaluate(Term term)
		{
			return new TermEvaluator(values).Evaluate(term);
		}
	}

	/// <summary>
	/// Executes another instruction and gives the number in <c>s0</c> for a number that was there before.
	/// </summary>
	public float Continue(in Arm64Code code, uint input)
	{
		Arm64Semantics.Execute(this, code);
		Arm64Processor before = new();
		before.V[0] = input;
		Dictionary<Term, UInt128> values = inputs.ToDictionary(i => i.Leaf, i => i.GetValue(before));
		return BitConverter.UInt32BitsToSingle((uint)new TermEvaluator(values).Evaluate(ReadVector(0, 32)));
	}

	private Term AddInput(int width, Func<Arm64Processor, UInt128> getValue)
	{
		Term leaf = Terms.Symbol(0, inputs.Count, width, null);
		inputs.Add((leaf, getValue));
		return leaf;
	}
}
