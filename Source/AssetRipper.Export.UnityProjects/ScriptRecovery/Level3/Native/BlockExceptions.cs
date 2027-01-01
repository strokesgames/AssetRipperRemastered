using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds out where the exceptions of one block go.
/// </summary>
/// <remarks>
/// Every effect is caused by an instruction that calls something, or by a branch around such a call. The tables of the binary say which
/// handler a call has. All effects of a block that can throw must have the same one, so where it changes, the block is divided.
/// </remarks>
internal sealed class BlockExceptions
{
	/// <summary>
	/// The number of the first epoch that stands for the memory when an effect throws. No block has so many others.
	/// </summary>
	private const int FirstEpoch = 0x40000000;

	private readonly LiftingContext context;
	private readonly TermFactory terms;
	private readonly FunctionHandlers handlers;
	private readonly EffectRecorder recorder;
	private readonly int block;
	private readonly Func<ulong, NativeState, Term, FlowEdge> createEdge;
	private readonly List<HandlerWay> ways = [];
	private NativeState? before;
	private NativeInstruction? current;
	private int count;
	private bool isFixed;
	private NativeHandler? handler;
	private ulong? lastEnd;
	private ulong? lastThrow;
	private bool isEndOpen;
	private bool isThrowOpen;
	private int throwCount;

	/// <summary>
	/// The ways to the handler, one for each effect that can throw. There are none if the exceptions leave the method.
	/// </summary>
	public IReadOnlyList<HandlerWay> Ways => ways;

	/// <param name="context">The method.</param>
	/// <param name="handlers">Its handlers.</param>
	/// <param name="recorder">The effects of the block.</param>
	/// <param name="block">The number of the block.</param>
	/// <param name="createEdge">Creates a way to an address with a state and a memory, on which only holds what holds at the start of the block.</param>
	public BlockExceptions(LiftingContext context, FunctionHandlers handlers, EffectRecorder recorder, int block, Func<ulong, NativeState, Term, FlowEdge> createEdge)
	{
		this.context = context;
		this.handlers = handlers;
		this.recorder = recorder;
		this.block = block;
		this.createEdge = createEdge;
		terms = context.Terms;
	}

	/// <summary>
	/// Prepares for an instruction.
	/// </summary>
	/// <param name="instruction">The instruction.</param>
	/// <param name="state">The state before it.</param>
	public void Begin(NativeInstruction instruction, NativeState state)
	{
		// A call can be the last instruction of its block in the code. Then it comes here again when the block ends, and what it has done is
		// not behind it yet.
		if (instruction != current)
		{
			if (isEndOpen)
			{
				lastEnd = instruction.IP;
				isEndOpen = false;
			}
			if (isThrowOpen)
			{
				lastThrow = instruction.IP;
				isThrowOpen = false;
			}
		}
		current = instruction;
		if (instruction is FrameInstruction { IsCall: true })
		{
			context.HandlerFrames.EnterFunction(state, instruction.IP, handlers.SeparateFrame);
		}
		count = recorder.Effects.Count;
		throwCount = CountThrowing();
		before = instruction.FlowControl is FlowControl.Next ? null : state.Clone();
		context.Graph.ThrowSites.Clear();
	}

	/// <summary>
	/// Whether the tables name no handler for the instruction, which is a call. Either there is none, or the compiler knew that the called
	/// method never throws.
	/// </summary>
	public bool IsUnprotected()
	{
		return current is { FlowControl: FlowControl.Call or FlowControl.IndirectCall } && !(handlers.TryFind(context.Graph.FindOuterCall(current), out NativeHandler? found) && found is not null);
	}

	/// <summary>
	/// Finds the handler for what an instruction has done.
	/// </summary>
	/// <param name="instruction">The instruction.</param>
	/// <param name="state">The state behind it. If a branch follows, the state on the way that goes on.</param>
	/// <param name="isThrow">Whether the instruction itself throws an exception and ends the block.</param>
	public void End(NativeInstruction instruction, NativeState state, bool isThrow = false)
	{
		bool hasThrown = CountThrowing() > throwCount || isThrow;
		if (hasThrown && before is not null && recorder.Effects.Count > count && !recorder.Effects[count].CanThrow)
		{
			FindNewVariables(instruction, state);
		}
		if (hasThrown)
		{
			if (before is null)
			{
				// No code of the runtime runs if a division fails. The program ends, and no handler gets anything.
				bool isDivision = recorder.Effects[^1] is { Kind: EffectKind.ThrowIf, Exception: RuntimeException.DivideByZero or RuntimeException.Overflow };
				throw new StubException(isDivision ? StubReason.UnprovenDivision : StubReason.ExceptionHandler, "check without a call");
			}
			if (instruction.FlowControl is FlowControl.Call or FlowControl.IndirectCall)
			{
				Add(instruction, KeepCommon(before, state));
			}
			else if (context.Graph.ThrowSites.Count > 0)
			{
				foreach (ThrowSite site in context.Graph.ThrowSites)
				{
					Add(site.Call, site.State.Clone());
				}
			}
			else if (instruction.FlowControl is FlowControl.UnconditionalBranch or FlowControl.IndirectBranch)
			{
				// The frame is gone when another function runs in place of this one.
				Fix(null);
			}
			else
			{
				throw new StubException(StubReason.ExceptionHandler, "check without a call");
			}
			isThrowOpen = true;
			lastThrow = null;
		}
		if (hasThrown || recorder.Effects.Count > count)
		{
			isEndOpen = true;
		}
	}

	/// <summary>
	/// Checks the end of the block. What comes behind the last effect that can throw is no longer in the <c>try</c> block.
	/// </summary>
	public void Finish()
	{
		if (handler is null || lastThrow is not { } address || recorder.Effects.Count == 0 || recorder.Effects[^1].CanThrow)
		{
			return;
		}
		int last = recorder.Effects.Count - 1;
		while (last > 0 && !recorder.Effects[last].CanThrow)
		{
			last--;
		}
		// A check has no statement of its own in the source. It is a part of the access behind it, which has to stay in the block, too.
		if (FindChecked(recorder.Effects[last]) is { } reference)
		{
			for (int i = last + 1; i < recorder.Effects.Count; i++)
			{
				if (recorder.Effects[i].Arguments.Any(a => TermSearch.Mentions(a, reference)))
				{
					// One instruction can store all fields of a structure.
					long origin = recorder.Effects[i].Origin;
					if (recorder.Effects.Skip(i).All(e => e.Origin == origin))
					{
						return;
					}
					throw new SeparationException((ulong)origin) { IsBehind = true };
				}
			}
		}
		throw new SeparationException(address);
	}

	/// <summary>
	/// The object whose use needs a check, or null if the effect is something else.
	/// </summary>
	private static Term? FindChecked(Effect effect)
	{
		return effect.Kind switch
		{
			EffectKind.NullCheck => effect.Arguments[0],
			EffectKind.ThrowIf => FindArray(effect.Arguments[0], []),
			_ => null,
		};
	}

	/// <summary>
	/// The first array whose length a condition compares, or null.
	/// </summary>
	private static Term? FindArray(Term condition, HashSet<Term> visited)
	{
		return condition.Kind is TermKind.ArrayLength ? condition.Arguments[0] : condition.Arguments.Where(visited.Add).Select(a => FindArray(a, visited)).FirstOrDefault(a => a is not null);
	}

	private int CountThrowing()
	{
		int result = 0;
		foreach (Effect effect in recorder.Effects)
		{
			if (effect.CanThrow)
			{
				result++;
			}
		}
		return result;
	}

	/// <summary>
	/// Adds the way from a call to its handler.
	/// </summary>
	/// <param name="call">The call.</param>
	/// <param name="state">What is left of the state when the call throws.</param>
	private void Add(NativeInstruction call, NativeState state)
	{
		NativeHandler? found = null;
		NativeInstruction outer = context.Graph.FindOuterCall(call);
		// The frame is gone when another function runs in place of this one.
		if (call.FlowControl is not (FlowControl.UnconditionalBranch or FlowControl.IndirectBranch) && !handlers.TryFind(outer, out found))
		{
			throw new StubException(StubReason.ExceptionHandler, "call with an unknown handler");
		}
		Fix(found);
		if (found is null)
		{
			return;
		}
		if (outer != call)
		{
			// The function whose code is here has saved registers of the method, and the runtime of C++ brings them back.
			foreach (NativeRegister register in state.Registers.All)
			{
				state.Forget(register);
			}
			context.HandlerFrames.LeaveFunction(state, outer.IP, handlers.SeparateFrame);
		}
		if (handlers.FindSeparate(outer.IP) is { } current)
		{
			context.HandlerFrames.Unwind(state, current);
		}
		context.Services.Clobber(terms, state, 0);
		context.HandlerFrames.Enter(state, found);
		ways.Add(new HandlerWay(createEdge(found.Address, state, terms.Memory(block, FirstEpoch + ways.Count)), lastEnd));
	}

	/// <summary>
	/// Makes sure that the places whose addresses a call gets are already variables when a <c>try</c> block starts.
	/// </summary>
	private void FindNewVariables(NativeInstruction instruction, NativeState state)
	{
		ImmutableArray<StackVariable> variables = [.. state.Frame.Variables.Where(v => !before!.Frame.Variables.Contains(v))];
		bool isWanted = variables.Any(v => context.WantedVariables.Contains(new WantedVariable(instruction.IP, v)));
		if (!variables.IsEmpty && !isWanted && handlers.TryFind(context.Graph.FindOuterCall(instruction), out NativeHandler? found) && found is not null)
		{
			throw new SeparationException(instruction.IP, variables);
		}
	}

	/// <summary>
	/// Makes sure that the block has only one handler.
	/// </summary>
	private void Fix(NativeHandler? found)
	{
		if (isFixed && found != handler)
		{
			throw new SeparationException((handler is null ? lastEnd : lastThrow) ?? throw new StubException(StubReason.ExceptionHandler, "instruction with two handlers"));
		}
		if (!isFixed && found is not null && lastEnd is { } address)
		{
			// Stores before the first effect that can throw are not in the block.
			throw new SeparationException(address);
		}
		isFixed = true;
		handler = found;
		recorder.HasHandler = found is not null;
	}

	/// <summary>
	/// What a call that throws leaves behind: everything that it neither uses nor returns.
	/// </summary>
	private NativeState KeepCommon(NativeState before, NativeState after)
	{
		NativeState result = after.Clone();
		foreach (NativeRegister register in result.Registers.All)
		{
			if (result.HasSameValue(before, register))
			{
				continue;
			}
			Term left = result.Read(register);
			Term old = before.Read(register);
			if (context.Services.Convention.IsLowerHalfPreserved(register) && terms.Truncate(left, left.Width / 2) == terms.Truncate(old, old.Width / 2))
			{
				result.ForgetUpperHalf(register);
			}
			else
			{
				result.Forget(register);
			}
		}
		result.Frame.KeepCommon(before.Frame);
		return result;
	}
}
