using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// The class that a compiler makes for <c>public IEnumerator Count(int limit)</c> of <c>Unit</c>, which returns numbers.
/// </summary>
internal sealed class SampleIterator
{
	/// <summary>
	/// The game with the class.
	/// </summary>
	public EmissionFixture Fixture { get; } = new();

	/// <summary>
	/// The interface <c>IEnumerator</c>.
	/// </summary>
	public ManagedType Enumerator { get; }

	/// <summary>
	/// The class.
	/// </summary>
	public ManagedType States { get; }

	public ManagedField State { get; }
	public ManagedField Current { get; }
	public ManagedField Unit { get; }
	public ManagedField Limit { get; }
	public ManagedMethod Constructor { get; }
	public ManagedMethod MoveNext { get; }

	/// <summary>
	/// <c>Count</c> itself.
	/// </summary>
	public ManagedMethod Start { get; }

	public SampleGame Game => Fixture.Game;

	public SampleIterator()
	{
		ModuleDefinition core = Game.ObjectConstructor.Definition.DeclaringModule!;
		TypeDefinition mark = new("System.Runtime.CompilerServices", "CompilerGeneratedAttribute", TypeAttributes.Public, Game.Model.ObjectType.Definition);
		mark.Methods.Add(new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateInstance(Game.Scripts.CorLibTypeFactory.Void)));
		core.TopLevelTypes.Add(mark);
		TypeDefinition enumerator = new("System.Collections", "IEnumerator", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract, null);
		core.TopLevelTypes.Add(enumerator);
		Enumerator = Game.Model.GetManagedType(enumerator);

		TypeDefinition states = Fixture.AddType("<Count>d__5", Game.Scripts.CorLibTypeFactory.Object.Type, TypeAttributes.NestedPrivate | TypeAttributes.Sealed, Game.Unit.Definition);
		states.Interfaces.Add(new InterfaceImplementation(enumerator));
		Fixture.MarkAsGenerated(states);
		States = Game.Model.GetManagedType(states);
		State = Fixture.AddField(states, "<>1__state", Game.Int32, FieldAttributes.Private);
		Current = Fixture.AddField(states, "<>2__current", Game.Int32, FieldAttributes.Private);
		Unit = Fixture.AddField(states, "<>4__this", Game.Unit);
		Limit = Fixture.AddField(states, "limit", Game.Int32);
		Fixture.EmptyMethods.Add(Game.ObjectConstructor);
		Constructor = Fixture.Define(States, ".ctor", MethodAttributes.Public, null, [Game.Int32], (t, r) =>
		{
			r.Call(0, Game.ObjectConstructor, [t.Argument(0, States)]);
			r.Store(0, t.FieldAddress(t.Argument(0, States), State), Game.Int32, t.Argument(1, Game.Int32));
			return null;
		});
		SetBody(Constructor, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, Game.ObjectConstructor.Definition), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, State.Definition), new(CilOpCodes.Ret));
		MoveNext = Fixture.AddMethod(states, "MoveNext", MethodAttributes.Private, Game.Boolean);
		SetBody(MoveNext, new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret));
		SetBody(Fixture.AddMethod(states, "get_Current", MethodAttributes.Private, Game.Int32), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, Current.Definition), new(CilOpCodes.Ret));
		TypeDefinition disposable = new("System", "IDisposable", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract, null);
		core.TopLevelTypes.Add(disposable);
		MethodDefinition declared = new("Dispose", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, MethodSignature.CreateInstance(core.CorLibTypeFactory.Void));
		disposable.Methods.Add(declared);
		states.Interfaces.Add(new InterfaceImplementation(disposable));
		ManagedMethod dispose = Fixture.AddMethod(states, "System.IDisposable.Dispose", MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.Final, null);
		SetBody(dispose, new CilInstruction(CilOpCodes.Ret));
		states.MethodImplementations.Add(new MethodImplementation(declared, dispose.Definition));
		Start = Fixture.Define(Game.Unit, "Count", MethodAttributes.Public, Enumerator, [Game.Int32], (t, r) => Create(t, r, t.Argument(0, Game.Unit), t.Argument(1, Game.Int32)));
	}

	/// <summary>
	/// Does what the machine code of the start does, wherever a compiler has put it.
	/// </summary>
	/// <remarks>
	/// Native compilers mix the arguments with the state, because nobody can see the order.
	/// </remarks>
	public Term Create(TermFactory terms, EffectRecorder recorder, Term unit, Term limit, int state = 0)
	{
		Term created = recorder.Allocate(0, States);
		recorder.Call(0, Game.ObjectConstructor, [created]);
		recorder.Store(0, terms.FieldAddress(created, Unit), Game.Unit, unit);
		recorder.Store(0, terms.FieldAddress(created, State), Game.Int32, terms.Constant(unchecked((uint)state), 32));
		recorder.Store(0, terms.FieldAddress(created, Limit), Game.Int32, limit);
		return created;
	}

	/// <summary>
	/// The start of the iterator as the lifter reads it.
	/// </summary>
	public LiftedMethod LiftStart()
	{
		return EmissionFixture.Lift(Start, (t, r) => Create(t, r, t.Argument(0, Game.Unit), t.Argument(1, Game.Int32)));
	}

	/// <summary>
	/// The machine code of <c>yield return state; if (limit &lt; 5) { yield return 2; }</c>, which returns 0 first.
	/// </summary>
	/// <remarks>
	/// It looks for its case with a chain of subtractions, and takes the value for the first <c>yield return</c> from the register that has the
	/// state, because it is 0 there.
	/// </remarks>
	/// <param name="second">The value of the second <c>yield return</c>.</param>
	/// <param name="lastCase">The state in which the machine code goes to its end.</param>
	public LiftedMethod LiftMoveNext(int second = 2, int lastCase = 2)
	{
		TermFactory terms = new(EngineLimits.Default);
		Term self = terms.Argument(0, States);
		Term address = terms.FieldAddress(self, State);
		Term state = terms.Load(terms.Memory(0, 0), address, Game.Int32);
		Term one = terms.Constant(1, 32);
		return new LiftedMethod(MoveNext, terms, [],
		[
			Block(0, [], r => BlockExit.Branch(terms.Not(terms.IsZero(state)), new BlockEdge(2, [state]), new BlockEdge(1, [state]))),
			Block(1, [Parameter(1)], r => Yield(r, Parameter(1), 1)),
			Block(2, [Parameter(2)], r => BlockExit.Branch(terms.Equal(Parameter(2), one), new BlockEdge(4, []), new BlockEdge(3, [terms.Subtract(Parameter(2), one)]))),
			Block(3, [Parameter(3)], r => BlockExit.Branch(terms.Equal(Parameter(3), terms.Constant((uint)lastCase - 1, 32)), new BlockEdge(6, []), new BlockEdge(7, []))),
			Block(4, [], r => BlockExit.Branch(terms.Less(true, r.Load(terms.FieldAddress(self, Limit), Game.Int32), terms.Constant(5, 32)), new BlockEdge(5, []), new BlockEdge(6, []))),
			Block(5, [], r => Yield(r, terms.Constant((uint)second, 32), 2)),
			Block(6, [], r =>
			{
				r.Store(0, address, Game.Int32, terms.Constant(uint.MaxValue, 32));
				return BlockExit.Return(terms.Constant(0, 8));
			}),
			Block(7, [], r => BlockExit.Return(terms.Constant(0, 8))),
		]);

		Term Parameter(int block)
		{
			return terms.Symbol(block, 0, 32, Game.Int32);
		}

		BlockExit Yield(EffectRecorder recorder, Term value, int next)
		{
			recorder.Store(0, terms.FieldAddress(self, Current), Game.Int32, value);
			recorder.Store(0, address, Game.Int32, terms.Constant((uint)next, 32));
			return BlockExit.Return(terms.Constant(1, 8));
		}

		LiftedBlock Block(int index, ImmutableArray<Term> parameters, Func<EffectRecorder, BlockExit> run)
		{
			EffectRecorder recorder = new(terms, index, [self], []);
			BlockExit exit = run(recorder);
			return new LiftedBlock(index, (ulong)index, parameters, [self], [], [.. recorder.Effects], exit);
		}
	}

	/// <summary>
	/// The machine code of <c>while (limit &lt; 5) { limit++; yield return limit; }</c>, which does the same in both states.
	/// </summary>
	/// <param name="isStateFirst">Whether the machine code stores the next state before the value.</param>
	/// <param name="isRunningLate">Whether the machine code only says that the iterator runs when it already has the value.</param>
	public LiftedMethod LiftLoop(bool isStateFirst = false, bool isRunningLate = false)
	{
		TermFactory terms = new(EngineLimits.Default);
		Term self = terms.Argument(0, States);
		Term address = terms.FieldAddress(self, State);
		Term limit = terms.FieldAddress(self, Limit);
		Term state = terms.Load(terms.Memory(0, 0), address, Game.Int32);
		Term running = terms.Constant(uint.MaxValue, 32);
		EffectRecorder body = new(terms, 2, [self], []);
		Term next = terms.Add(body.Load(limit, Game.Int32), terms.Constant(1, 32));
		body.Store(0, limit, Game.Int32, next);
		if (isStateFirst)
		{
			body.Store(0, address, Game.Int32, terms.Constant(1, 32));
			body.Store(0, terms.FieldAddress(self, Current), Game.Int32, next);
		}
		else
		{
			body.Store(0, terms.FieldAddress(self, Current), Game.Int32, next);
			if (isRunningLate)
			{
				body.Store(0, address, Game.Int32, running);
			}
			body.Store(0, address, Game.Int32, terms.Constant(1, 32));
		}
		EffectRecorder start = new(terms, 1, [self], []);
		if (!isRunningLate)
		{
			start.Store(0, address, Game.Int32, running);
		}
		BlockExit isDone = BlockExit.Branch(terms.Less(true, start.Load(limit, Game.Int32), terms.Constant(5, 32)), new BlockEdge(2, []), new BlockEdge(isRunningLate ? 4 : 3, []));
		EffectRecorder end = new(terms, 4, [self], []);
		end.Store(0, address, Game.Int32, running);
		return new LiftedMethod(MoveNext, terms, [],
		[
			new LiftedBlock(0, 0, [], [self], [], [], BlockExit.Branch(terms.Less(false, state, terms.Constant(2, 32)), new BlockEdge(1, []), new BlockEdge(3, []))),
			new LiftedBlock(1, 1, [], [self], [], [.. start.Effects], isDone),
			new LiftedBlock(2, 2, [], [self], [], [.. body.Effects], BlockExit.Return(terms.Constant(1, 8))),
			new LiftedBlock(3, 3, [], [self], [], [], BlockExit.Return(terms.Constant(0, 8))),
			new LiftedBlock(4, 4, [], [self], [], [.. end.Effects], BlockExit.Return(terms.Constant(0, 8))),
		]);
	}

	/// <summary>
	/// Gives a method its body.
	/// </summary>
	public void Attach(LiftedMethod method)
	{
		new GeneratedBodyImporter().Attach(method.Method.Definition, Fixture.Generate(method));
	}

	private static void SetBody(ManagedMethod method, params CilInstruction[] code)
	{
		CilMethodBody body = new();
		body.Instructions.AddRange(code);
		method.Definition.CilMethodBody = body;
	}
}
