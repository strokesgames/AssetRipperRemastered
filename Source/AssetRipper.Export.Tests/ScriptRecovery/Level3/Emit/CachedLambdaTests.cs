using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Lambda expressions without variables, whose only delegate is in a static field.
/// </summary>
internal class CachedLambdaTests
{
	private readonly EmissionFixture fixture = new();
	private readonly ManagedType callback;
	private readonly ManagedMethod createCallback;
	private readonly ManagedType holder;
	private readonly ManagedField instance;
	private readonly ManagedField cache;
	private readonly ManagedMethod lambda;
	private readonly ManagedMethod run;

	/// <summary>
	/// <code>
	/// public delegate void Callback();
	/// private sealed class &lt;&gt;c
	/// {
	///     public static readonly &lt;&gt;c &lt;&gt;9 = new &lt;&gt;c();
	///     public static Callback &lt;&gt;9__4_0;
	///     internal void &lt;Run&gt;b__4_0() { }
	/// }
	/// </code>
	/// </summary>
	public CachedLambdaTests()
	{
		TypeDefinition multicast = new("System", "MulticastDelegate", TypeAttributes.Public, Game.Model.ObjectType.Definition);
		TypeDefinition mark = new("System.Runtime.CompilerServices", "CompilerGeneratedAttribute", TypeAttributes.Public, Game.Model.ObjectType.Definition);
		mark.Methods.Add(new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateInstance(Game.Scripts.CorLibTypeFactory.Void)));
		ModuleDefinition core = Game.Model.ObjectType.Definition!.DeclaringModule!;
		core.TopLevelTypes.Add(multicast);
		core.TopLevelTypes.Add(mark);
		TypeDefinition definition = fixture.AddType("Callback", multicast, TypeAttributes.Public | TypeAttributes.Sealed);
		createCallback = fixture.AddMethod(definition, ".ctor", MethodAttributes.Public, null, Game.Model.ObjectType, Game.Model.GetManagedType(Game.Scripts.CorLibTypeFactory.IntPtr));
		createCallback.Definition.ImplAttributes = MethodImplAttributes.Runtime;
		fixture.AddMethod(definition, "Invoke", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot, null).Definition.ImplAttributes = MethodImplAttributes.Runtime;
		callback = Game.Model.GetManagedType(definition);
		(holder, instance, cache, lambda) = AddHolder("<>c", "<>9__4_0", "<Run>b__4_0");
		run = fixture.AddMethod("Run", callback);
	}

	private SampleGame Game => fixture.Game;

	/// <summary>
	/// <c>private Callback Run() { return () => { }; }</c>
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task TheTwoWaysAreOneExpression(bool isInverted)
	{
		await Assert.That(fixture.Print(Create(run, cache, instance, lambda, isInverted))).IsEqualTo("return () =>\n{\n};");
	}

	/// <summary>
	/// The names say to which method the expression belongs, and which field is for it.
	/// </summary>
	[Test]
	public async Task OnlyTheOwnExpressionsHaveASource()
	{
		(_, ManagedField otherInstance, ManagedField otherCache, ManagedMethod otherLambda) = AddHolder("<>c__5", "<>9__5_0", "<Walk>b__5_0");
		ManagedField second = fixture.AddField(holder.Definition!, "<>9__4_1", callback, FieldAttributes.Public | FieldAttributes.Static);
		ManagedMethod walk = fixture.AddMethod("Fly", callback);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(Create(run, otherCache, otherInstance, otherLambda, false))).IsNotNull().Because("it is in Walk");
			await Assert.That(fixture.FindReason(Create(walk, cache, instance, lambda, false))).IsNotNull().Because("it is in Run");
			await Assert.That(fixture.FindReason(Create(run, cache, otherInstance, lambda, false))).IsNotNull().Because("the object is another one");
			await Assert.That(Check(Create(run, second, instance, lambda, false))).IsNotEqualTo("None").Because("the field is for another expression");
		}
	}

	/// <summary>
	/// The caller goes on with something else than the new delegate, or does more on the way.
	/// </summary>
	[Test]
	public async Task OtherBranchesStayBranches()
	{
		TermFactory terms = new(EngineLimits.Default);
		Term parameter = terms.Symbol(2, 0, 64, callback);
		EffectRecorder start = new(terms, 0, EntryFacts.GetNonNull(run, terms), []);
		Term cached = start.Load(terms.FieldAddress(null, cache), callback);
		EffectRecorder create = new(terms, 1, EntryFacts.GetNonNull(run, terms), []);
		Term created = create.Allocate(0, callback);
		create.Call(0, createCallback, [created, create.Load(terms.FieldAddress(null, instance), holder), terms.MethodHandle(lambda)]);
		LiftedMethod withoutStore = Method([.. create.Effects], created);
		create.Store(0, terms.FieldAddress(null, cache), callback, created);
		LiftedMethod withNull = Method([.. create.Effects], terms.Constant(0, 64));
		create.Call(0, Game.FindMethod("Unit", "Enlist"), [terms.Argument(0, Game.Unit)]);
		LiftedMethod withMore = Method([.. create.Effects], created);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.FindReason(withoutStore)).IsNotNull();
			await Assert.That(fixture.FindReason(withNull)).IsNotNull();
			await Assert.That(fixture.FindReason(withMore)).IsNotNull();
		}

		LiftedMethod Method(ImmutableArray<Effect> effects, Term result)
		{
			ImmutableArray<Term> nonNull = [.. EntryFacts.GetNonNull(run, terms)];
			return new LiftedMethod(run, terms, [],
			[
				new LiftedBlock(0, 0, [], nonNull, [], [], BlockExit.Branch(terms.Equal(cached, terms.Constant(0, 64)), new BlockEdge(1, []), new BlockEdge(2, [cached]))),
				new LiftedBlock(1, 0, [], nonNull, [], effects, BlockExit.Jump(new BlockEdge(2, [result]))),
				new LiftedBlock(2, 0, [parameter], nonNull, [], [], BlockExit.Return(parameter)),
			]);
		}
	}

	/// <summary>
	/// The decompiler only recognizes the expression if the instructions are those of a compiler.
	/// </summary>
	[Test]
	public async Task OtherUsesOfTheFieldsAreRefused()
	{
		ManagedField second = fixture.AddField(holder.Definition!, "<>9__4_1", callback, FieldAttributes.Public | FieldAttributes.Static);

		using (Assert.Multiple())
		{
			await Assert.That(FindProblem(_ => { })).IsNull();
			await Assert.That(FindProblem(c => c[8] = new CilInstruction(CilOpCodes.Stsfld, second.Definition))).IsNotNull().Because("the delegate goes to another field");
			await Assert.That(FindProblem(c => c[0] = new CilInstruction(CilOpCodes.Ldsfld, second.Definition))).IsNotNull().Because("the delegate comes from another field");
			await Assert.That(FindProblem(c =>
			{
				c[0] = new CilInstruction(CilOpCodes.Ldsfld, second.Definition);
				c[8] = new CilInstruction(CilOpCodes.Stsfld, second.Definition);
			})).IsNotNull().Because("the field is for another expression");
			await Assert.That(FindProblem(c => c[2] = new CilInstruction(CilOpCodes.Brfalse, c[2].Operand))).IsNotNull().Because("it is only created if it is there");
			await Assert.That(FindProblem(c => c.Insert(0, new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(c[4]))))).IsNotNull().Because("something jumps into the middle");
			await Assert.That(FindProblem(c => c.RemoveRange(7, 2))).IsNotNull().Because("it is not stored");
			await Assert.That(FindProblem(c => c.InsertRange(0, [new CilInstruction(CilOpCodes.Ldsfld, instance.Definition), new CilInstruction(CilOpCodes.Pop)]))).IsNotNull().Because("the object is used elsewhere");
			await Assert.That(FindProblem(c => c.InsertRange(0, [new CilInstruction(CilOpCodes.Ldnull), new CilInstruction(CilOpCodes.Stsfld, cache.Definition)]))).IsNotNull().Because("the field is emptied");
		}

		string? FindProblem(Action<List<CilInstruction>> change)
		{
			CilInstruction end = new(CilOpCodes.Ret);
			List<CilInstruction> code =
			[
				new(CilOpCodes.Ldsfld, cache.Definition),
				new(CilOpCodes.Dup),
				new(CilOpCodes.Brtrue, new CilInstructionLabel(end)),
				new(CilOpCodes.Pop),
				new(CilOpCodes.Ldsfld, instance.Definition),
				new(CilOpCodes.Ldftn, lambda.Definition),
				new(CilOpCodes.Newobj, createCallback.Definition),
				new(CilOpCodes.Dup),
				new(CilOpCodes.Stsfld, cache.Definition),
				end,
			];
			change(code);
			CilMethodBody body = new();
			body.Instructions.AddRange(code);
			return CachedLambdaRules.FindProblem(run.Definition, body);
		}
	}

	/// <summary>
	/// <c>static &lt;&gt;c() { &lt;&gt;9 = new &lt;&gt;c(); }</c>
	/// </summary>
	[Test]
	public async Task TheClassItselfFillsItsField()
	{
		ManagedMethod create = fixture.AddMethod(holder.Definition!, ".ctor", MethodAttributes.Public, null);
		ManagedMethod initialize = fixture.AddMethod(holder.Definition!, ".cctor", MethodAttributes.Private | MethodAttributes.Static, null);
		LiftedMethod method = EmissionFixture.Lift(initialize, (t, r) =>
		{
			Term created = r.Allocate(0, holder);
			r.Call(0, create, [created]);
			r.Store(0, t.FieldAddress(null, instance), holder, created);
			return null;
		});

		await Assert.That(Check(method)).IsEqualTo("None");
	}

	private string Check(LiftedMethod method)
	{
		try
		{
			return fixture.Check(method, fixture.Generate(method)).Obligation.ToString();
		}
		catch (StubException exception)
		{
			return exception.Reason.ToString();
		}
	}

	/// <summary>
	/// The machine code of <c>return () => { };</c>.
	/// </summary>
	private LiftedMethod Create(ManagedMethod method, ManagedField field, ManagedField target, ManagedMethod function, bool isInverted)
	{
		TermFactory terms = new(EngineLimits.Default);
		ImmutableArray<Term> nonNull = [.. EntryFacts.GetNonNull(method, terms)];
		Term parameter = terms.Symbol(2, 0, 64, callback);
		EffectRecorder start = new(terms, 0, nonNull, []);
		Term cached = start.Load(terms.FieldAddress(null, field), callback);
		EffectRecorder create = new(terms, 1, nonNull, []);
		Term created = create.Allocate(0, callback);
		create.Call(0, createCallback, [created, create.Load(terms.FieldAddress(null, target), target.Type), terms.MethodHandle(function)]);
		create.Store(0, terms.FieldAddress(null, field), callback, created);
		Term isEmpty = terms.Equal(cached, terms.Constant(0, 64));
		BlockEdge toCreate = new(1, []);
		BlockEdge toEnd = new(2, [cached]);
		return new LiftedMethod(method, terms, [],
		[
			new LiftedBlock(0, 0, [], nonNull, [], [], isInverted ? BlockExit.Branch(terms.Not(isEmpty), toEnd, toCreate) : BlockExit.Branch(isEmpty, toCreate, toEnd)),
			new LiftedBlock(1, 0, [], nonNull, [], [.. create.Effects], BlockExit.Jump(new BlockEdge(2, [created]))),
			new LiftedBlock(2, 0, [parameter], nonNull, [], [], BlockExit.Return(parameter)),
		]);
	}

	private (ManagedType Holder, ManagedField Instance, ManagedField Cache, ManagedMethod Lambda) AddHolder(string name, string field, string method)
	{
		TypeDefinition definition = fixture.AddType(name, Game.Scripts.CorLibTypeFactory.Object.Type, TypeAttributes.NestedPrivate | TypeAttributes.Sealed, Game.Unit.Definition);
		fixture.MarkAsGenerated(definition);
		ManagedType type = Game.Model.GetManagedType(definition);
		ManagedField own = fixture.AddField(definition, "<>9", type, FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.InitOnly);
		ManagedField cached = fixture.AddField(definition, field, callback, FieldAttributes.Public | FieldAttributes.Static);
		ManagedMethod expression = fixture.AddMethod(definition, method, MethodAttributes.Assembly, null);
		new GeneratedBodyImporter().Attach(expression.Definition, fixture.Generate(EmissionFixture.Lift(expression, (t, r) => null)));
		return (type, own, cached, expression);
	}
}
