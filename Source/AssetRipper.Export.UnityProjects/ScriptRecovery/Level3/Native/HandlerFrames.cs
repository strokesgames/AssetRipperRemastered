using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The registers and the stack when a handler starts, and where the runtime of C++ keeps the exception.
/// </summary>
/// <remarks>
/// <para>
/// The runtime restores the registers that a function has to preserve, and the stack is as the call that threw has left it. Everything
/// else is lost.
/// </para>
/// <para>
/// The exception is in memory of the runtime. Nobody else changes it while the handler runs, so it is treated like memory that the
/// caller of the method has made for it: see <see cref="StackFrame.AddLentMemory"/>. All handlers can use the same place, because C++ code
/// does not look at an exception any more once it has ended its handler, and generated code ends it before anything else can throw.
/// </para>
/// </remarks>
internal sealed class HandlerFrames
{
	/// <summary>
	/// The numbers of the memory of the exception that was caught and of a new one. No method has that many arguments.
	/// </summary>
	private const int CaughtMemory = 300;
	private const int NewMemory = CaughtMemory + 1;
	private const int MemorySize = 128;

	/// <summary>
	/// The place of what was thrown behind the start of the memory, whose address the handler gets.
	/// </summary>
	private const int ValueOffset = 64;
	private const int WrapperSize = 8;

	/// <summary>
	/// The place that says whether the handler has got the exception already. The real runtime keeps that somewhere else.
	/// </summary>
	private const int StateOffset = 96;

	/// <summary>
	/// The distance between the frames of the method and of its handlers. The real one is not known, but nothing uses it.
	/// </summary>
	private const int FrameDistance = 0x1000000;

	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly MethodEntry entry;
	private readonly ExceptionWrappers wrappers;
	private readonly Dictionary<int, int> stackPointers = [];
	private readonly Dictionary<int, int> starts = [];
	private readonly Dictionary<ulong, (int StackPointer, int? Frame)> calls = [];
	private readonly Dictionary<int, int> places = [];

	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="entry">The start of the method.</param>
	public HandlerFrames(LifterServices services, TermFactory terms, MethodEntry entry)
	{
		this.services = services;
		this.terms = terms;
		this.entry = entry;
		wrappers = new ExceptionWrappers(services.Image);
	}

	/// <summary>
	/// Turns the state behind a call that has thrown into that at the start of the handler.
	/// </summary>
	/// <param name="state">The state, which is changed.</param>
	/// <param name="handler">The handler.</param>
	public void Enter(NativeState state, NativeHandler handler)
	{
		RegisterFile registers = state.Registers;
		if (handler.Frame is not { } frame)
		{
			state.Write(registers.Result, GetAddress(GetPlace(CaughtMemory)));
			state.Write(registers.HandlerSelector, terms.Constant(handler.Selector, 64));
			return;
		}
		int stackPointer = state.GetStackPointer();
		if (stackPointers.TryAdd(handler.Index, stackPointer) || stackPointers[handler.Index] == stackPointer)
		{
			// A method that has asked for more memory on the stack has moved its stack pointer. The tables count from where it was before,
			// which only the other register still says.
			int start = frame.FrameRegister is { } register
				? NativeState.GetStackOffset(state.Read(NativeRegister.General(register.Register))) - register.Offset ?? throw new StubException(StubReason.ExceptionHandler, "frame of unknown size")
				: stackPointer;
			if (!starts.TryAdd(handler.Index, start) && starts[handler.Index] != start)
			{
				throw new StubException(StubReason.ExceptionHandler, "frame that changes");
			}
			if (frame.CatchObject != 0)
			{
				state.Frame.Store(start + frame.CatchObject, GetAddress(GetPlace(CaughtMemory) + ValueOffset));
			}
			state.Write(registers.StackPointer, GetAddress(GetOwnStackPointer(handler, stackPointer)));
			state.Write(services.GetHelperRegister(1), GetAddress(start));
			return;
		}
		throw new StubException(StubReason.ExceptionHandler, "stack pointer that changes");
	}

	/// <summary>
	/// Remembers the stack pointer at a call that the code of the called function takes the place of.
	/// </summary>
	/// <param name="state">The state before the call.</param>
	/// <param name="call">The address of the call.</param>
	/// <param name="frame">A handler of the method, which says what other register the method uses for its frame, or null.</param>
	public void EnterFunction(NativeState state, ulong call, SeparateHandler? frame)
	{
		(int, int?) current = (state.GetStackPointer(), frame?.FrameRegister is { } register ? NativeState.GetStackOffset(state.Read(NativeRegister.General(register.Register))) : null);
		if (calls.TryAdd(call, current) || calls[call] == current)
		{
			return;
		}
		throw new StubException(StubReason.ExceptionHandler, "stack pointer that changes");
	}

	/// <summary>
	/// Brings back the stack pointer that the method had there, and the register that it uses for its frame.
	/// </summary>
	/// <param name="state">The state in the called function, which is changed.</param>
	/// <param name="call">The address of the call.</param>
	/// <param name="frame">The same as for <see cref="EnterFunction"/>.</param>
	public void LeaveFunction(NativeState state, ulong call, SeparateHandler? frame)
	{
		state.Write(state.Registers.StackPointer, GetAddress(calls[call].StackPointer));
		if (frame?.FrameRegister is { } register && calls[call].Frame is { } address)
		{
			state.Write(NativeRegister.General(register.Register), GetAddress(address));
		}
	}

	/// <summary>
	/// Goes back to the frame of the method, because an exception has ended the separate handler that threw it.
	/// </summary>
	/// <param name="state">The state in the handler, which is changed.</param>
	/// <param name="handler">The handler.</param>
	public void Unwind(NativeState state, NativeHandler handler)
	{
		// The registers have the values from the start of the handler again, but nobody has kept them, and compilers rely only on the one with
		// which they find the frame.
		foreach (NativeRegister register in state.Registers.All)
		{
			state.Forget(register);
		}
		state.Write(state.Registers.StackPointer, GetAddress(stackPointers[handler.Index]));
		if (handler.Frame!.FrameRegister is { } frame)
		{
			state.Write(NativeRegister.General(frame.Register), GetAddress(starts[handler.Index] + frame.Offset));
		}
	}

	/// <summary>
	/// Puts the exception where the handler finds it.
	/// </summary>
	public void SetException(NativeState state, Term exception)
	{
		int place = GetPlace(CaughtMemory);
		state.Frame.Initialize(place + ValueOffset, exception);
		state.Frame.Initialize(place + StateOffset, terms.Constant(0, 64));
	}

	/// <summary>
	/// Forgets the exception, because the handler has ended. If the handler has not got it yet, an earlier one ends, whose exception
	/// nobody can look at any more.
	/// </summary>
	public void EndHandler(NativeState state)
	{
		int place = GetPlace(CaughtMemory);
		if (state.Frame.Load(terms, place + StateOffset, WrapperSize) is not { IsZero: true })
		{
			state.Frame.Forget(place, MemorySize);
		}
	}

	/// <summary>
	/// Goes back to the method at the end of a separate handler.
	/// </summary>
	/// <param name="state">The state at the return, which is changed.</param>
	/// <param name="handler">The handler.</param>
	/// <returns>The address where the method goes on.</returns>
	public ulong Leave(NativeState state, NativeHandler handler)
	{
		SeparateHandler frame = handler.Frame!;
		int stackPointer = stackPointers[handler.Index];
		if (state.GetStackPointer() != GetOwnStackPointer(handler, stackPointer))
		{
			throw new StubException(StubReason.ExceptionHandler, "handler that does not restore the stack");
		}
		Term result = state.Read(state.Registers.Result);
		ulong? address = frame.HasNumbers && result.IsConstant && result.Value < (UInt128)frame.Continuations.Length ? frame.Continuations[(int)result.Value] : RuntimeValue.GetImageAddress(result) + frame.ExitDistance;
		foreach (NativeRegister register in state.Registers.All.Where(r => !services.Convention.IsPreserved(r)))
		{
			state.Forget(register);
		}
		state.Flags = NativeFlags.CreateUndefined(terms);
		state.Write(state.Registers.StackPointer, GetAddress(stackPointer));
		state.Frame.Forget(GetPlace(CaughtMemory), MemorySize);
		return address is { } next && frame.Continuations.Contains(next) ? next : throw new StubException(StubReason.ExceptionHandler, "unknown end of a handler");
	}

	/// <summary>
	/// The address of what was thrown, for the address that a handler got.
	/// </summary>
	/// <param name="state">The state, which is changed.</param>
	/// <param name="header">The address.</param>
	public Term GetValueAddress(NativeState state, Term header)
	{
		state.Frame.Initialize(GetPlace(CaughtMemory) + StateOffset, terms.Constant(1, 64));
		return NativeState.GetStackOffset(header) is { } offset && offset == GetPlace(CaughtMemory)
			? GetAddress(offset + ValueOffset)
			: throw new StubException(StubReason.ExceptionHandler, "handler for an unknown exception");
	}

	/// <summary>
	/// Makes room for a new exception wrapper and returns its address. There is never more than one that has not been thrown yet.
	/// </summary>
	/// <param name="state">The state, which is changed.</param>
	/// <param name="size">The size in bytes.</param>
	public Term Allocate(NativeState state, Term size)
	{
		if (!size.IsConstant || size.Value != WrapperSize)
		{
			throw new StubException(StubReason.ExceptionHandler, "native exception");
		}
		int place = GetPlace(NewMemory);
		state.Frame.Forget(place, MemorySize);
		return GetAddress(place);
	}

	/// <summary>
	/// The exception object in a wrapper that is thrown.
	/// </summary>
	/// <param name="state">The state before the call of the function that throws.</param>
	/// <param name="wrapper">The address of the wrapper.</param>
	/// <param name="description">The address of its type.</param>
	public Term GetThrown(NativeState state, Term wrapper, Term description)
	{
		return NativeState.GetStackOffset(wrapper) is { } offset && RuntimeValue.GetImageAddress(description) is { } type && wrappers.IsThrownWrapper(type)
			? state.Frame.Load(terms, offset, WrapperSize)
			: throw new StubException(StubReason.ExceptionHandler, "native exception");
	}

	private static int GetOwnStackPointer(NativeHandler handler, int stackPointer)
	{
		return stackPointer - FrameDistance * (handler.Index + 1);
	}

	private int GetPlace(int number)
	{
		if (!places.TryGetValue(number, out int place))
		{
			place = entry.AddLentMemory(number, MemorySize);
			places.Add(number, place);
		}
		return place;
	}

	private Term GetAddress(int offset)
	{
		return terms.Add(terms.StackPointer(), terms.SignedConstant(offset, 64));
	}
}
