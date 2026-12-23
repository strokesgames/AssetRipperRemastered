using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// What a handler finds in a variable if the step that changes the variable throws in the middle. Without a handler nobody could tell.
/// </summary>
internal class HandlerVariableTests
{
	private readonly SampleGame game = new();
	private readonly ProofSamples samples;
	private readonly SampleRules rules;
	private readonly BodyChecker checker;

	public HandlerVariableTests()
	{
		samples = new ProofSamples(game);
		rules = new SampleRules(game);
		checker = new BodyChecker(game.Model, new SampleTypeLayout(game.Model), rules, rules);
	}

	private ManagedField X => game.FindField("Point", "X");
	private ManagedField Y => game.FindField("Point", "Y");
	private ManagedMethod Tick => game.FindMethod("Unit", "Tick");

	/// <summary>
	/// <code>
	/// int s = 0;
	/// try { Registry.Change(ref s); }
	/// catch { }
	/// return s;
	/// </code>
	/// The machine code runs the static constructor of the class before it stores 1 to the variable, or behind that. If the static constructor
	/// throws, the handler sees the difference.
	/// </summary>
	[Test]
	public async Task AStoreStaysOnItsSideOfAStaticConstructor()
	{
		ManagedMethod change = AddMethod(game.Registry.Definition!, "Change", true, game.Model.GetByReferenceType(game.Int32));
		ManagedMethod method = samples.AddMethod("Late", game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(Check(true, true)).IsEqualTo("None");
			await Assert.That(Check(true, false)).IsNotEqualTo("None").Because("the handler finds 1 in the IL and 0 in the machine code");
			await Assert.That(Check(false, true)).IsNotEqualTo("None").Because("the handler finds 0 in the IL and 1 in the machine code");
			await Assert.That(Check(false, false)).IsEqualTo("None");
		}

		string Check(bool isStoreFirst, bool isStoreFirstInMachineCode)
		{
			TermFactory terms = new(EngineLimits.Default);
			Term variable = terms.VariableAddress(0, game.Int32);
			Term caught = CaughtException.Create(terms, game.Model, 2);
			LiftedMethod lifted = new(method, terms, [new FrameVariable(0, game.Int32)],
			[
				Block(terms, 0, null, r =>
				{
					r.Store(0, variable, game.Int32, terms.Constant(0, 32));
					return BlockExit.Jump(new BlockEdge(1, []));
				}),
				Block(terms, 1, new BlockEdge(2, []), r =>
				{
					if (!isStoreFirstInMachineCode)
					{
						r.InitializeClass(0, game.Registry);
					}
					r.Store(0, variable, game.Int32, terms.Constant(1, 32));
					r.InitializeClass(0, game.Registry);
					r.Call(0, change, [variable]);
					return BlockExit.Jump(new BlockEdge(3, []));
				}),
				ProofSamplesWithHandlers.Handler(FlowSamples.Block(terms, 2, [], [caught], r => BlockExit.Jump(new BlockEdge(3, []))), caught),
				Block(terms, 3, null, r => BlockExit.Return(r.Load(variable, game.Int32))),
			]);
			CilInstruction size = new(CilOpCodes.Ldsfld, game.FindField("Registry", "size").Definition);
			ProofSample sample = new(method, _ => lifted,
				[
					new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_0),
					.. isStoreFirst ? (CilInstruction[])[new(CilOpCodes.Nop), new(CilOpCodes.Nop)] : [size, new(CilOpCodes.Pop)],
					new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Stloc_0), new(CilOpCodes.Ldloca, 0), new(CilOpCodes.Call, change.Definition), new(CilOpCodes.Leave, 11),
					new(CilOpCodes.Pop), new(CilOpCodes.Leave, 11),
					new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
				],
				[game.Int32], t => [new CutPoint(0, 0, []), new CutPoint(2, 13, []), new CutPoint(3, 11, [])], [])
			{
				Variables = [new VariableBinding(0, 0)],
				Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Exception, game.Model.ObjectType, 2, 9, 9, 11)],
			};
			return Run(lifted, sample.Generate(terms));
		}
	}

	/// <summary>
	/// <code>
	/// Point p = default;
	/// try { p = new Point(x); }
	/// catch { }
	/// return p.X;
	/// </code>
	/// If the constructor throws, the variable keeps its value in IL. In the machine code here, the constructor works on the variable itself.
	/// </summary>
	[Test]
	public async Task AConstructorThatThrowsLeavesTheVariableAlone()
	{
		ManagedMethod constructor = AddMethod(game.Point.Definition!, ".ctor", false, game.Int32);
		ManagedMethod method = samples.AddMethod("Create", game.Int32, game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(Check(false)).IsEqualTo("None").Because("without a handler nobody sees the variable");
			await Assert.That(Check(true)).IsNotEqualTo("None");
		}

		string Check(bool hasHandler)
		{
			TermFactory terms = new(EngineLimits.Default);
			Term variable = terms.VariableAddress(0, game.Point);
			Term caught = CaughtException.Create(terms, game.Model, 3);
			LiftedMethod lifted = new(method, terms, [new FrameVariable(0, game.Point)],
			[
				Block(terms, 0, null, r =>
				{
					r.Store(0, terms.FieldAddress(variable, X), game.Int32, terms.Constant(0, 32));
					r.Store(0, terms.FieldAddress(variable, Y), game.Int32, terms.Constant(0, 32));
					return BlockExit.Jump(new BlockEdge(1, []));
				}),
				Block(terms, 1, hasHandler ? new BlockEdge(3, []) : null, r =>
				{
					r.Call(0, constructor, [variable, terms.Argument(0, game.Int32)]);
					return BlockExit.Jump(new BlockEdge(2, []));
				}),
				Block(terms, 2, null, r => BlockExit.Return(r.Load(terms.FieldAddress(variable, X), game.Int32))),
				.. hasHandler ? (LiftedBlock[])[ProofSamplesWithHandlers.Handler(FlowSamples.Block(terms, 3, [], [caught], r => BlockExit.Jump(new BlockEdge(2, []))), caught)] : [],
			]);
			ProofSample sample = new(method, _ => lifted,
				[
					new(CilOpCodes.Ldloca, 0), new(CilOpCodes.Initobj, game.Point.Definition),
					new(CilOpCodes.Ldarg_0), new(CilOpCodes.Newobj, constructor.Definition), new(CilOpCodes.Stloc_0), new(hasHandler ? CilOpCodes.Leave : CilOpCodes.Br, hasHandler ? 8 : 6),
					.. hasHandler ? (CilInstruction[])[new(CilOpCodes.Pop), new(CilOpCodes.Leave, 8)] : [],
					new(CilOpCodes.Ldloca, 0), new(CilOpCodes.Ldfld, X.Definition), new(CilOpCodes.Ret),
				],
				[game.Point], t => hasHandler ? [new CutPoint(0, 0, []), new CutPoint(3, 11, []), new CutPoint(2, 8, [])] : [new CutPoint(0, 0, [])], [])
			{
				Variables = [new VariableBinding(0, 0)],
				Handlers = hasHandler ? [new ProofSampleHandler(CilExceptionHandlerType.Exception, game.Model.ObjectType, 2, 6, 6, 8)] : [],
			};
			return Run(lifted, sample.Generate(terms));
		}
	}

	/// <summary>
	/// <code>
	/// Point p = default;
	/// try { Fill(ref p, unit, x); }  // p.X = x; unit.Tick(); p.Y = x;
	/// catch { }
	/// return p.X;
	/// </code>
	/// The code of <c>Fill</c> is in the place of its call, and the machine code only has the numbers. If <c>Tick</c> throws, the first one has
	/// its new value already, but the handler of the machine code gets the old one. It would be right if the call came before <c>Fill</c>.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ACalleeCanHaveChangedAVariableBeforeItThrows(bool isQuiet)
	{
		ManagedMethod fill = samples.AddMethod("Fill", samples.VoidType, game.Model.GetByReferenceType(game.Point), game.Unit, game.Int32);
		TermFactory own = new(EngineLimits.Default);
		rules.Meanings[fill] = new CalleeMeaning(new LiftedMethod(fill, own, [],
		[
			Block(own, 0, null, r =>
			{
				Term place = own.Argument(0, fill.ArgumentTypes[0]);
				r.Store(0, own.FieldAddress(place, X), game.Int32, own.Argument(2, game.Int32));
				if (!isQuiet)
				{
					r.CheckNotNull(0, own.Argument(1, game.Unit));
					r.VirtualCall(0, Tick, [own.Argument(1, game.Unit)]);
				}
				r.Store(0, own.FieldAddress(place, Y), game.Int32, own.Argument(2, game.Int32));
				return BlockExit.Return(null);
			}),
		]));
		ManagedMethod method = samples.AddMethod("Run", game.Int32, game.Unit, game.Int32);
		TermFactory terms = new(EngineLimits.Default);
		Term x = terms.Argument(1, game.Int32);
		Term caught = CaughtException.Create(terms, game.Model, 2);
		Term found = terms.Symbol(2, 0, 32, game.Int32);
		LiftedMethod lifted = new(method, terms, [],
		[
			Block(terms, 0, new BlockEdge(2, [terms.Constant(0, 32)]), r =>
			{
				r.CheckNotNull(0, terms.Argument(0, game.Unit));
				r.VirtualCall(0, Tick, [terms.Argument(0, game.Unit)]);
				return BlockExit.Jump(new BlockEdge(1, [x]));
			}),
			FlowSamples.Block(terms, 1, [terms.Symbol(1, 0, 32, game.Int32)], [], r => BlockExit.Return(terms.Symbol(1, 0, 32, game.Int32))),
			ProofSamplesWithHandlers.Handler(FlowSamples.Block(terms, 2, [found], [caught], r => BlockExit.Jump(new BlockEdge(1, [found]))), caught),
		]);
		ProofSample sample = new(method, _ => lifted,
			[
				new(CilOpCodes.Ldloca, 0), new(CilOpCodes.Initobj, game.Point.Definition),
				.. isQuiet ? (CilInstruction[])[new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, Tick.Definition)] : [new(CilOpCodes.Nop), new(CilOpCodes.Nop)],
				new(CilOpCodes.Ldloca, 0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Call, fill.Definition), new(CilOpCodes.Leave, 11),
				new(CilOpCodes.Pop), new(CilOpCodes.Leave, 11),
				new(CilOpCodes.Ldloca, 0), new(CilOpCodes.Ldfld, X.Definition), new(CilOpCodes.Ret),
			],
			[game.Point],
			t => [new CutPoint(0, 0, []), new CutPoint(2, 14, [new LocalBinding(0, t.Aggregate(game.Point, [found, found]))])], [])
		{
			Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Exception, game.Model.ObjectType, 2, 9, 9, 11)],
		};
		GeneratedBody body = sample.Generate(terms);
		string result = Run(lifted, new GeneratedBody(body.Body, new Witness(body.Witness.CutPoints, [], [], [7])));

		await Assert.That(result == "None").IsEqualTo(isQuiet).Because(result);
	}

	private ManagedMethod AddMethod(TypeDefinition type, string name, bool isStatic, params ManagedType[] parameters)
	{
		TypeSignature[] types = [.. parameters.Select(p => p.Signature)];
		MethodAttributes attributes = MethodAttributes.Public | MethodAttributes.HideBySig | (isStatic ? MethodAttributes.Static : MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName);
		TypeSignature nothing = samples.VoidType.Signature;
		MethodDefinition method = new(name, attributes, isStatic ? MethodSignature.CreateStatic(nothing, types) : MethodSignature.CreateInstance(nothing, types));
		type.Methods.Add(method);
		return game.Model.GetManagedMethod(method);
	}

	private static LiftedBlock Block(TermFactory terms, int index, BlockEdge? handler, Func<EffectRecorder, BlockExit> lift)
	{
		LiftedBlock block = FlowSamples.Block(terms, index, [], [], r =>
		{
			r.HasHandler = handler is not null;
			return lift(r);
		});
		return handler is null ? block : block.Change(handler);
	}

	private string Run(LiftedMethod method, GeneratedBody body)
	{
		CheckResult result = checker.Check(method, body);
		return result.IsAccepted ? "None" : $"{result.Obligation}: {result.Detail}";
	}
}
