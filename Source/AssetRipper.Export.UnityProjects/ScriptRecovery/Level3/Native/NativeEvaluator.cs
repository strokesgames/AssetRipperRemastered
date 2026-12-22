using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Follows the machine code of one method from its entry to its end and records what it does.
/// </summary>
/// <remarks>
/// Methods without branches of their own are supported, so there is one way through the code once <see cref="IdiomPass"/> has resolved
/// the branches that the runtime needs. Every instruction on the way is executed. One that is not understood ends the attempt.
/// </remarks>
internal sealed class NativeEvaluator
{
	private readonly LifterServices services;
	private readonly SilentDivisions silentDivisions;
	private readonly TermFactory terms;
	private readonly ManagedMethod method;
	private readonly ControlFlowGraph graph;
	private readonly MethodEntry entry;
	private readonly EffectRecorder recorder;
	private readonly ManagedMemory memory;
	private readonly IdiomPass idioms;
	private NativeState state;
	private bool hasUnprovenDivision;
	private int silentCallCount;

	/// <summary>
	/// The number of guards on the way after which the method has two copies of its rest.
	/// </summary>
	public int SplitCount => idioms.SplitCount;

	/// <summary>
	/// Prepares a method.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="writeBarriers">The write barriers of which the method may contain copies.</param>
	/// <param name="silentDivisions">The methods that can fail although their callers do not expect it.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="method">The method.</param>
	/// <param name="graph">Its code.</param>
	/// <param name="decisions">Which way to go at the first guards that <see cref="SplitCount"/> counts. The others are skipped.</param>
	public NativeEvaluator(LifterServices services, ImmutableArray<WriteBarrierCode> writeBarriers, SilentDivisions silentDivisions, TermFactory terms, ManagedMethod method, ControlFlowGraph graph, ImmutableArray<bool> decisions)
	{
		this.services = services;
		this.silentDivisions = silentDivisions;
		this.terms = terms;
		this.method = method;
		this.graph = graph;
		entry = new MethodEntry(method, services.Convention, terms);
		recorder = new EffectRecorder(terms, 0, EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method));
		memory = new ManagedMemory(services, terms, recorder);
		idioms = new IdiomPass(services, writeBarriers, terms, graph, memory, recorder, decisions);
		state = entry.CreateState();
	}

	/// <summary>
	/// Lifts the method to its only block.
	/// </summary>
	/// <exception cref="StubException">Something is not understood or not enabled.</exception>
	public LiftedBlock Run()
	{
		HashSet<ulong> visited = [];
		ulong address = graph.Address;
		BlockExit? exit = null;
		while (exit is null)
		{
			if (!visited.Add(address))
			{
				throw new StubException(StubReason.Loop);
			}
			NativeBlock block = graph.GetBlock(address);
			foreach (Instruction instruction in block.Instructions)
			{
				Execute(instruction);
			}
			address = Leave(block, out exit);
		}
		if (hasUnprovenDivision && recorder.Effects.Count(e => e.Kind is not EffectKind.ThrowIf) > silentCallCount)
		{
			throw new StubException(StubReason.UnprovenDivision, "the order of the exception and other effects is not known");
		}
		return new LiftedBlock(0, graph.Address, [], EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method), [.. recorder.Effects], exit);
	}

	/// <summary>
	/// Executes an instruction, unless it is a jump or a return.
	/// </summary>
	private void Execute(in Instruction instruction)
	{
		switch (instruction.FlowControl)
		{
			case FlowControl.Next when MemoryBarriers.Contains(state, instruction):
				recorder.MemoryBarrier((long)instruction.IP);
				state.Flags = NativeFlags.CreateUndefined(terms);
				break;
			case FlowControl.Next when instruction.Mnemonic is Mnemonic.Div or Mnemonic.Idiv:
				Divide(instruction);
				break;
			case FlowControl.Next:
				X86Semantics.Execute(terms, state, memory, instruction);
				break;
			case FlowControl.Call when instruction.Op0Kind is OpKind.NearBranch64:
				Call(instruction, false);
				break;
			case FlowControl.Call or FlowControl.IndirectCall:
				throw RefuseIndirect(instruction, StubReason.VirtualCall);
			case FlowControl.Interrupt or FlowControl.Exception or FlowControl.XbeginXabortXend:
				throw new StubException(StubReason.ControlFlow, instruction.Mnemonic.ToString());
		}
	}

	/// <summary>
	/// Follows the end of a block.
	/// </summary>
	/// <param name="block">The block.</param>
	/// <param name="exit">How the method ends, or null if it goes on.</param>
	/// <returns>The address where the method goes on.</returns>
	private ulong Leave(NativeBlock block, out BlockExit? exit)
	{
		exit = null;
		Instruction last = block.Last;
		switch (last.FlowControl)
		{
			case FlowControl.ConditionalBranch:
				(ulong next, state) = idioms.Resolve(state, last);
				return next;
			case FlowControl.UnconditionalBranch when graph.TryGetInnerTarget(last, out ulong target):
				return target;
			case FlowControl.UnconditionalBranch when last.Op0Kind is OpKind.NearBranch64:
				// The callee returns to the caller of this method, which is a call and a return.
				entry.CheckRestored(state);
				Call(last, true);
				exit = Return();
				return 0;
			// Some returns have the size of the arguments to remove, which is zero in both calling conventions.
			case FlowControl.Return when last.OpCount == 0 || last.GetImmediate(0) == 0:
				entry.CheckRestored(state);
				exit = Return();
				return 0;
			case FlowControl.IndirectBranch:
				throw RefuseIndirect(last, StubReason.JumpTable);
			case FlowControl.Next or FlowControl.Call:
				return block.End;
			default:
				throw new StubException(StubReason.UnsupportedInstruction, last.Mnemonic.ToString());
		}
	}

	/// <summary>
	/// Divides two integers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The compilers assume that a division never fails, whatever the processor does. They move it across other effects, and they
	/// remove code that would only run if it failed: Clang removes every handler around it, and MSVC keeps a <c>catch</c> but removes
	/// a <c>finally</c>. The unwind information then knows nothing of it.
	/// </para>
	/// <para>
	/// So a division that can fail is only trusted if there is nothing it could have been moved across, and with Clang not at all.
	/// </para>
	/// </remarks>
	private void Divide(in Instruction instruction)
	{
		NativeDivision division = X86DivisionSemantics.Execute(new InstructionContext(terms, state, memory, instruction));
		Term isByZero = division.IsByZero(terms);
		Term isOverflow = division.IsOverflow(terms);
		ValueRules.CheckExpressible(isByZero);
		ValueRules.CheckExpressible(isOverflow);
		if (!IsImpossible(isByZero) || !IsImpossible(isOverflow))
		{
			AddUnprovenDivision(null);
		}
		recorder.ThrowIf((long)instruction.IP, isByZero, RuntimeException.DivideByZero);
		recorder.ThrowIf((long)instruction.IP, isOverflow, RuntimeException.Overflow);
	}

	/// <summary>
	/// Notes that the method can fail at a place where its compiler did not expect it.
	/// </summary>
	private void AddUnprovenDivision(string? detail)
	{
		if (services.Image.Platform is NativePlatform.SystemV)
		{
			throw new StubException(StubReason.UnprovenDivision, detail);
		}
		hasUnprovenDivision = true;
	}

	private bool IsImpossible(Term condition)
	{
		return condition.IsZero || recorder.RefutedConditions.Contains(condition);
	}

	/// <summary>
	/// Refuses a jump or call whose target is computed, after finding out as much as possible about the target.
	/// </summary>
	private StubException RefuseIndirect(in Instruction instruction, StubReason reason)
	{
		Term target = new InstructionContext(terms, state, memory, instruction).Read(0);
		if (target.Contains(TermContents.RuntimeValue) && ValueRules.FindRuntimeValue(target) is { Kind: RuntimeValueKind.GlobalVariable })
		{
			return new StubException(StubReason.UnknownNativeFunction, "function pointer in a global variable");
		}
		// A delegate keeps the address of its method in a field.
		return new StubException(target.Kind is TermKind.Load ? StubReason.VirtualCall : reason);
	}

	private void Call(in Instruction instruction, bool isTailCall)
	{
		ulong target = instruction.NearBranchTarget;
		long origin = (long)instruction.IP;
		if (services.Helpers.Find(target) is { } helper)
		{
			CallHelper(origin, helper);
			return;
		}
		if (services.Methods.GetOwners(target).IsEmpty)
		{
			throw new StubException(StubReason.UnknownNativeFunction, $"0x{target:x}");
		}
		if (silentDivisions.Contains(target))
		{
			// The same holds for a call that can only fail with a division.
			AddUnprovenDivision("in a called method");
			silentCallCount++;
		}
		int calleeStackPointer = state.GetStackPointer() - (isTailCall ? 0 : StackFrame.ReturnAddressSize);
		CallArguments arguments = new(terms, state, services.Types, calleeStackPointer);
		CalleeResolution callee = services.Resolver.Resolve(new CallSite(method, origin, target, arguments));
		for (int i = 0; i < callee.Arguments.Length; i++)
		{
			ValueRules.Check(callee.Arguments[i], callee.Method.ArgumentTypes[i]);
		}
		ManagedType returnType = callee.Method.ReturnType;
		ValueRules.CheckSupported(returnType);
		MethodPlacement placement = services.Convention.GetPlacement(callee.Method);
		Term? result = recorder.Call(origin, callee.Method, callee.Arguments, callee.Evidence);
		services.Clobber(terms, state, isTailCall ? 0 : MethodEntry.GetArgumentSize(services.Convention, placement));
		if (result is not null)
		{
			state.WriteLow(placement.ReturnPieces[0].Location.Register, result);
		}
	}

	/// <summary>
	/// Calls a function of the runtime.
	/// </summary>
	private void CallHelper(long origin, RuntimeHelper helper)
	{
		Term argument = services.GetHelperArgument(state, 0);
		Term? result = null;
		switch (helper.Role)
		{
			case HelperRole.InitializeMetadata:
				// One of the variants returns the handle. Nobody reads the register after the other one.
				result = memory.MarkLoaded(argument);
				break;
			case HelperRole.InitializeMethodMetadata:
				memory.MarkEverythingLoaded();
				break;
			case HelperRole.InitializeClass:
				recorder.InitializeClass(origin, GetClass(argument));
				break;
			case HelperRole.AllocateObject:
				ManagedType type = GetClass(argument);
				result = type.Kind is ManagedTypeKind.Reference ? recorder.Allocate(origin, type) : throw new StubException(StubReason.Boxing);
				break;
			case HelperRole.CheckNull:
				ValueRules.CheckExpressible(argument);
				recorder.CheckNotNull(origin, argument.IsReference ? argument : throw new StubException(StubReason.NotExpressible, "null check of a number"));
				break;
			case HelperRole.MemoryBarrier:
				recorder.MemoryBarrier(origin);
				break;
			case HelperRole.WriteBarrier:
				// Some variants take the address first, others the object that contains it.
				if (!memory.CanHaveBarrier(argument) && !memory.CanHaveBarrier(services.GetHelperArgument(state, 1)))
				{
					throw new StubException(StubReason.UnknownNativeFunction, "write barrier without a store");
				}
				break;
			case HelperRole.ProbeStack:
				state.Flags = NativeFlags.CreateUndefined(terms);
				return;
			default:
				throw Refuse(helper.Role);
		}
		services.Clobber(terms, state, 0);
		if (result is not null)
		{
			state.Write(Register.RAX, result);
		}
	}

	private static ManagedType GetClass(Term argument)
	{
		ValueRules.CheckExpressible(argument);
		return argument is { Kind: TermKind.TypeHandle, Tag: ManagedType type } ? type : throw new StubException(StubReason.NotExpressible, "class that is not constant");
	}

	private static StubException Refuse(HelperRole role)
	{
		return role switch
		{
			HelperRole.AllocateArray => new StubException(StubReason.ArrayAccess),
			HelperRole.Box or HelperRole.Unbox => new StubException(StubReason.Boxing),
			HelperRole.IsInstance or HelperRole.CastClass => new StubException(StubReason.TypeTest),
			HelperRole.FindInterfaceMethod => new StubException(StubReason.VirtualCall),
			HelperRole.FillMemory or HelperRole.CopyMemory => new StubException(StubReason.StructValue, role.ToString()),
			_ when ThrowBlocks.IsThrow(role) => new StubException(StubReason.Throw),
			_ => new StubException(StubReason.UnknownNativeFunction, role.ToString()),
		};
	}

	/// <summary>
	/// Returns the value in the return register, cut down to the return type.
	/// </summary>
	private BlockExit Return()
	{
		if (method.ReturnType.Kind is ManagedTypeKind.Void)
		{
			return BlockExit.Return(null);
		}
		ImmutableArray<PlacedPiece> pieces = entry.Placement.ReturnPieces;
		Term value = terms.Truncate(state.Read(pieces[0].Location.Register), method.ReturnType.Width);
		ValueRules.Check(value, method.ReturnType);
		return BlockExit.Return(value);
	}
}
