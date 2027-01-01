using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

internal class BodyComparerTests
{
	/// <summary>
	/// The changes that the checker rejects although they make no difference, each with its reason.
	/// </summary>
	private static readonly Dictionary<string, string> Equivalent = new(StringComparer.Ordinal)
	{
		["Narrow: exchange 3"] = "the conversion is never reached, and the return value is cut to 16 bits anyway",
		["Heal: exchange statements 0 and 3"] = "the stores go to different fields, and nothing looks at them in between",
		["Place: exchange statements 0 and 4"] = "the stores go to different fields, and nothing looks at them in between",
		["GreaterWithoutBranch: repeat 4"] = "the second jump is never reached",
		["TickIfAny: remove 4"] = "the next instruction is ret too",
		["Sum: 1 stloc.0 -> stloc.1"] = "all locals start with 0",
		["Sum: 3 stloc.1 -> stloc.0"] = "all locals start with 0",
		["Sum: repeat 15"] = "the second jump is never reached",
		["Fibonacci: 1 stloc.0 -> stloc.1"] = "all locals start with 0",
		["Fibonacci: repeat 19"] = "the second jump is never reached",
		["Drain: repeat 7"] = "the second jump is never reached",
		["Drain: 7 br.s 1 -> br.s 0"] = "the first instruction does nothing",
		["Serve: repeat 2"] = "the second jump is never reached",
		["Pairs: 1 stloc.0 -> stloc.1"] = "all locals start with 0",
		["Pairs: 3 stloc.1 -> stloc.0"] = "all locals start with 0",
		["Pairs: 11 bge.s 21 -> bge.un.s 21"] = "both counters are never negative",
		["Pairs: 11 bge.s 21 -> beq.s 21"] = "the inner counter never jumps over the outer one",
		["Pairs: 7 ldc.i4.0 -> ldc.i4.1"] = "the first round of the inner loop adds nothing",
		["Pairs: repeat 20"] = "the second jump is never reached",
		["Pairs: repeat 25"] = "the second jump is never reached",
		["Finish: exchange 4"] = "the argument stays the same during the call",
		["Finish: exchange 11"] = "the argument stays the same during the call",
		["Clamp: repeat 8"] = "the second jump is never reached",
		["Clamp: repeat 10"] = "the second jump is never reached",
		["Park: 1 brfalse.s 6 -> brfalse.s 5"] = "the local is empty before it is cleared",
		["Park: 1 brfalse.s 6 -> brfalse.s 8"] = "the local is empty before it is cleared",
		["Park: repeat 5"] = "the second jump is never reached",
	};

	private readonly SampleGame game = new();
	private readonly ProofSamples samples;

	public BodyComparerTests()
	{
		samples = new ProofSamples(game);
	}

	private MethodDefinition GetHealth => game.FindMethod("Unit", "GetHealth").Definition;

	private MethodDefinition Tick => game.FindMethod("Unit", "Tick").Definition;

	private FieldDefinition Health => game.FindField("Unit", "health").Definition;

	private FieldDefinition Speed => game.FindField("Unit", "speed").Definition;

	[Test]
	public async Task EverySampleIsIdenticalToItself()
	{
		using (Assert.Multiple())
		{
			foreach (ProofSample sample in samples.GetStraightLine().Concat(samples.GetBranching()).Concat(new FlowSamples(game, samples).GetAll()))
			{
				await Expect(BodyComparison.Identical, sample.Method, sample.Locals, [.. sample.Code], [.. sample.Code]);
			}
		}
	}

	[Test]
	public async Task NothingAndShortFormsMakeNoDifference()
	{
		ProofSample sample = samples.Greater();

		await Expect(BodyComparison.Identical, sample.Method, [],
			[new(CilOpCodes.Nop), new(CilOpCodes.Ldarg, (short)0), new(CilOpCodes.Ldarg_S, (byte)1), new(CilOpCodes.Bge, 6), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ret), new(CilOpCodes.Nop), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ret)],
			[.. sample.Code]);
	}

	/// <summary>
	/// The pairs are equal as numbers, or at least <see cref="object.Equals(object)"/> says so. IL2CPP makes the same machine code of
	/// all constants that are not a number, so those are not really different, but not identical either.
	/// </summary>
	[Test]
	[Arguments(0f, -0f, BodyComparison.Different)]
	[Arguments(1f, -1f, BodyComparison.Different)]
	[Arguments(0x7FC00000u, 0xFFC00000u, BodyComparison.Equivalent)]
	[Arguments(0xFFFFFFFFu, 0xFFC00000u, BodyComparison.Equivalent)]
	[Arguments(0.0, -0.0, BodyComparison.Different)]
	[Arguments(0x7FF8000000000000u, 0xFFF8000000000000u, BodyComparison.Equivalent)]
	[Arguments(0xFFFFFFFFFFFFFFFFu, 0xFFF8000000000000u, BodyComparison.Equivalent)]
	public async Task NumbersAreComparedByTheirBits(object a, object b, BodyComparison expected)
	{
		ManagedType type = Load(a)[0].OpCode == CilOpCodes.Ldc_R4 ? game.Single : game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Double);
		ManagedMethod method = samples.AddMethod("GetNumber", type);

		await Expect(BodyComparison.Identical, method, [], Load(a), Load(a));
		await Expect(expected, method, [], Load(a), Load(b));

		static CilInstruction[] Load(object number)
		{
			CilInstruction constant = number switch
			{
				float value => new(CilOpCodes.Ldc_R4, value),
				uint bits => new(CilOpCodes.Ldc_R4, BitConverter.UInt32BitsToSingle(bits)),
				ulong bits => new(CilOpCodes.Ldc_R8, BitConverter.UInt64BitsToDouble(bits)),
				_ => new(CilOpCodes.Ldc_R8, (double)number),
			};
			return [constant, new(CilOpCodes.Ret)];
		}
	}

	[Test]
	public async Task TheOrderOfASumIsEquivalent()
	{
		ManagedMethod method = samples.AddMethod("Add", game.Int32, game.Int32, game.Int32);

		await Expect(BodyComparison.Equivalent, method, [],
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Add), new(CilOpCodes.Ret)],
			[new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Add), new(CilOpCodes.Ret)]);
	}

	[Test]
	public async Task ABranchAndAnInvertedBranchAreEquivalent()
	{
		ProofSample sample = samples.Greater();

		await Expect(BodyComparison.Equivalent, sample.Method, [],
			[new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Bgt_S, 5), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ret), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ret)],
			[.. sample.Code]);
	}

	[Test]
	public async Task StoresToDifferentFieldsCanBeReordered()
	{
		ManagedMethod method = samples.AddMethod("StoreBoth", GetVoid(), game.Unit);
		CilInstruction[] health = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, Health)];
		CilInstruction[] speed = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_R4, 2f), new(CilOpCodes.Stfld, Speed)];
		CilInstruction end = new(CilOpCodes.Ret);

		await Expect(BodyComparison.Equivalent, method, [], [.. health, .. speed, end], [.. speed, .. health, end]);
	}

	[Test]
	public async Task StoresToObjectsThatCanBeTheSameCannotBeReordered()
	{
		ManagedMethod method = samples.AddMethod("StoreInBoth", GetVoid(), game.Unit, game.Unit);
		// Both objects are used first, so that the null checks do not matter.
		CilInstruction[] use = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, GetHealth), new(CilOpCodes.Pop), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Callvirt, GetHealth), new(CilOpCodes.Pop)];
		CilInstruction[] first = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, Health)];
		CilInstruction[] second = [new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_2), new(CilOpCodes.Stfld, Health)];
		CilInstruction end = new(CilOpCodes.Ret);

		await Expect(BodyComparison.Different, method, [], [.. use, .. first, .. second, end], [.. use, .. second, .. first, end]);
	}

	[Test]
	public async Task AStoreCannotMoveBehindACall()
	{
		ManagedMethod method = samples.AddMethod("StoreAndCall", GetVoid(), game.Unit);
		CilInstruction[] store = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_R4, 2f), new(CilOpCodes.Stfld, Speed)];
		CilInstruction[] call = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, game.FindMethod("Unit", "Tick").Definition)];
		CilInstruction end = new(CilOpCodes.Ret);

		await Expect(BodyComparison.Different, method, [], [.. store, .. call, end], [.. call, .. store, end]);
	}

	[Test]
	public async Task AMissingNullCheckIsADifference()
	{
		ManagedMethod method = samples.AddMethod("HealthOrZero", game.Int32, game.Unit);

		await Expect(BodyComparison.Different, method, [],
			[new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret)],
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Pop), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret)]);
	}

	[Test]
	public async Task ASmallMethodInsideItsCallerIsEquivalentAndNamed()
	{
		SetBody(GetHealth, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Ret));
		ManagedMethod method = samples.AddMethod("ReadHealth", game.Int32, game.Unit);

		(BodyComparison result, string? detail) = Compare(method, [],
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Ret)],
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, GetHealth), new(CilOpCodes.Ret)]);

		using (Assert.Multiple())
		{
			await Assert.That(result).IsEqualTo(BodyComparison.Equivalent);
			await Assert.That(detail).IsEqualTo("expanded: Unit::GetHealth()");
		}
	}

	/// <summary>
	/// The original puts the structure together in a variable and copies it, the native compiler writes the fields where they belong.
	/// </summary>
	[Test]
	public async Task AStructureCanBeBuiltInPlace()
	{
		FieldDefinition x = game.FindField("Point", "X").Definition;
		FieldDefinition y = game.FindField("Point", "Y").Definition;
		FieldDefinition position = game.FindField("Unit", "position").Definition;
		ManagedMethod method = samples.AddMethod("Reset", GetVoid(), game.Unit);
		CilInstruction[] inPlace =
		[
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldflda, position), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Stfld, x),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldflda, position), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stfld, y), new(CilOpCodes.Ret),
		];
		CilInstruction[] fill = [new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Initobj, game.Point.Definition), new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Stfld, x)];
		CilInstruction[] copy = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Stfld, position), new(CilOpCodes.Ret)];
		CilInstruction[] fillAgain = [new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stfld, y)];

		using (Assert.Multiple())
		{
			await Expect(BodyComparison.Equivalent, method, [game.Point], inPlace, [.. fill, .. copy]);
			await Expect(BodyComparison.Undecided, method, [game.Point], inPlace, [.. fill, .. fillAgain, .. copy]);
		}
	}

	/// <summary>
	/// The constructor of a structure only sees the structure, so a store can be on either side of it.
	/// </summary>
	[Test]
	public async Task AStoreCanBeOnTheOtherSideOfAConstructor()
	{
		FieldDefinition position = game.FindField("Unit", "position").Definition;
		TypeDefinition point = game.Point.Definition!;
		MethodDefinition constructor = new(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateInstance(game.Scripts.CorLibTypeFactory.Void, [game.Scripts.CorLibTypeFactory.Int32]));
		point.Methods.Add(constructor);
		SetBody(constructor, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, game.FindField("Point", "X").Definition), new(CilOpCodes.Ret));
		ManagedMethod method = samples.AddMethod("Place", GetVoid(), game.Unit);
		CilInstruction[] use = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, GetHealth), new(CilOpCodes.Pop)];
		CilInstruction[] health = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, Health)];

		await Expect(BodyComparison.Equivalent, method, [], [.. use, .. health, .. Create(3)], [.. use, .. Create(3)[..^1], .. health, new(CilOpCodes.Ret)]);

		CilInstruction[] Create(int number)
		{
			return [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4, number), new(CilOpCodes.Newobj, constructor), new(CilOpCodes.Stfld, position), new(CilOpCodes.Ret)];
		}
	}

	/// <summary>
	/// What a method reads through a reference to the variable must be the same.
	/// </summary>
	[Test]
	public async Task AVariableThatAnotherMethodSeesCounts()
	{
		ManagedMethod addTo = game.FindMethod("Unit", "AddTo");
		ManagedMethod method = samples.AddMethod("AddToFive", GetVoid(), game.Unit);
		CilInstruction[] call = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Callvirt, addTo.Definition), new(CilOpCodes.Ret)];
		CilInstruction[] five = [new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stloc_0)];

		(BodyComparison result, _) = Compare(method, [game.Int32], call, [.. five, .. call]);

		await Assert.That(result is BodyComparison.Identical or BodyComparison.Equivalent or BodyComparison.EquivalentOnSomePaths).IsFalse();
	}

	/// <summary>
	/// It does not matter when a variable got its value, as long as it has the same one when another method looks at it.
	/// </summary>
	[Test]
	public async Task AVariableOnlyCountsWhenAnotherMethodSeesIt()
	{
		ManagedMethod addTo = game.FindMethod("Unit", "AddTo");
		MethodDefinition tick = game.FindMethod("Unit", "Tick").Definition;
		ManagedMethod method = samples.AddMethod("TickAndAdd", GetVoid(), game.Unit);
		CilInstruction[] five = [new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stloc_0)];
		CilInstruction[] callTick = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, tick)];
		CilInstruction[] add = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Callvirt, addTo.Definition)];
		CilInstruction end = new(CilOpCodes.Ret);

		using (Assert.Multiple())
		{
			await Expect(BodyComparison.Equivalent, method, [game.Int32], [.. callTick, .. five, .. add, end], [.. five, .. callTick, .. add, end]);
			await Expect(BodyComparison.Undecided, method, [game.Int32], [.. callTick, .. add, .. five, end], [.. five, .. callTick, .. add, end]);
			await Expect(BodyComparison.Undecided, method, [game.Int32], [.. five, .. add, .. five, .. add, end], [.. five, .. add, .. add, end]);
		}
	}

	[Test]
	public async Task ValuesInBoxesAreCompared()
	{
		ManagedMethod method = samples.AddMethod("Unbox", game.Int32, game.Model.ObjectType);
		ITypeDefOrRef int32 = game.Int32.Signature.ToTypeDefOrRef();
		CilInstruction[] unbox = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Unbox_Any, int32)];

		using (Assert.Multiple())
		{
			await Expect(BodyComparison.Equivalent, method, [], [.. unbox, new(CilOpCodes.Ret)], [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Unbox, int32), new(CilOpCodes.Ldind_I4), new(CilOpCodes.Ret)]);
			await Expect(BodyComparison.Different, method, [], [.. unbox, new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Ret)], [.. unbox, new(CilOpCodes.Ret)]);
		}
	}

	/// <summary>
	/// C# compilers call a method that an enum inherits on the location of the value, and the recovered body puts the value in a box.
	/// </summary>
	[Test]
	public async Task AnInheritedMethodIsTheSameOnABox()
	{
		ManagedType mode = game.FindType("Mode");
		(ManagedMethod ofObject, ManagedMethod ofEnum) = game.AddTextMethods();
		SetBody(ofEnum.Definition, new(CilOpCodes.Ldnull), new(CilOpCodes.Ret));
		FieldDefinition first = new("first", FieldAttributes.Public, new FieldSignature(mode.Signature));
		FieldDefinition second = new("second", FieldAttributes.Public, new FieldSignature(mode.Signature));
		game.Unit.Definition!.Fields.Add(first);
		game.Unit.Definition.Fields.Add(second);
		ManagedMethod method = samples.AddMethod("Name", game.Model.StringType, game.Unit);
		CilInstruction[] original = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldflda, first), new(CilOpCodes.Constrained, mode.Definition), new(CilOpCodes.Callvirt, ofObject.Definition), new(CilOpCodes.Ret)];

		using (Assert.Multiple())
		{
			await Expect(BodyComparison.Equivalent, method, [], Box(first), original);
			await Expect(BodyComparison.Different, method, [], Box(second), original);
		}

		CilInstruction[] Box(FieldDefinition field)
		{
			return [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, field), new(CilOpCodes.Box, mode.Definition), new(CilOpCodes.Callvirt, ofObject.Definition), new(CilOpCodes.Ret)];
		}
	}

	[Test]
	public async Task TheOldValueOfAnOutArgumentDoesNotCount()
	{
		ManagedMethod addTo = game.FindMethod("Unit", "AddTo");
		ManagedMethod method = samples.AddMethod("AddAndGet", game.Int32, game.Unit);
		CilInstruction[] call = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Callvirt, addTo.Definition), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret)];
		CilInstruction[] five = [new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stloc_0)];

		await Expect(BodyComparison.Undecided, method, [game.Int32], call, [.. five, .. call]);
		addTo.Definition.ParameterDefinitions.Add(new ParameterDefinition(1, "total", ParameterAttributes.Out));
		await Expect(BodyComparison.Equivalent, method, [game.Int32], call, [.. five, .. call]);
	}

	/// <summary>
	/// <c>this</c> of a structure is not the variable in which a method builds another one, whatever happens in between.
	/// </summary>
	[Test]
	public async Task AStructureIsBuiltFromAnother()
	{
		FieldDefinition x = game.FindField("Point", "X").Definition;
		FieldDefinition y = game.FindField("Point", "Y").Definition;
		MethodDefinition smaller = game.FindMethod("Battle", "Smaller").Definition;
		MethodDefinition constructor = new(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateInstance(GetVoid().Signature, [game.Int32.Signature, game.Int32.Signature]));
		game.Point.Definition!.Methods.Add(constructor);
		SetBody(constructor, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, x), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_2), new(CilOpCodes.Stfld, y), new(CilOpCodes.Ret));
		ManagedMethod method = samples.AddMethod("Limit", game.Point, game.Model.GetByReferenceType(game.Point));
		CilInstruction[] newX = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, x), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Call, smaller)];
		CilInstruction[] oldY = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, y)];

		await Expect(BodyComparison.Equivalent, method, [game.Point],
			[
				new(CilOpCodes.Ldloca_S, (byte)0), new(CilOpCodes.Initobj, game.Point.Definition), new(CilOpCodes.Ldloca_S, (byte)0), .. newX, new(CilOpCodes.Stfld, x),
				new(CilOpCodes.Ldloca_S, (byte)0), .. oldY, new(CilOpCodes.Stfld, y), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[.. newX, .. oldY, new(CilOpCodes.Newobj, constructor), new(CilOpCodes.Ret)]);
	}

	/// <summary>
	/// The numbers of two variables say nothing, but which of them a method gets does.
	/// </summary>
	[Test]
	public async Task VariablesCanHaveOtherNumbers()
	{
		ManagedMethod addTo = game.FindMethod("Unit", "AddTo");
		ManagedMethod method = samples.AddMethod("AddTwice", GetVoid(), game.Unit);
		CilInstruction[] Set(byte local, int value) => [new(CilOpCodes.Ldc_I4, value), new(CilOpCodes.Stloc_S, local)];
		CilInstruction[] Add(byte local) => [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldloca_S, local), new(CilOpCodes.Callvirt, addTo.Definition)];
		CilInstruction end = new(CilOpCodes.Ret);

		using (Assert.Multiple())
		{
			await Expect(BodyComparison.Equivalent, method, [game.Int32, game.Int32], [.. Set(1, 5), .. Set(0, 6), .. Add(1), .. Add(0), end], [.. Set(0, 5), .. Set(1, 6), .. Add(0), .. Add(1), end]);
			await Expect(BodyComparison.Undecided, method, [game.Int32, game.Int32], [.. Set(0, 5), .. Set(1, 6), .. Add(1), .. Add(0), end], [.. Set(0, 5), .. Set(1, 6), .. Add(0), .. Add(1), end]);
			await Expect(BodyComparison.Undecided, method, [game.Int32, game.Int32], [.. Set(0, 5), .. Set(1, 5), .. Add(0), .. Add(0), end], [.. Set(0, 5), .. Set(1, 5), .. Add(0), .. Add(1), end]);
		}
	}

	[Test]
	public async Task OneOfTwoCallsCanBeInsideTheCaller()
	{
		SetBody(GetHealth, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Ret));
		ManagedMethod method = samples.AddMethod("ReadHealthTwice", game.Int32, game.Unit);
		CilInstruction[] call = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, GetHealth)];

		await Expect(BodyComparison.Equivalent, method, [],
			[.. call, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Sub), new(CilOpCodes.Ret)],
			[.. call, .. call, new(CilOpCodes.Sub), new(CilOpCodes.Ret)]);
	}

	[Test]
	public async Task AnotherMethodWithTheSameCodeIsADifference()
	{
		// The linker can put both at one address, and only the name in the original tells which one was meant.
		ManagedMethod other = samples.AddMethod("GetHealthOf", game.Int32, game.Unit);
		SetBody(GetHealth, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Ret));
		SetBody(other.Definition, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Ret));
		ManagedMethod method = samples.AddMethod("ReadHealth", game.Int32, game.Unit);

		(BodyComparison result, string? detail) = Compare(method, [],
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, other.Definition), new(CilOpCodes.Ret)],
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, GetHealth), new(CilOpCodes.Ret)]);

		using (Assert.Multiple())
		{
			await Assert.That(result).IsEqualTo(BodyComparison.Different);
			await Assert.That(detail).StartsWith("the original does not call Arena::GetHealthOf(Unit)");
			await Assert.That(BodyComparer.IsSameWithOtherNames(result, detail)).IsTrue();
		}
	}

	/// <summary>
	/// Only the code of the methods can show that another name makes no difference.
	/// </summary>
	[Test]
	public async Task AnotherMethodWithOtherCodeIsNotTheSame()
	{
		ManagedMethod other = samples.AddMethod("GetHealthOf", game.Int32, game.Unit);
		ManagedMethod method = samples.AddMethod("ReadHealth", game.Int32, game.Unit);
		SetBody(GetHealth, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Ret));

		using (Assert.Multiple())
		{
			await Assert.That(IsSame(new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Ret))).IsTrue();
			await Assert.That(IsSame(new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Ret))).IsFalse().Because("the result is another number");
			await Assert.That(IsSame(new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stfld, Health), new(CilOpCodes.Ret))).IsFalse().Because("it also changes the unit");
			await Assert.That(IsSame(new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Conv_U1), new(CilOpCodes.Ret))).IsFalse().Because("large numbers lose something");
		}

		bool IsSame(params CilInstruction[] code)
		{
			SetBody(other.Definition, code);
			(BodyComparison result, string? detail) = Compare(method, [],
				[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, other.Definition), new(CilOpCodes.Ret)],
				[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, GetHealth), new(CilOpCodes.Ret)]);
			return BodyComparer.IsSameWithOtherNames(result, detail);
		}
	}

	/// <summary>
	/// <c>static void Close(Unit unit) { try { unit.health = 1; } finally { } }</c>, whose code is in the caller. Nobody can compare that, because
	/// only code without handlers can take the place of a call. It is a difference if the call is something else.
	/// </summary>
	[Test]
	public async Task ACallOfCodeWithAHandlerIsNoDifferenceByItself()
	{
		ManagedMethod close = samples.AddMethod("Close", GetVoid(), game.Unit);
		CilMethodBody body = ProofSample.CreateBody(
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, Health), new(CilOpCodes.Leave_S, 5), new(CilOpCodes.Endfinally), new(CilOpCodes.Ret),
			], []);
		body.Instructions.CalculateOffsets();
		CilExceptionHandler handler = new();
		handler.HandlerType = CilExceptionHandlerType.Finally;
		handler.TryStart = body.Instructions[0].CreateLabel();
		handler.TryEnd = body.Instructions[4].CreateLabel();
		handler.HandlerStart = body.Instructions[4].CreateLabel();
		handler.HandlerEnd = body.Instructions[5].CreateLabel();
		body.ExceptionHandlers.Add(handler);
		close.Definition.CilMethodBody = body;
		ManagedMethod method = samples.AddMethod("Finish", GetVoid(), game.Unit);
		CilInstruction[] store = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stfld, Health), new(CilOpCodes.Ret)];

		using (Assert.Multiple())
		{
			await Expect(BodyComparison.Undecided, method, [], store, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, close.Definition), new(CilOpCodes.Ret)]);
			await Expect(BodyComparison.Different, method, [], store, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, GetHealth), new(CilOpCodes.Pop), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, close.Definition), new(CilOpCodes.Ret)]);
			await Expect(BodyComparison.Different, method, [], [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, close.Definition), new(CilOpCodes.Ret)], store);
		}
	}

	/// <summary>
	/// <c>if (target is Unit unit) { try { unit.Tick(); } catch { throw; } }</c>. The second body casts the object once more, which can never
	/// fail. So both pass on the same exception, although one of them has more places where one could come from.
	/// </summary>
	[Test]
	public async Task AnExceptionIsTheSameWhateverElseCouldHaveThrown()
	{
		ManagedMethod method = samples.AddMethod("Rescue", GetVoid(), game.Model.ObjectType);
		ITypeDefOrRef unit = game.Unit.Definition!;
		CilMethodBody original = CreateBody([game.Unit], [(5, 8, 8, 10)],
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Isinst, unit), new(CilOpCodes.Stloc_0), new(CilOpCodes.Ldloc_0), new(CilOpCodes.Brfalse, 10),
			new(CilOpCodes.Ldloc_0), new(CilOpCodes.Callvirt, Tick), new(CilOpCodes.Leave, 10),
			new(CilOpCodes.Pop), new(CilOpCodes.Rethrow),
			new(CilOpCodes.Ret));
		CilMethodBody more = CreateBody([game.Unit], [(4, 8, 8, 10)],
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Isinst, unit), new(CilOpCodes.Brfalse, 10), new(CilOpCodes.Nop),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Castclass, unit), new(CilOpCodes.Callvirt, Tick), new(CilOpCodes.Leave, 10),
			new(CilOpCodes.Pop), new(CilOpCodes.Rethrow),
			new(CilOpCodes.Ret));
		CilMethodBody quiet = CreateBody([game.Unit], [(4, 8, 8, 10)],
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Isinst, unit), new(CilOpCodes.Brfalse, 10), new(CilOpCodes.Nop),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Castclass, unit), new(CilOpCodes.Callvirt, Tick), new(CilOpCodes.Leave, 10),
			new(CilOpCodes.Pop), new(CilOpCodes.Leave, 10),
			new(CilOpCodes.Ret));

		using (Assert.Multiple())
		{
			await Assert.That(Compare(method, more, original).Result).IsNotEqualTo(BodyComparison.Different);
			await Assert.That(Compare(method, quiet, original).Result).IsEqualTo(BodyComparison.Different).Because("it keeps the exception for itself");
		}
	}

	/// <summary>
	/// Two calls can throw, and the source throws the second exception. A body that throws the first one if there are both is wrong.
	/// </summary>
	[Test]
	public async Task EveryExceptionIsAnotherObject()
	{
		ManagedMethod method = samples.AddMethod("Twice", GetVoid(), game.Unit);
		CilInstruction[] start =
		[
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick), new(CilOpCodes.Leave, 5), new(CilOpCodes.Stloc_0), new(CilOpCodes.Leave, 5),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick), new(CilOpCodes.Leave, 15), new(CilOpCodes.Stloc_1), new(CilOpCodes.Ldloc_0),
		];

		using (Assert.Multiple())
		{
			await Assert.That(Compare(method, Create(1), Create(1)).Result).IsNotEqualTo(BodyComparison.Different);
			await Assert.That(Compare(method, Create(0), Create(1)).Result).IsEqualTo(BodyComparison.Different);
		}

		CilMethodBody Create(int whenBoth)
		{
			return CreateBody([game.Model.ObjectType, game.Model.ObjectType], [(0, 3, 3, 5), (5, 8, 8, 15)],
			[
				.. start.Select(i => new CilInstruction(i.OpCode, i.Operand)), new(CilOpCodes.Brtrue, 13),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Throw),
				new(whenBoth == 1 ? CilOpCodes.Ldloc_1 : CilOpCodes.Ldloc_0), new(CilOpCodes.Throw),
				new(CilOpCodes.Ret),
			]);
		}
	}

	[Test]
	public async Task AnotherOverloadIsADifference()
	{
		ManagedMethod first = samples.AddMethod("Log", GetVoid(), game.Int32);
		ManagedMethod second = samples.AddMethod("Log", GetVoid(), game.Int64);
		ManagedMethod method = samples.AddMethod("Report", GetVoid(), game.Int32);

		await Expect(BodyComparison.Different, method, [],
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Conv_I8), new(CilOpCodes.Call, second.Definition), new(CilOpCodes.Ret)],
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, first.Definition), new(CilOpCodes.Ret)]);
	}

	[Test]
	public async Task AMissingRuleIsUndecided()
	{
		ManagedMethod method = samples.AddMethod("Third", game.Int32, game.Int32);

		// How compilers divide by three: multiply with 2^32 / 3 rounded up, take the upper half and add the sign.
		(BodyComparison result, string? detail) = Compare(method, [],
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Conv_I8), new(CilOpCodes.Ldc_I8, 0x55555556L), new(CilOpCodes.Mul), new(CilOpCodes.Ldc_I4_S, (sbyte)32), new(CilOpCodes.Shr), new(CilOpCodes.Conv_I4),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_S, (sbyte)31), new(CilOpCodes.Shr_Un), new(CilOpCodes.Add), new(CilOpCodes.Ret),
			],
			[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Div), new(CilOpCodes.Ret)]);

		using (Assert.Multiple())
		{
			await Assert.That(result).IsEqualTo(BodyComparison.Undecided);
			await Assert.That(detail).IsNotNull();
		}
	}

	[Test]
	public async Task ALoopIsComparedForSomeRounds()
	{
		ProofSample sum = samples.Sum();
		CilInstruction[] reordered = [.. sum.Code.SetItem(7, sum.Code[8]).SetItem(8, sum.Code[7])];
		CilInstruction[] wrong = [.. sum.Code.SetItem(12, new(CilOpCodes.Ldc_I4_2))];

		using (Assert.Multiple())
		{
			await Expect(BodyComparison.EquivalentOnSomePaths, sum.Method, sum.Locals, reordered, [.. sum.Code]);
			await Expect(BodyComparison.Different, sum.Method, sum.Locals, wrong, [.. sum.Code]);
		}
	}

	/// <summary>
	/// Compilers test a loop at its end and ask once before it whether there is a first round.
	/// </summary>
	[Test]
	public async Task ALoopCanBeTestedAtItsEnd()
	{
		ProofSample sum = samples.Sum();
		ImmutableArray<CilInstruction> code = sum.Code;
		// int s = 0; int i = 0; if (n > 0) { do { s += i; i++; } while (i < n); } return s;
		CilInstruction[] rotated =
		[
			.. code[..4], new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ble_S, 18),
			.. code[7..15], new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Blt_S, 7), .. code[16..],
		];

		using (Assert.Multiple())
		{
			await Expect(BodyComparison.EquivalentOnSomePaths, sum.Method, sum.Locals, rotated, [.. code]);
			await Expect(BodyComparison.Different, sum.Method, sum.Locals, [.. rotated[..17], new(CilOpCodes.Ble_S, 7), .. rotated[18..]], [.. code]);
		}
	}

	[Test]
	public async Task AnEndlessLoopIsComparedByWhatItDoes()
	{
		ProofSample serve = new FlowSamples(game, samples).Serve();
		MethodDefinition setHealth = game.FindMethod("Unit", "SetHealth").Definition;
		CilInstruction[] twice = [.. serve.Code[..2], .. serve.Code[..2], new(CilOpCodes.Br_S, 0)];
		CilInstruction[] other = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Callvirt, setHealth), new(CilOpCodes.Br_S, 0)];
		CilInstruction[] once = [.. serve.Code[..2], new(CilOpCodes.Ret)];

		using (Assert.Multiple())
		{
			await Expect(BodyComparison.EquivalentOnSomePaths, serve.Method, [], twice, [.. serve.Code]);
			await Expect(BodyComparison.Different, serve.Method, [], other, [.. serve.Code]);
			await Expect(BodyComparison.Different, serve.Method, [], once, [.. serve.Code]);
		}
	}

	/// <summary>
	/// Twelve branches in a row have 4,096 paths.
	/// </summary>
	[Test]
	public async Task SomeOfManyPathsAreCompared()
	{
		ManagedMethod method = samples.AddMethod("CountBits", game.Int32, game.Int32);

		using (Assert.Multiple())
		{
			await Expect(BodyComparison.EquivalentOnSomePaths, method, [game.Int32], CountBits(12, false), CountBits(12, true));
			CilInstruction[] wrong = CountBits(12, false);
			wrong[^5] = new CilInstruction(CilOpCodes.Ldc_I4_2);
			await Expect(BodyComparison.Different, method, [game.Int32], wrong, CountBits(12, true));
		}

		// int n = 0; if ((x & 1) != 0) { n++; } if ((x & 2) != 0) { n++; } ... return n;
		static CilInstruction[] CountBits(int count, bool isExchanged)
		{
			List<CilInstruction> code = [new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_0)];
			for (int i = 0; i < count; i++)
			{
				CilInstruction[] operands = [new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_1)];
				code.AddRange([new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4, 1 << i), new(CilOpCodes.And), new(CilOpCodes.Brfalse, code.Count + 8)]);
				code.AddRange([operands[isExchanged ? 1 : 0], operands[isExchanged ? 0 : 1], new(CilOpCodes.Add), new(CilOpCodes.Stloc_0)]);
			}
			return [.. code, new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret)];
		}
	}

	[Test]
	public async Task AnInstructionWithoutAMeaningIsUndecided()
	{
		ManagedMethod method = samples.AddMethod("Size", game.Int32, game.Int32);

		await Expect(BodyComparison.Undecided, method, [],
			[new(CilOpCodes.Ldc_I4_8), new(CilOpCodes.Ret)],
			[new(CilOpCodes.Sizeof, game.Point.Definition), new(CilOpCodes.Ret)]);
	}

	[Test]
	public async Task MembersOfAnotherBuildAreFoundByTheirSignature()
	{
		SampleGame other = new();
		MemberMap map = new(other.Model);
		ManagedType boxOfUnits = game.Model.GetManagedType(game.FindType("Box`1").Definition!.MakeGenericInstanceType(false, [game.Unit.Signature]));
		ManagedType otherBoxOfUnits = other.Model.GetManagedType(other.FindType("Box`1").Definition!.MakeGenericInstanceType(false, [other.Unit.Signature]));
		TypeDefinition changed = other.Unit.Definition!;
		changed.Fields.Single(f => f.Name == "speed").Signature = new FieldSignature(other.Scripts.CorLibTypeFactory.Double);
		changed.Methods.Single(m => m.Name == "SetHealth").Signature!.ParameterTypes[0] = other.Scripts.CorLibTypeFactory.UInt32;

		using (Assert.Multiple())
		{
			await Assert.That(map.Find(game.Unit)).IsSameReferenceAs(other.Unit);
			await Assert.That(map.Find(game.Model.GetArrayType(game.Int32))).IsSameReferenceAs(other.Model.GetArrayType(other.Int32));
			await Assert.That(map.Find(game.Model.GetByReferenceType(game.Unit))).IsSameReferenceAs(other.Model.GetByReferenceType(other.Unit));
			await Assert.That(map.Find(game.Model.GetManagedType(game.Unit.Signature.MakeArrayType(2)))).IsSameReferenceAs(other.Model.GetManagedType(other.Unit.Signature.MakeArrayType(2)));
			await Assert.That(map.Find(boxOfUnits)).IsSameReferenceAs(otherBoxOfUnits);
			await Assert.That(map.Find(game.FindField("Unit", "health"))).IsSameReferenceAs(other.FindField("Unit", "health"));
			await Assert.That(map.Find(game.FindField("Unit", "speed"))).IsNull().Because("it has another type there");
			await Assert.That(map.Find(game.FindMethod("Unit", "Attack"))).IsSameReferenceAs(other.FindMethod("Unit", "Attack"));
			await Assert.That(map.Find(game.FindMethod("Unit", "SetHealth"))).IsNull().Because("it has another parameter there");
			await Assert.That(map.Find(game.FindMethod("Box`1", "Convert"))).IsSameReferenceAs(other.FindMethod("Box`1", "Convert"));
			await Assert.That(map.Find(samples.Subtract().Method)).IsNull().Because("the other game does not have the type");
		}
	}

	[Test]
	public async Task BodiesOfTwoBuildsAreCompared()
	{
		SampleGame other = new();
		BodyComparer comparer = new(game.Model, other.Model);
		CilMethodBody recovered = ProofSample.CreateBody([new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Health), new(CilOpCodes.Ret)], []);
		CilMethodBody same = ProofSample.CreateBody([new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, other.FindField("Unit", "health").Definition), new(CilOpCodes.Ret)], []);
		CilMethodBody different = ProofSample.CreateBody([new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, other.FindMethod("Unit", "GetHealth").Definition), new(CilOpCodes.Ret)], []);

		using (Assert.Multiple())
		{
			await Assert.That(comparer.Compare(game.FindMethod("Unit", "GetHealth"), recovered, same, out _)).IsEqualTo(BodyComparison.Identical);
			await Assert.That(comparer.Compare(game.FindMethod("Unit", "GetHealth"), recovered, different, out _)).IsEqualTo(BodyComparison.Different);
		}
	}

	[Test]
	public async Task NoSampleWithAMistakeCountsAsCorrect()
	{
		List<string> accepted = [];
		SortedDictionary<BodyComparison, int> results = [];
		BodyComparer comparer = new(game.Model, game.Model);
		foreach (ProofSample sample in samples.GetStraightLine().Concat(samples.GetBranching()).Concat(new FlowSamples(game, samples).GetAll()).ToList())
		{
			CilMethodBody original = ProofSample.CreateBody(sample.Code, sample.Locals);
			foreach ((string description, ProofSample mutant) in IlMutations.GetAll(game, sample))
			{
				if (sample.Code.Where((instruction, i) => instruction.OpCode == CilOpCodes.Ret && description == $"repeat {i}").Any())
				{
					// Nothing runs after a return.
					continue;
				}
				BodyComparison result = comparer.Compare(sample.Method, ProofSample.CreateBody(mutant.Code, mutant.Locals), original, out _);
				results[result] = results.GetValueOrDefault(result) + 1;
				if (result is BodyComparison.Identical or BodyComparison.Equivalent or BodyComparison.EquivalentOnSomePaths)
				{
					accepted.Add($"{sample.Method.Name}: {description}");
				}
			}
		}

		Console.WriteLine(string.Join(", ", results.Select(r => $"{r.Key} {r.Value}")));
		Console.WriteLine(string.Join("; ", accepted));
		using (Assert.Multiple())
		{
			await Assert.That(accepted.Except([.. BodyMutationTests.Harmless.Keys, .. Equivalent.Keys])).IsEmpty();
			await Assert.That(Equivalent.Keys.Except(accepted)).IsEmpty();
			await Assert.That(results[BodyComparison.Different]).IsGreaterThan(200);
		}
	}

	private ManagedType GetVoid()
	{
		return game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Void);
	}

	private static void SetBody(MethodDefinition method, params CilInstruction[] code)
	{
		method.CilMethodBody = ProofSample.CreateBody(code, []);
	}

	private async Task Expect(BodyComparison expected, ManagedMethod method, IEnumerable<ManagedType> locals, CilInstruction[] recovered, CilInstruction[] original)
	{
		(BodyComparison result, string? detail) = Compare(method, locals, recovered, original);
		await Assert.That(result).IsEqualTo(expected).Because($"{method}: {detail}");
	}

	private (BodyComparison Result, string? Detail) Compare(ManagedMethod method, CilMethodBody recovered, CilMethodBody original)
	{
		BodyComparison result = new BodyComparer(game.Model, game.Model).Compare(method, recovered, original, out string? detail);
		return (result, detail);
	}

	/// <param name="locals">The types of the locals.</param>
	/// <param name="handlers">The blocks that catch every exception, as the numbers of their first instructions and of those behind them.</param>
	/// <param name="code">The instructions. Jumps have the number of an instruction.</param>
	private CilMethodBody CreateBody(IEnumerable<ManagedType> locals, (int Start, int End, int HandlerStart, int HandlerEnd)[] handlers, params CilInstruction[] code)
	{
		CilMethodBody body = ProofSample.CreateBody(code, locals);
		body.Instructions.CalculateOffsets();
		foreach ((int start, int end, int handlerStart, int handlerEnd) in handlers)
		{
			CilExceptionHandler handler = new();
			handler.HandlerType = CilExceptionHandlerType.Exception;
			handler.ExceptionType = game.Model.ObjectType.Signature.ToTypeDefOrRef();
			handler.TryStart = body.Instructions[start].CreateLabel();
			handler.TryEnd = body.Instructions[end].CreateLabel();
			handler.HandlerStart = body.Instructions[handlerStart].CreateLabel();
			handler.HandlerEnd = body.Instructions[handlerEnd].CreateLabel();
			body.ExceptionHandlers.Add(handler);
		}
		return body;
	}

	private (BodyComparison Result, string? Detail) Compare(ManagedMethod method, IEnumerable<ManagedType> locals, CilInstruction[] recovered, CilInstruction[] original)
	{
		BodyComparer comparer = new(game.Model, game.Model);
		BodyComparison result = comparer.Compare(method, ProofSample.CreateBody(recovered, locals), ProofSample.CreateBody(original, locals), out string? detail);
		return (result, detail);
	}
}
