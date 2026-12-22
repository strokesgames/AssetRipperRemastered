using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code that runs only the first time and does work of the runtime: loading metadata, or running a static constructor.
/// </summary>
/// <remarks>
/// <para>
/// The method continues at the same place whether the code runs or not, so it does not need a branch in the meaning of the method.
/// That is only right if the code does nothing else. It is therefore executed like any other code, but in a memory in which every
/// other effect is refused. Registers and stack slots that it leaves different are undefined afterwards.
/// </para>
/// </remarks>
internal sealed class RuntimeRegion : INativeMemory
{
	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly ControlFlowGraph graph;
	private readonly ManagedMemory memory;
	private readonly EffectRecorder recorder;
	private readonly ulong flag;
	private readonly ManagedType? type;
	private bool isFlagSet;
	private bool isDone;

	private RuntimeRegion(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, EffectRecorder recorder, ulong flag, ManagedType? type)
	{
		this.services = services;
		this.terms = terms;
		this.graph = graph;
		this.memory = memory;
		this.recorder = recorder;
		this.flag = flag;
		this.type = type;
	}

	/// <summary>
	/// Code that loads metadata slots and then sets a global variable, so that it does not run again.
	/// </summary>
	public static RuntimeRegion LoadMetadata(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, EffectRecorder recorder, ulong flag)
	{
		return new RuntimeRegion(services, terms, graph, memory, recorder, flag, null);
	}

	/// <summary>
	/// Code that runs the static constructor of a class.
	/// </summary>
	public static RuntimeRegion InitializeClass(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, EffectRecorder recorder, ManagedType type)
	{
		return new RuntimeRegion(services, terms, graph, memory, recorder, 0, type);
	}

	/// <summary>
	/// Executes the code.
	/// </summary>
	/// <param name="state">The state before it, which is also the state if it does not run. It is not changed.</param>
	/// <param name="start">Where the code starts.</param>
	/// <param name="end">Where the method continues in both cases.</param>
	/// <returns>The state where the method continues.</returns>
	/// <exception cref="StubException">The code does anything else, or does not end there.</exception>
	public NativeState Run(NativeState state, ulong start, ulong end)
	{
		NativeState inner = state.Clone();
		HashSet<ulong> visited = [];
		ulong address = start;
		while (address != end)
		{
			if (!visited.Add(address))
			{
				throw Refuse("a loop");
			}
			NativeBlock block = graph.GetBlock(address);
			address = block.End;
			foreach (Instruction instruction in block.Instructions)
			{
				switch (instruction.FlowControl)
				{
					case FlowControl.Next when MemoryBarriers.Contains(instruction):
						if (type is not null)
						{
							throw Refuse("a memory barrier");
						}
						break;
					case FlowControl.Next:
						X86Semantics.Execute(terms, inner, this, instruction);
						break;
					case FlowControl.Call when instruction.Op0Kind is OpKind.NearBranch64:
						Call(inner, instruction);
						break;
					case FlowControl.UnconditionalBranch when graph.TryGetInnerTarget(instruction, out ulong target):
						address = target;
						break;
					default:
						throw Refuse(instruction.Mnemonic.ToString());
				}
			}
		}
		if (!isDone || (type is null && !isFlagSet))
		{
			throw Refuse("nothing");
		}
		return NativeState.Merge(state, inner);
	}

	public Term Load(NativeState state, ulong origin, Term address, int width)
	{
		return memory.Load(state, origin, address, width);
	}

	public void Store(NativeState state, ulong origin, Term address, Term value)
	{
		if (NativeState.GetStackOffset(address) is { } offset)
		{
			state.Frame.Store(offset, value);
		}
		else if (type is null && RuntimeValue.GetImageAddress(address) == flag && value is { IsConstant: true, IsZero: false })
		{
			isFlagSet = true;
		}
		else
		{
			throw Refuse("a store");
		}
	}

	private void Call(NativeState state, in Instruction instruction)
	{
		HelperRole? role = services.Helpers.Find(instruction.NearBranchTarget)?.Role;
		Term argument = services.GetHelperArgument(state, 0);
		switch (role)
		{
			case HelperRole.InitializeMetadata when type is null:
				memory.MarkLoaded(argument);
				break;
			case HelperRole.InitializeMethodMetadata when type is null:
				memory.MarkEverythingLoaded();
				break;
			case HelperRole.InitializeClass when type is not null && argument.Kind is TermKind.TypeHandle && argument.Tag == type:
				recorder.InitializeClass((long)instruction.IP, type);
				break;
			default:
				throw Refuse("a call");
		}
		isDone = true;
		services.Clobber(terms, state, 0);
	}

	private StubException Refuse(string found)
	{
		return new StubException(StubReason.ControlFlow, $"{(type is null ? "metadata guard" : "class initialization")} with {found}");
	}
}
