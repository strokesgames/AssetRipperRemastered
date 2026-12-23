using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Adds a method to the class <c>Unit</c> of a <see cref="SampleGame"/> and makes up what it does.
/// </summary>
/// <remarks>
/// The method keeps every value it ever got and uses any of them at any later time, as machine code does with registers. A C# method
/// that does the same always exists, because every value that is read from memory is also used.
/// </remarks>
internal sealed class RandomMethod
{
	private static readonly long[] Numbers = [0, 1, 2, 3, 5, 7, 8, 10, 31, 100, 127, 128, 255, 256, 1000, 32767, 65535, int.MaxValue, int.MinValue, -1, -2, -10, 1L << 40];
	private static readonly float[] Reals = [0f, 1f, 0.5f, -2f, 100f];
	private static readonly string[] Texts = ["", "unit", "a\nb"];

	private readonly SampleGame game;
	private readonly Random random;
	private readonly TermFactory terms = new(EngineLimits.Default);
	private readonly List<(Term Term, ManagedType Type)> values = [];
	private readonly List<(Term Term, ManagedType Type)> reads = [];
	private readonly ManagedMethod method;
	private EffectRecorder recorder;

	private RandomMethod(SampleGame game, Random random, string name)
	{
		this.game = game;
		this.random = random;
		ManagedType[] types = [game.Int32, game.Boolean, game.Byte, game.Int64, game.Single, game.Unit, game.Model.StringType, game.FindField("Unit", "level").Type];
		CorLibTypeFactory factory = game.Scripts.CorLibTypeFactory;
		bool isStatic = random.Next(4) == 0;
		TypeSignature returnType = random.Next(3) == 0 ? factory.Void : Pick(types).Signature;
		TypeSignature[] parameters = [.. Enumerable.Range(0, random.Next(5)).Select(_ => Pick(types).Signature)];
		MethodSignature signature = isStatic ? MethodSignature.CreateStatic(returnType, parameters) : MethodSignature.CreateInstance(returnType, parameters);
		MethodDefinition definition = new(name, MethodAttributes.Public | (isStatic ? MethodAttributes.Static : 0), signature);
		game.Unit.Definition!.Methods.Add(definition);
		method = game.Model.GetManagedMethod(definition);
		recorder = new EffectRecorder(terms, 0, EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method));
	}

	/// <summary>
	/// Creates a method.
	/// </summary>
	public static LiftedMethod Create(SampleGame game, Random random, string name)
	{
		return new RandomMethod(game, random, name).Create();
	}

	/// <summary>
	/// Creates a method with several blocks, whose branches lead anywhere.
	/// </summary>
	/// <returns>The method, or null if its blocks do not fit together.</returns>
	public static LiftedMethod? CreateWithBranches(SampleGame game, Random random, string name)
	{
		LiftedMethod method = new RandomMethod(game, random, name).CreateBlocks(random.Next(2, 9));
		return LiftedMethodValidator.FindProblem(method) is null ? method : null;
	}

	private LiftedMethod CreateBlocks(int count)
	{
		ManagedType[] types = [game.Int32, game.Boolean, game.Byte, game.Int64, game.Single, game.Unit, game.Model.StringType, game.FindField("Unit", "level").Type];
		(Term Term, ManagedType Type)[][] parameters = new (Term Term, ManagedType Type)[count][];
		ImmutableArray<Term> facts = EntryFacts.GetNonNull(method, terms);
		HashSet<Term>[] nonNull = [.. Enumerable.Range(0, count).Select(_ => facts.ToHashSet())];
		for (int block = 0; block < count; block++)
		{
			parameters[block] = [.. Enumerable.Range(0, block == 0 ? 0 : random.Next(4)).Select(i => CreateParameter(block, i, Pick(types)))];
			nonNull[block].UnionWith(parameters[block].Where(p => p.Type == game.Unit && random.Next(3) == 0).Select(p => p.Term));
		}
		ImmutableArray<LiftedBlock>.Builder blocks = ImmutableArray.CreateBuilder<LiftedBlock>();
		HashSet<int> reached = [0];
		for (int block = 0; block < count; block++)
		{
			recorder = new EffectRecorder(terms, block, nonNull[block], EntryFacts.GetInitializedClasses(method));
			values.Clear();
			reads.Clear();
			for (int i = 0; i < method.ArgumentTypes.Length; i++)
			{
				values.Add((terms.Argument(i, method.ArgumentTypes[i]), method.ArgumentTypes[i]));
			}
			values.AddRange(parameters[block]);
			for (int steps = random.Next(0, 5); steps > 0; steps--)
			{
				Step();
			}
			List<int> targets = CreateTargets(block, count, reached);
			reached.UnionWith(targets);
			ImmutableArray<BlockEdge> edges = [.. targets.Select(t => new BlockEdge(t, [.. parameters[t].Select(p => FindArgument(p, nonNull[t]))]))];
			Term? result = null;
			if (edges.IsEmpty)
			{
				result = method.ReturnType.Kind is ManagedTypeKind.Void ? null : Find(method.ReturnType);
			}
			else if (edges.Length == 2)
			{
				result = FindCondition();
			}
			else if (edges.Length > 2)
			{
				// A value that has only a few numbers would leave some cases without a way to them.
				result = values.Where(v => v.Type == game.Int32 && v.Term.Type is not null).Select(v => v.Term).LastOrDefault() ?? recorder.Call(0, game.FindMethod("Unit", "GetCount"), []);
			}
			UseAllReads([result, .. edges.SelectMany(e => e.Arguments)]);
			BlockExit exit = edges.Length switch
			{
				0 => BlockExit.Return(result),
				1 => BlockExit.Jump(edges[0]),
				2 => BlockExit.Branch(result!, edges[0], edges[1]),
				_ => BlockExit.Switch(result!, edges[..^1], edges[^1]),
			};
			blocks.Add(new LiftedBlock(block, (ulong)random.Next(100), [.. parameters[block].Select(GetSymbol)], [.. nonNull[block].OrderBy(t => t.Id)], EntryFacts.GetInitializedClasses(method), [.. recorder.Effects], exit));
		}
		return new LiftedMethod(method, terms, [], blocks.ToImmutable());
	}

	/// <summary>
	/// The blocks behind a block. The next one is among them if no other leads to it.
	/// </summary>
	private List<int> CreateTargets(int block, int count, HashSet<int> reached)
	{
		bool isLast = block == count - 1;
		int size = random.Next(8) switch
		{
			0 => 0,
			1 or 2 => 1,
			7 => random.Next(3, 5),
			_ => 2,
		};
		if (isLast && !reached.Contains(block + 1))
		{
			size = random.Next(3) == 0 ? size : 0;
		}
		List<int> targets = [.. Enumerable.Range(0, size).Select(_ => random.Next(1, count))];
		if (!isLast && !reached.Contains(block + 1))
		{
			targets.Insert(random.Next(targets.Count + 1), block + 1);
		}
		return targets;
	}

	/// <summary>
	/// A parameter the way the values of the block use it. Some numbers have no type, and a <see cref="bool"/> can be a bit or a byte.
	/// </summary>
	private (Term Term, ManagedType Type) CreateParameter(int block, int index, ManagedType type)
	{
		bool isUntyped = type.Kind is not ManagedTypeKind.Reference && random.Next(3) == 0;
		int width = type.IsBoolean ? 1 : type.Width;
		Term parameter = terms.Symbol(block, index, width, isUntyped ? null : type);
		return (terms.ZeroExtend(parameter, type.Width), type);
	}

	private static Term GetSymbol((Term Term, ManagedType Type) parameter)
	{
		return parameter.Term.Kind is TermKind.ZeroExtend ? parameter.Term.Arguments[0] : parameter.Term;
	}

	private Term FindArgument((Term Term, ManagedType Type) parameter, HashSet<Term> nonNull)
	{
		if (nonNull.Contains(parameter.Term))
		{
			return PickObject();
		}
		return terms.Truncate(Find(parameter.Type), GetSymbol(parameter).Width);
	}

	private Term FindCondition()
	{
		for (int i = 0; i < 10; i++)
		{
			Term condition = random.Next(4) switch
			{
				0 => terms.IsZero(Find(game.Unit)),
				1 => terms.Not(terms.IsZero(Find(game.Unit))),
				2 => terms.Truncate(Find(game.Boolean), 1),
				_ => Compare(Find(game.Int32), Find(game.Int32)),
			};
			if (!condition.IsConstant)
			{
				return condition;
			}
		}
		return terms.Truncate(recorder.Call(0, game.FindMethod("Unit", "IsAlive"), [PickObject()])!, 1);
	}

	private LiftedMethod Create()
	{
		for (int i = 0; i < method.ArgumentTypes.Length; i++)
		{
			values.Add((terms.Argument(i, method.ArgumentTypes[i]), method.ArgumentTypes[i]));
		}
		for (int steps = random.Next(1, 12); steps > 0; steps--)
		{
			Step();
		}
		Term? result = method.ReturnType.Kind is ManagedTypeKind.Void ? null : Find(method.ReturnType);
		UseAllReads([result]);
		LiftedBlock block = new(0, 0, [], EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method), [.. recorder.Effects], BlockExit.Return(result));
		return new LiftedMethod(method, terms, [], [block]);
	}

	private void Step()
	{
		switch (random.Next(9))
		{
			case 0 or 1:
				ManagedField read = game.FindField("Unit", Pick("health", "alive", "level", "speed", "name", "target"));
				Keep(recorder.Load(GetAddress(read), read.Type), read.Type, reads);
				break;
			case 2:
				ManagedField readStatic = PickStaticField();
				Keep(recorder.Load(GetAddress(readStatic), readStatic.Type), readStatic.Type, reads);
				break;
			case 3 or 4:
				ManagedField stored = random.Next(4) == 0 ? PickStaticField() : game.FindField("Unit", Pick("health", "alive", "level", "speed", "name", "target"));
				Term value = Find(stored.Type);
				recorder.Store(0, GetAddress(stored), stored.Type, value);
				break;
			case 5 or 6:
				Call();
				break;
			case 7:
				Term unit = recorder.Allocate(0, game.Unit);
				recorder.Call(0, game.FindMethod("Unit", ".ctor"), [unit]);
				values.Add((unit, game.Unit));
				break;
			default:
				Compute();
				break;
		}
	}

	private void Call()
	{
		ManagedMethod callee = random.Next(4) == 0
			? game.FindMethod("Registry", "Register")
			: game.FindMethod("Unit", Pick("GetHealth", "SetHealth", "Attack", "Spawn", "Describe", "IsAlive", "Enlist", "GetCount"));
		ImmutableArray<Term> arguments = [.. callee.ArgumentTypes.Select(Find)];
		if (callee.HasThis)
		{
			arguments = arguments.SetItem(0, PickObject());
		}
		else if (callee.Owner.HasStaticConstructor)
		{
			recorder.InitializeClass(0, callee.Owner);
		}
		if (recorder.Call(0, callee, arguments) is { } result)
		{
			Keep(result, callee.ReturnType, null);
		}
	}

	/// <remarks>
	/// Real numbers are not computed from constants alone, because terms leave that open and a compiler does not.
	/// </remarks>
	private void Compute()
	{
		Term a = Find(game.Int32);
		Term b = Find(game.Int32);
		Term x = Find(game.Single);
		Term y = Find(game.Single);
		(Term result, ManagedType type) = random.Next(20) switch
		{
			0 => (terms.Add(a, b), game.Int32),
			1 => (terms.Subtract(a, b), game.Int32),
			2 => (terms.Multiply(a, b), game.Int32),
			3 => (terms.And(a, b), game.Int32),
			4 => (terms.Or(a, b), game.Int32),
			5 => (terms.Xor(a, b), game.Int32),
			6 => (terms.ShiftLeft(a, terms.And(b, terms.Constant(31, 32))), game.Int32),
			7 => (terms.ShiftRightSigned(a, terms.And(b, terms.Constant(31, 32))), game.Int32),
			8 => (terms.Divide(true, a, terms.Constant((UInt128)random.Next(2, 20), 32)), game.Int32),
			9 => (terms.Remainder(false, a, terms.Constant((UInt128)random.Next(2, 20), 32)), game.Int32),
			10 => (terms.Truncate(a, 8), game.Byte),
			11 => (terms.SignExtend(a, 64), game.Int64),
			12 => (terms.Multiply(Find(game.Int64), terms.ZeroExtend(b, 64)), game.Int64),
			13 => (terms.Truncate(terms.ShiftRight(Find(game.Int64), terms.Constant(32, 8)), 32), game.Int32),
			14 when !x.IsConstant || !y.IsConstant => (terms.FloatOperation(Pick(TermKind.FloatAdd, TermKind.FloatSubtract, TermKind.FloatMultiply, TermKind.FloatDivide), x, y), game.Single),
			15 when !a.IsConstant => (terms.ConvertIntegerToFloat(true, a, 32), game.Single),
			16 => (terms.ZeroExtend(Compare(a, b), 32), game.Int32),
			17 when !x.IsConstant || !y.IsConstant => (terms.ZeroExtend(terms.FloatCompare(Pick(TermKind.FloatEqual, TermKind.FloatGreater, TermKind.FloatGreaterOrEqual), x, y), 8), game.Boolean),
			18 => (terms.ZeroExtend(terms.IsZero(Find(game.Unit)), 8), game.Boolean),
			_ => (terms.ZeroExtend(Compare(a, b), 8), game.Boolean),
		};
		values.Add((result, type));
	}

	private Term Compare(Term a, Term b)
	{
		Term condition = random.Next(3) switch
		{
			0 => terms.Equal(a, b),
			1 => terms.Less(true, a, b),
			_ => terms.Less(false, a, b),
		};
		return random.Next(2) == 0 ? condition : terms.Not(condition);
	}

	/// <summary>
	/// A value of a type: one that the method already has, or a constant.
	/// </summary>
	private Term Find(ManagedType type)
	{
		(Term Term, ManagedType Type)[] candidates = [.. values.Where(v => v.Type == type)];
		if (candidates.Length > 0 && random.Next(4) > 0)
		{
			return Pick(candidates).Term;
		}
		if (type == game.Model.StringType)
		{
			return random.Next(4) == 0 ? terms.Null() : terms.StringLiteral(Pick(Texts));
		}
		return type.Kind switch
		{
			ManagedTypeKind.Reference => terms.Null(),
			ManagedTypeKind.Float => terms.Constant(BitConverter.SingleToUInt32Bits(Pick(Reals)), 32),
			_ => type.IsBoolean ? terms.Constant((UInt128)random.Next(2), 8) : terms.SignedConstant(Pick(Numbers), type.Width),
		};
	}

	/// <summary>
	/// An object whose members can be used, which it is checked for.
	/// </summary>
	private Term PickObject()
	{
		(Term Term, ManagedType Type)[] candidates = [.. values.Where(v => v.Type == game.Unit)];
		Term result = candidates.Length > 0 ? Pick(candidates).Term : recorder.Load(terms.FieldAddress(null, game.FindField("Registry", "current")), game.Unit);
		if (candidates.Length == 0)
		{
			recorder.InitializeClass(0, game.Registry);
			result = recorder.Load(terms.FieldAddress(null, game.FindField("Registry", "current")), game.Unit);
		}
		recorder.CheckNotNull(0, result);
		return result;
	}

	private Term GetAddress(ManagedField field)
	{
		if (!field.IsStatic)
		{
			return terms.FieldAddress(PickObject(), field);
		}
		if (field.Owner.HasStaticConstructor)
		{
			recorder.InitializeClass(0, field.Owner);
		}
		return terms.FieldAddress(null, field);
	}

	private ManagedField PickStaticField()
	{
		return random.Next(3) switch
		{
			0 => game.FindField("Unit", "count"),
			1 => game.FindField("Registry", "size"),
			_ => game.FindField("Registry", "current"),
		};
	}

	private void Keep(Term value, ManagedType type, List<(Term Term, ManagedType Type)>? list)
	{
		values.Add((value, type));
		list?.Add((value, type));
	}

	/// <summary>
	/// Stores everything that was read and not used, because nobody would write a read without a use.
	/// </summary>
	private void UseAllReads(IEnumerable<Term?> results)
	{
		HashSet<Term> used = [];
		foreach (Term term in recorder.Effects.Where(e => e.Kind is not EffectKind.NullCheck).SelectMany(e => e.Arguments).Concat(results).OfType<Term>())
		{
			MarkUsed(term, used);
		}
		foreach ((Term value, ManagedType type) in reads.Where(r => !used.Contains(r.Term)).ToArray())
		{
			ManagedField field = new[] { "health", "alive", "level", "speed", "name", "target" }.Select(n => game.FindField("Unit", n)).First(f => f.Type == type);
			recorder.Store(0, GetAddress(field), type, value);
		}
	}

	private static void MarkUsed(Term term, HashSet<Term> used)
	{
		if (used.Add(term))
		{
			foreach (Term argument in term.Kind is TermKind.Load ? term.Arguments.RemoveAt(0) : term.Arguments)
			{
				MarkUsed(argument, used);
			}
		}
	}

	private T Pick<T>(params T[] items)
	{
		return items[random.Next(items.Length)];
	}
}
