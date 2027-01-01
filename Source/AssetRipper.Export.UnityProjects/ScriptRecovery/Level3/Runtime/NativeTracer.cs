using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Follows a small native function of the runtime along all paths, to see what it does with its arguments.
/// </summary>
/// <remarks>
/// <para>
/// This is not the lifter: nothing here ends up in generated code. It only has to be right about what it claims, so an instruction
/// it does not know gives undefined values, and a loop or a function with many branches gives unknown paths. A proof that
/// needs such a value then fails.
/// </para>
/// <para>
/// A jump to a function that the caller asks about counts as a call, because compilers turn a call at the end into a jump. All other
/// jumps are followed, which has the same meaning.
/// </para>
/// </remarks>
internal sealed class NativeTracer
{
	private const int MaximumPaths = 64;
	private const int MaximumRuns = 300;

	/// <summary>
	/// The number of instructions up to which it is worth looking at the registers that a function changes.
	/// </summary>
	private const int MaximumSmallFunction = 8;

	private readonly CodeRunReader code;
	private readonly IImageSymbols symbols;
	private readonly NoReturnAnalysis returns;
	private readonly NativePlatform platform;

	/// <summary>
	/// The registers that pass integers and pointers, in order.
	/// </summary>
	public ImmutableArray<NativeRegister> ArgumentRegisters { get; }

	public NativeTracer(CodeRunReader code, IImageSymbols symbols, NoReturnAnalysis returns, NativePlatform platform)
	{
		this.code = code;
		this.symbols = symbols;
		this.returns = returns;
		this.platform = platform;
		ArgumentRegisters = platform switch
		{
			NativePlatform.Windows => [Register.RCX, Register.RDX, Register.R8, Register.R9],
			NativePlatform.SystemV => [Register.RDI, Register.RSI, Register.RDX, Register.RCX, Register.R8, Register.R9],
			_ => [.. Enumerable.Range(0, 8).Select(NativeRegister.General)],
		};
	}

	/// <summary>
	/// Follows a function.
	/// </summary>
	/// <param name="address">The address of the function.</param>
	/// <param name="isFunction">Whether a jump to an address counts as a call.</param>
	/// <param name="filter">Which paths are of interest, or null for all of them. If one is not, the result has no paths at all.</param>
	/// <param name="maximumPaths">The number of paths above which the function is not of interest.</param>
	/// <param name="factory">The factory for the terms, or null for a new one. Terms of two functions can only be compared if they are of the same one.</param>
	/// <param name="isEnough">Whether nobody needs to know what comes after the start of a path, or null to follow each one to its end.</param>
	public NativeFunctionTrace Trace(ulong address, Func<ulong, bool> isFunction, TraceFilter? filter = null, int maximumPaths = MaximumPaths, TermFactory? factory = null, TraceFilter? isEnough = null)
	{
		TermFactory terms = factory ?? new(EngineLimits.Default);
		ImmutableArray<NativePath>.Builder paths = ImmutableArray.CreateBuilder<NativePath>();
		Stack<TraceState> pending = new([new TraceState(terms, address, platform, code.Image)]);
		int runs = 0;
		try
		{
			while (pending.TryPop(out TraceState? state))
			{
				bool isPossible = filter is null || filter(CollectionsMarshal.AsSpan(state.Events), null);
				if (!isPossible || paths.Count + pending.Count >= maximumPaths || ++runs > MaximumRuns)
				{
					return new NativeFunctionTrace(terms, []);
				}
				if (isEnough is not null && isEnough(CollectionsMarshal.AsSpan(state.Events), null))
				{
					paths.Add(state.Finish(NativePathEnd.Unknown));
					continue;
				}
				if (Follow(state, isFunction, pending) is { } path)
				{
					if (filter is not null && !filter(path.Events.AsSpan(), path.End))
					{
						return new NativeFunctionTrace(terms, []);
					}
					paths.Add(path);
				}
			}
		}
		catch (StubException)
		{
			// The function computes values that are too large to handle.
			return new NativeFunctionTrace(terms, []);
		}
		return new NativeFunctionTrace(terms, paths.ToImmutable());
	}

	/// <summary>
	/// The first call of a function, or null if anything can branch before it.
	/// </summary>
	public NativeCall? FindFirstCall(ulong address)
	{
		CodeRun run = code.Read(address);
		if (run.End is not CodeRunEnd.Call)
		{
			return null;
		}
		TraceState state = new(new TermFactory(EngineLimits.Default), address, platform);
		try
		{
			for (int i = 0; i < run.Instructions.Length - 1; i++)
			{
				NativeTraceSemantics.Execute(state, run.Instructions[i]);
			}
		}
		catch (StubException)
		{
			return null;
		}
		Call(state, run.Last.NearBranchTarget, null);
		return state.Events.OfType<NativeCall>().First();
	}

	/// <summary>
	/// Follows the next run of a path. Returns the path if it ends there.
	/// </summary>
	private NativePath? Follow(TraceState state, Func<ulong, bool> isFunction, Stack<TraceState> pending)
	{
		if (!state.Visited.Add(state.Position))
		{
			return state.Finish(NativePathEnd.Unknown);
		}
		CodeRun run = code.Read(state.Position);
		int ordinary = run.End is CodeRunEnd.Continues or CodeRunEnd.Unreadable ? run.Instructions.Length : run.Instructions.Length - 1;
		for (int i = 0; i < ordinary; i++)
		{
			NativeTraceSemantics.Execute(state, run.Instructions[i]);
		}
		state.Position = run.Next;
		switch (run.End)
		{
			case CodeRunEnd.Continues:
				pending.Push(state);
				return null;
			case CodeRunEnd.Return:
				return state.Finish(state.IsStackBalanced ? NativePathEnd.Returns : NativePathEnd.Unknown);
			case CodeRunEnd.Trap:
				return state.Finish(NativePathEnd.NeverReturns);
			case CodeRunEnd.Jump:
				return Jump(state, run.Last.NearBranchTarget, isFunction, pending);
			case CodeRunEnd.ConditionalJump:
				Term condition = NativeTraceSemantics.GetCondition(state, run.Last);
				return Branch(state, condition, run.Last.NearBranchTarget, isFunction, pending);
			case CodeRunEnd.Call:
				ulong target = run.Last.NearBranchTarget;
				if (TryReadAtomically(state, target))
				{
					return Continue(state, false, pending);
				}
				Call(state, target, null);
				return Continue(state, returns.NeverReturns(target), pending);
			case CodeRunEnd.CallThroughPointer:
				ulong pointer = run.Pointer;
				Call(state, pointer, symbols.FindImport(pointer));
				return Continue(state, returns.NeverReturnsThroughPointer(pointer), pending);
			case CodeRunEnd.ComputedCall:
				Call(state, 0, null);
				return Continue(state, false, pending);
			case CodeRunEnd.JumpThroughPointer when state.IsStackBalanced && symbols.FindImport(run.Pointer) is { } name:
				Call(state, run.Pointer, name);
				return state.Finish(returns.NeverReturnsThroughPointer(run.Pointer) ? NativePathEnd.NeverReturns : NativePathEnd.Returns);
			default:
				return state.Finish(NativePathEnd.Unknown);
		}
	}

	private static NativePath? Continue(TraceState state, bool neverReturns, Stack<TraceState> pending)
	{
		if (neverReturns)
		{
			return state.Finish(NativePathEnd.NeverReturns);
		}
		pending.Push(state);
		return null;
	}

	private NativePath? Jump(TraceState state, ulong target, Func<ulong, bool> isFunction, Stack<TraceState> pending)
	{
		if (state.IsStackBalanced && isFunction(target))
		{
			Call(state, target, null);
			return state.Finish(returns.NeverReturns(target) ? NativePathEnd.NeverReturns : NativePathEnd.Returns);
		}
		state.Position = target;
		pending.Push(state);
		return null;
	}

	private NativePath? Branch(TraceState state, Term condition, ulong target, Func<ulong, bool> isFunction, Stack<TraceState> pending)
	{
		if (condition.IsConstant)
		{
			if (!condition.IsZero)
			{
				return Jump(state, target, isFunction, pending);
			}
			pending.Push(state);
			return null;
		}
		TraceState taken = state.Clone();
		taken.Events.Add(new NativeCondition(condition));
		state.Events.Add(new NativeCondition(state.Terms.Not(condition)));
		pending.Push(state);
		// The state goes on the stack in any case, so that a path is lost neither here nor there.
		return Jump(taken, target, isFunction, pending);
	}

	/// <summary>
	/// Combines zero with a number in memory, which is a way to read it.
	/// </summary>
	/// <returns>Whether the called function does that.</returns>
	private bool TryReadAtomically(TraceState state, ulong target)
	{
		if (platform is not NativePlatform.Arm64 || Arm64AtomicFunctions.FindSize(code, target) is not { } size || !state.Terms.Truncate(state.Get(ArgumentRegisters[0]), size * 8).IsZero)
		{
			return false;
		}
		Term value = state.Load(state.Get(ArgumentRegisters[1]), size);
		state.LeaveForCall([]);
		state.Set(state.Registers.Result, state.Terms.ZeroExtend(value, 64));
		return true;
	}

	private void Call(TraceState state, ulong target, string? name)
	{
		ImmutableArray<Term> arguments = [.. ArgumentRegisters.Select(state.Get)];
		Term result = state.Terms.Runtime(new CallOutcome(state.Events.Count), 64);
		// An argument that the function has put there is worth keeping. Anything else can as well be the result of the call.
		Term previous = state.Get(state.Registers.Result);
		bool isArgument = ArgumentRegisters.Any(r => NativeFunctionTrace.IsEntry(previous, r));
		Term? kept = isArgument && name is null && target != 0 && KeepsResultRegister(target) ? previous : null;
		Term? buffer = state.Registers.ResultBuffer is { } register && state.Get(register) is { } place && place.Contains(TermContents.StackAddress) ? place : null;
		bool? isBufferRead = buffer is null || target == 0 || name is not null ? null : Reads(target, state.Registers.ResultBuffer!.Value);
		state.Events.Add(new NativeCall(target, name, arguments, result, isBufferRead is true ? buffer : null, state.FindOwn(arguments[0])));
		// The function can also change what is at an address that is there only by chance, unless it certainly does not look at the register.
		state.LeaveForCall(buffer is null || isBufferRead is false ? arguments : arguments.Add(buffer));
		state.Set(state.Registers.Result, kept ?? result);
	}

	/// <summary>
	/// Whether an ARM64 function reads a register with the value that its caller has left there, or null if that is not certain.
	/// </summary>
	private bool? Reads(ulong address, NativeRegister register)
	{
		CodeRun run = code.Read(address);
		foreach (NativeInstruction instruction in run.Instructions)
		{
			if (instruction is not Arm64Instruction arm64 || instruction.HasTarget || Arm64Registers.FindRead(arm64.Value) is not { } read)
			{
				return null;
			}
			if (read.Contains(register.Index))
			{
				return true;
			}
			if (instruction.Writes(register))
			{
				return false;
			}
		}
		return run.End is CodeRunEnd.Return ? false : null;
	}

	/// <summary>
	/// Whether a function certainly does not change the register for return values.
	/// </summary>
	/// <remarks>
	/// The compiler of a whole binary knows what its functions do. It leaves a value in that register over the call of a function that
	/// returns nothing and does not use it. On ARM64 the register is also that of the first argument, so nothing like that can be seen.
	/// </remarks>
	private bool KeepsResultRegister(ulong address)
	{
		if (code.Read(address) is not { End: CodeRunEnd.Return, Instructions.Length: <= MaximumSmallFunction } run)
		{
			return false;
		}
		InstructionInfoFactory factory = new();
		foreach (NativeInstruction instruction in run.Instructions)
		{
			if (instruction is not X86Instruction x86)
			{
				return false;
			}
			foreach (UsedRegister register in factory.GetInfo(x86.Value).GetUsedRegisters())
			{
				if (register.Register.GetFullRegister() is Register.RAX && register.Access is not (OpAccess.Read or OpAccess.CondRead or OpAccess.NoMemAccess))
				{
					return false;
				}
			}
		}
		return true;
	}
}
