using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

/// <summary>
/// One body stands for all instances of a generic method, so it has to be right for each of them.
/// </summary>
internal class GenericInstanceTests
{
	private readonly SampleGame game = new();
	private readonly ManagedMethod get;
	private readonly ManagedMethod shared;
	private readonly ManagedMethod numbers;
	private readonly ManagedMethod unknown;

	public GenericInstanceTests()
	{
		get = game.FindMethod("Box`1", "Get");
		TypeDefinition box = get.Definition.DeclaringType!;
		shared = GetInstance(game.Model.GetSharedReference(box.GenericParameters[0]));
		numbers = GetInstance(game.Int32);
		unknown = GetInstance(game.Model.GetUnknownType(box.GenericParameters[0]));

		ManagedMethod GetInstance(ManagedType argument)
		{
			return game.Model.GetManagedMethod(game.Model.GetInstance(box, [argument]), get.Definition, []);
		}
	}

	[Test]
	public async Task EveryInstanceIsCompared()
	{
		Parts parts = new(new GenericInstances(shared, [numbers], unknown, false));

		RecoveryOutcome outcome = Recover(parts);

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsTrue();
			await Assert.That(parts.Generated.SequenceEqual([shared])).IsTrue();
			await Assert.That(parts.Checked.SequenceEqual([shared, numbers, unknown])).IsTrue();
		}
	}

	[Test]
	public async Task OneInstanceThatDoesSomethingElseIsEnough()
	{
		foreach (ManagedMethod instance in (ManagedMethod[])[shared, numbers, unknown])
		{
			Parts parts = new(new GenericInstances(shared, [numbers], unknown, false));
			parts.Refused = instance;

			await Assert.That(Recover(parts).Reason).IsEqualTo(StubReason.ProofFailed).Because(instance.ToString());
		}
	}

	/// <summary>
	/// A class that all of a game uses has code for dozens of structures and numbers.
	/// </summary>
	[Test]
	public async Task AllOfFiftyInstancesAreCompared()
	{
		TypeDefinition box = get.Definition.DeclaringType!;
		ImmutableArray<ManagedMethod> many = [.. Enumerable.Range(0, 50)
			.Select(i => game.Model.GetManagedType(game.Scripts.AddStructure($"Value{i}", game.Int32.Signature)))
			.Select(t => game.Model.GetManagedMethod(game.Model.GetInstance(box, [t]), get.Definition, []))];
		Parts parts = new(new GenericInstances(shared, many, null, false));
		RecoveryOutcome outcome = Recover(parts);
		Parts others = new(new GenericInstances(shared, many, null, false));
		others.Refused = many[^1];
		Parts tooMany = new(new GenericInstances(shared, [.. Enumerable.Repeat(many, 2).SelectMany(m => m)], null, false));

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsTrue();
			await Assert.That(parts.Checked.SequenceEqual([shared, .. many])).IsTrue();
			await Assert.That(Recover(others).Reason).IsEqualTo(StubReason.ProofFailed).Because("the last one does something else");
			await Assert.That(Recover(tooMany).Reason).IsEqualTo(StubReason.GenericCode).Because("the work has a limit");
		}
	}

	/// <summary>
	/// The code for reference types can have other methods inside that the code for all types calls, which is closer to the source.
	/// </summary>
	[Test]
	public async Task TheCodeForAllTypesIsTheSecondChoice()
	{
		Parts parts = new(new GenericInstances(shared, [numbers], unknown, false));
		parts.RefusedPair = (shared, unknown);
		RecoveryOutcome outcome = Recover(parts);
		Parts others = new(new GenericInstances(shared, [numbers], unknown, false));
		others.RefusedPair = (shared, unknown);
		others.Refused = numbers;

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsTrue();
			await Assert.That(parts.Generated.SequenceEqual([shared, unknown])).IsTrue();
			await Assert.That(parts.Checked.SequenceEqual([shared, numbers, unknown, unknown, shared, numbers])).IsTrue();
			await Assert.That(Recover(others).Reason).IsEqualTo(StubReason.ProofFailed).Because("the second body has to be right for all instances, too");
		}
	}

	/// <summary>
	/// A body with nicer loops has other blocks than the machine code, so it can be right and still not fit another instance.
	/// </summary>
	[Test]
	public async Task ABodyWithChangedLoopsHasAPlainOneForTheOtherInstances()
	{
		Parts parts = new(new GenericInstances(shared, [numbers], null, false));
		parts.HasChangedLoops = true;
		RecoveryOutcome outcome = Recover(parts);

		using (Assert.Multiple())
		{
			await Assert.That(outcome.IsRecovered).IsTrue();
			await Assert.That(outcome.Body!.HasChangedLoops).IsFalse();
			await Assert.That(parts.Checked.SequenceEqual([shared, numbers, shared, numbers])).IsTrue();
		}
	}

	/// <summary>
	/// The code for all types is often not understood. That only matters if the game can run it.
	/// </summary>
	[Test]
	public async Task CodeThatNobodyRunsMayBeUnknown()
	{
		using (Assert.Multiple())
		{
			await Assert.That(RecoverWithUnknown(unknown, false).IsRecovered).IsTrue();
			await Assert.That(RecoverWithUnknown(unknown, false).IsForKnownInstances).IsTrue().Because("the report has to say so");
			await Assert.That(Recover(new Parts(new GenericInstances(shared, [numbers], unknown, false))).IsForKnownInstances).IsFalse();
			await Assert.That(RecoverWithUnknown(unknown, true).Reason).IsEqualTo(StubReason.UnknownTypeLayout).Because("something in the game runs it");
			await Assert.That(RecoverWithUnknown(numbers, false).Reason).IsEqualTo(StubReason.UnknownTypeLayout).Because("that is the code for numbers");
			await Assert.That(RecoverWithUnknown(shared, false).Reason).IsEqualTo(StubReason.UnknownTypeLayout);
		}

		RecoveryOutcome RecoverWithUnknown(ManagedMethod instance, bool isNamed)
		{
			Parts parts = new(new GenericInstances(shared, [numbers], unknown, isNamed));
			parts.NotUnderstood = instance;
			return Recover(parts);
		}
	}

	[Test]
	public async Task TheBodyComesFromCodeThatNamesTheParameters()
	{
		Parts parts = new(new GenericInstances(null, [numbers], unknown, true));

		using (Assert.Multiple())
		{
			await Assert.That(Recover(parts).IsRecovered).IsTrue();
			await Assert.That(parts.Generated.SequenceEqual([unknown])).IsTrue();
			await Assert.That(Recover(new Parts(new GenericInstances(null, [numbers], null, false))).Reason).IsEqualTo(StubReason.GenericCode).Because("nothing says which numbers have the type of the parameter");
			await Assert.That(Recover(new Parts(null)).Reason).IsEqualTo(StubReason.NoNativeCode);
		}
	}

	/// <summary>
	/// The parameters of the blocks stand for each other if there are as many.
	/// </summary>
	[Test]
	public async Task AWitnessIsWrittenInTheTermsOfAnotherInstance()
	{
		LiftedMethod original = CreateLoop(shared, 64);
		LiftedMethod other = CreateLoop(numbers, 64);
		Witness witness = new([new CutPoint(0, 0, []), new CutPoint(1, 4, [new LocalBinding(0, original.Blocks[1].Parameters[0]), new LocalBinding(1, original.Terms.Argument(0, shared.ArgumentTypes[0]))])], [], []);

		Witness? transferred = InstanceWitness.Transfer(witness, original, other);

		using (Assert.Multiple())
		{
			await Assert.That(transferred!.CutPoints[1].Instruction).IsEqualTo(4);
			await Assert.That(transferred.CutPoints[1].Locals[0].Value).IsSameReferenceAs(other.Blocks[1].Parameters[0]);
			await Assert.That(transferred.CutPoints[1].Locals[1].Value).IsSameReferenceAs(other.Terms.Argument(0, numbers.ArgumentTypes[0]));
			await Assert.That(InstanceWitness.Transfer(witness, original, CreateLoop(numbers, 32))).IsNull();
			await Assert.That(InstanceWitness.Transfer(witness, original, new LiftedMethod(numbers, other.Terms, [], [other.Blocks[0]]))).IsNull();
		}
	}

	/// <summary>
	/// A local can hold an argument of the type of the parameter, which is a reference in one instance and a structure in another.
	/// </summary>
	[Test]
	public async Task AWitnessCanNameAValueOfTheParameter()
	{
		TypeDefinition box = get.Definition.DeclaringType!;
		MethodDefinition put = box.AddMethod("Put", MethodAttributes.Public, game.Scripts.CorLibTypeFactory.Void, new GenericParameterSignature(GenericParameterType.Type, 0));
		ManagedMethod original = GetInstance(shared.Owner);
		ManagedMethod other = GetInstance(game.Model.GetInstance(box, [game.Point]));
		LiftedMethod from = CreateLoop(original, 64);
		LiftedMethod to = CreateLoop(other, 64);
		Term value = from.Terms.Argument(1, original.ArgumentTypes[1]);
		Witness simple = new([new CutPoint(0, 0, []), new CutPoint(1, 4, [new LocalBinding(0, value)])], [], []);
		Witness computed = new([new CutPoint(0, 0, []), new CutPoint(1, 4, [new LocalBinding(0, from.Terms.ZeroExtend(from.Terms.IsZero(value), 32))])], [], []);

		using (Assert.Multiple())
		{
			await Assert.That(InstanceWitness.Transfer(simple, from, to)!.CutPoints[1].Locals[0].Value).IsSameReferenceAs(to.Terms.Argument(1, game.Point));
			await Assert.That(InstanceWitness.Transfer(computed, from, to)).IsNull().Because("a structure is not null");
		}

		ManagedMethod GetInstance(ManagedType owner)
		{
			return game.Model.GetManagedMethod(owner, put, []);
		}
	}

	private static LiftedMethod CreateLoop(ManagedMethod method, int width)
	{
		TermFactory terms = new(EngineLimits.Default);
		Term parameter = terms.Symbol(1, 0, width, null);
		LiftedBlock start = new(0, 0, [], [], [], [], BlockExit.Jump(new BlockEdge(1, [terms.Constant(0, width)])));
		LiftedBlock loop = new(1, 0, [parameter], [], [], [], BlockExit.Jump(new BlockEdge(1, [parameter])));
		return new LiftedMethod(method, terms, [], [start, loop]);
	}

	private RecoveryOutcome Recover(Parts parts)
	{
		return new NativeBodyEngine(parts, new LiftedMethods(parts, parts, parts, EngineLimits.Default), parts, parts, EngineLimits.Default).Recover(get);
	}

	/// <summary>
	/// A game with instances of one method, whose code is only known by name.
	/// </summary>
	private sealed class Parts(GenericInstances? instances) : IGameMethods, IMethodCodeReader, IMethodLifter, IBodyGenerator, IBodyChecker
	{
		public ManagedMethod? Refused { get; set; }

		/// <summary>
		/// An instance, and another one that does something else than the body of the first.
		/// </summary>
		public (ManagedMethod Original, ManagedMethod Instance)? RefusedPair { get; set; }

		public ManagedMethod? NotUnderstood { get; set; }

		/// <summary>
		/// Whether the first body has changed loops, which only fits the instance that it comes from.
		/// </summary>
		public bool HasChangedLoops { get; set; }

		public List<ManagedMethod> Generated { get; } = [];

		public List<ManagedMethod> Checked { get; } = [];

		public GenericInstances? FindInstances(ManagedMethod method)
		{
			return instances;
		}

		public ulong? GetAddress(ManagedMethod method)
		{
			return method == instances!.ForReferences ? 0x1000u : method == instances.ForAllTypes ? 0x2000u : 0x3000u;
		}

		public ImmutableArray<ManagedMethod> GetOwners(ulong address)
		{
			return [];
		}

		public ManagedMethod? FindVirtualMethod(ManagedType type, int slot)
		{
			return null;
		}

		public ManagedMethod? FindInterfaceMethod(ManagedType interfaceType, int slot)
		{
			return null;
		}

		public MethodCode Read(ulong address)
		{
			return new MethodCode(address, [new CodeRange(address, 1)], [[0xC3]], true);
		}

		public LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms)
		{
			return method == NotUnderstood
				? throw new StubException(StubReason.UnknownTypeLayout)
				: new LiftedMethod(method, terms, [], [new LiftedBlock(0, 0, [], EntryFacts.GetNonNull(method, terms), [], [], BlockExit.Return(method.ReturnType.Kind is ManagedTypeKind.Struct ? terms.Aggregate(method.ReturnType, []) : terms.Constant(0, method.ReturnType.Width)))]);
		}

		public GeneratedBody Generate(LiftedMethod method, bool isPlain = false)
		{
			Generated.Add(method.Method);
			CilMethodBody body = new();
			body.Instructions.Add(CilOpCodes.Ret);
			return new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], []), HasChangedLoops && !isPlain);
		}

		public CheckResult Check(LiftedMethod method, GeneratedBody body)
		{
			Checked.Add(method.Method);
			return method.Method == Refused ? CheckResult.Rejected(ProofObligation.SameEffects, "a store is missing") : CheckResult.Accepted;
		}

		public CheckResult CheckInstance(LiftedMethod instance, LiftedMethod original, GeneratedBody body)
		{
			CheckResult result = Check(instance, body);
			return RefusedPair == (original.Method, instance.Method) || body.HasChangedLoops ? CheckResult.Rejected(ProofObligation.SameEffects, "a call is missing") : result;
		}
	}
}
