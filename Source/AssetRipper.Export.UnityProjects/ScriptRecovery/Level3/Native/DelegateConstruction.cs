using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The constructor of a delegate, whose code the native compiler has put into a method.
/// </summary>
/// <remarks>
/// <para>
/// IL2CPP writes this constructor itself. It stores the method and the object, and then chooses the function that <c>Invoke</c> has to
/// call: whether the method is static, how many parameters it has and more decide about that. The source only says which method and which
/// object, so all of this code is one call of the constructor.
/// </para>
/// <para>
/// Only the runtime can answer the questions about the method, so both answers are followed. What is checked is that the code stores
/// nothing but what the constructor stores into the fields of the new delegate, that it calls nothing but functions that get the same
/// method, and that all ways lead to the same place. The one exception that the constructor throws itself, for a method of an object
/// that is null, belongs to the call too.
/// </para>
/// </remarks>
internal sealed class DelegateConstruction : INativeMemory
{
	private const string Code = "method_ptr";
	private const string Method = "method";
	private const string Target = "m_target";
	private const string InvokedCode = "invoke_impl";
	private const string InvokedTarget = "method_code";
	private const string ListCode = "extra_arg";
	private const int MaximumWays = 64;

	private static readonly string[] Fields = [Code, Method, Target, InvokedCode, InvokedTarget, ListCode];

	/// <summary>
	/// The start of the message of the exception for a method of an object that is null.
	/// </summary>
	private static ReadOnlySpan<byte> Message => "Delegate to an instance method cannot have null"u8;

	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly ControlFlowGraph graph;
	private readonly ManagedMemory memory;
	private readonly Term instance;
	private readonly ManagedType type;
	private readonly Stack<Way> pending = [];
	private readonly WayJoiner ends;
	private Way current;
	private bool isProbe;
	private string? refused;
	private (Term Target, ManagedMethod Method)? result;

	/// <summary>
	/// The constructor that the code belongs to.
	/// </summary>
	public ManagedMethod Constructor { get; }

	/// <summary>
	/// What the constructor gets: the new delegate, the object and the method.
	/// </summary>
	public ImmutableArray<Term> Arguments => [instance, result!.Value.Target, terms.MethodHandle(result.Value.Method)];

	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code of the method.</param>
	/// <param name="memory">The memory of the block.</param>
	/// <param name="instance">The new delegate.</param>
	public DelegateConstruction(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, Term instance)
	{
		this.services = services;
		this.terms = terms;
		this.graph = graph;
		this.memory = memory;
		this.instance = instance;
		type = instance.Type!;
		ends = new WayJoiner(terms, graph, memory);
		current = new Way(0, null!, ImmutableDictionary<string, Term>.Empty, false);
		MethodDefinition constructor = type.Definition!.Methods.First(m => m is { IsConstructor: true, IsStatic: false });
		Constructor = services.Model.GetManagedMethod(type, constructor, []);
	}

	/// <summary>
	/// The last delegate that a block has created, if its constructor has not been called yet.
	/// </summary>
	public static Term? FindInstance(IReadOnlyList<Effect> effects)
	{
		HashSet<Term> constructed = [];
		for (int i = effects.Count - 1; i >= 0; i--)
		{
			switch (effects[i])
			{
				case { Kind: EffectKind.Call, Method.IsInstanceConstructor: true } call:
					constructed.Add(call.Arguments[0]);
					break;
				case { Kind: EffectKind.Allocate, Result: { Type: { Kind: ManagedTypeKind.Reference, Definition: { IsDelegate: true, IsSealed: true } definition } } created }:
					return !constructed.Contains(created) && definition.Methods.Count(m => m is { IsConstructor: true, IsStatic: false }) == 1 ? created : null;
			}
		}
		return null;
	}

	/// <summary>
	/// Whether an instruction is the first one that stores into the delegate.
	/// </summary>
	/// <param name="state">The state before the instruction. It is not changed.</param>
	/// <param name="instruction">The instruction.</param>
	public bool IsStart(NativeState state, NativeInstruction instruction)
	{
		if (instruction.FlowControl is not FlowControl.Next || instruction.IsAtomic || instruction.IsDivision || instruction.IsMemoryBarrier(state))
		{
			return false;
		}
		NativeState inner = state.Clone();
		current = new Way(instruction.IP, inner, ImmutableDictionary<string, Term>.Empty, false);
		isProbe = true;
		instruction.Execute(terms, inner, this);
		isProbe = false;
		// Whatever it is, another store is none of the business of this class.
		refused = null;
		return !current.Fields.IsEmpty;
	}

	/// <summary>
	/// Follows the constructor to its end.
	/// </summary>
	/// <param name="state">The state at the first instruction that stores into the delegate. It is not changed.</param>
	/// <param name="address">The address of that instruction.</param>
	/// <returns>Where the method goes on, and the state there.</returns>
	/// <exception cref="StubException">The code does anything else.</exception>
	public (ulong Address, NativeState State) Run(NativeState state, ulong address)
	{
		pending.Push(new Way(address, state.Clone(), ImmutableDictionary<string, Term>.Empty, false));
		for (int count = 0; pending.TryPop(out Way? way); count++)
		{
			if (count >= MaximumWays)
			{
				throw Refuse("too many ways");
			}
			current = way;
			Follow();
		}
		return ends.Ways is [(ulong, NativeState) end] ? end : throw Refuse(ends.Ways.Count == 0 ? "no end" : "several ends");
	}

	/// <inheritdoc/>
	public Term Load(NativeState state, ulong origin, Term address, int width)
	{
		if (NativeState.GetStackOffset(address) is null && RuntimeValue.GetImageAddress(address) is null)
		{
			(Term target, int offset) = ManagedMemory.Split(address);
			if (target == instance)
			{
				return FindField(offset, width / 8) is { } name && current.Fields.TryGetValue(name, out Term? value) && value.Width == width
					? value
					: terms.Runtime(new RuntimeValue(RuntimeValueKind.MethodFact, instance, (ulong)offset), width);
			}
			if (target is { Kind: TermKind.MethodHandle, Tag: ManagedMethod method } && !(width == 64 && GenericVirtualMethod.FindPointer(services.Layout) == offset))
			{
				return terms.Runtime(new RuntimeValue(RuntimeValueKind.MethodFact, method, (ulong)offset), width);
			}
		}
		return memory.Load(state, origin, address, width);
	}

	/// <inheritdoc/>
	public void Store(NativeState state, ulong origin, Term address, Term value)
	{
		if (NativeState.GetStackOffset(address) is not null)
		{
			if (!isProbe)
			{
				memory.Store(state, origin, address, value);
			}
			return;
		}
		(Term target, int offset) = ManagedMemory.Split(address);
		// One instruction can fill two fields.
		for (int start = 0; start < value.Width; start += 64)
		{
			if (target != instance || value.Width % 64 != 0 || FindField(offset + (start / 8), 8) is not { } name)
			{
				refused = "another store";
				return;
			}
			current = current with { Fields = current.Fields.SetItem(name, value.Width == 64 ? value : terms.Extract(value, start, 64)) };
		}
	}

	/// <summary>
	/// The name of the runtime's own field at an offset in the delegate, or null.
	/// </summary>
	private string? FindField(int offset, int size)
	{
		return services.Types.FindInstanceLeaves(type, offset, size) is [LayoutLeaf { Path: [{ Definition.Name.Value: { } name, Owner.Definition: { Namespace.Value: "System", Name.Value: "Delegate" } }] } leaf]
			&& leaf.Offset == offset && leaf.Size == size
				? name
				: null;
	}

	/// <summary>
	/// Follows the current way until the constructor is complete or throws.
	/// </summary>
	private void Follow()
	{
		HashSet<ulong> visited = [];
		ulong address = current.Address;
		NativeState state = current.State;
		while (visited.Add(address))
		{
			NativeBlock block = graph.GetBlock(address);
			address = block.End;
			foreach (NativeInstruction instruction in block.Instructions)
			{
				if (Array.TrueForAll(Fields, current.Fields.ContainsKey))
				{
					CheckFields();
					ends.Add(instruction.IP, state);
					return;
				}
				switch (instruction.FlowControl)
				{
					case FlowControl.Next when !instruction.IsAtomic && !instruction.IsDivision && !instruction.IsMemoryBarrier(state):
						instruction.Execute(terms, state, this);
						break;
					case FlowControl.UnconditionalBranch when graph.TryGetInnerTarget(instruction, out ulong target):
						address = target;
						break;
					case FlowControl.ConditionalBranch when graph.TryGetInnerTarget(instruction, out ulong target) && instruction.GetCondition(terms, state) is { } condition:
						address = Branch(instruction, condition, target, state);
						break;
					case FlowControl.Call when instruction.HasTarget:
						if (!Call(instruction, state))
						{
							return;
						}
						break;
					default:
						throw Refuse(instruction.Name);
				}
				if (refused is not null)
				{
					throw Refuse(refused);
				}
			}
		}
		throw Refuse("a loop");
	}

	/// <summary>
	/// Goes on behind a branch and keeps the other way for later.
	/// </summary>
	private ulong Branch(NativeInstruction branch, Term condition, ulong target, NativeState state)
	{
		if (condition.IsConstant)
		{
			return condition.IsZero ? branch.NextIP : target;
		}
		bool isTargetTest = ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue) && tested == current.Fields.GetValueOrDefault(Target);
		pending.Push(new Way(target, state.Clone(), current.Fields, current.HasNoTarget || (isTargetTest && isZeroIfTrue)));
		current = current with { HasNoTarget = current.HasNoTarget || (isTargetTest && !isZeroIfTrue) };
		return branch.NextIP;
	}

	/// <summary>
	/// Accepts a call that the constructor makes.
	/// </summary>
	/// <returns>Whether the constructor goes on behind the call.</returns>
	private bool Call(NativeInstruction call, NativeState state)
	{
		Term first = services.GetHelperArgument(state, 0);
		switch (services.Helpers.Find(call.NearBranchTarget))
		{
			case { Role: HelperRole.WriteBarrier } when ManagedMemory.Split(first) is (Term owner, int offset) && owner == instance && FindField(offset, 8) is Target:
				services.Clobber(terms, state, 0);
				return true;
			case { Role: HelperRole.Throw, NeverReturns: true } when current.HasNoTarget:
				return false;
			case null when !services.Methods.HasOwner(call.NearBranchTarget) && (IsMethod(first) || (current.HasNoTarget && IsMessage(services.GetHelperArgument(state, 1)))):
				services.Clobber(terms, state, 0);
				state.Write(state.Registers.Result, terms.Runtime(new RuntimeValue(RuntimeValueKind.MethodFact, first, call.IP), 64));
				return true;
			default:
				throw Refuse("another call");
		}
	}

	/// <summary>
	/// Whether a value is the method that the delegate gets.
	/// </summary>
	private bool IsMethod(Term value)
	{
		return value.Kind is TermKind.MethodHandle && value == current.Fields.GetValueOrDefault(Method);
	}

	private bool IsMessage(Term address)
	{
		if (RuntimeValue.GetImageAddress(address) is not { } start)
		{
			return false;
		}
		byte[] bytes = new byte[Message.Length];
		return services.Image.TryRead(start, bytes) && Message.SequenceEqual(bytes);
	}

	/// <summary>
	/// Makes sure that the fields belong together and are the same on all ways.
	/// </summary>
	private void CheckFields()
	{
		Term target = current.Fields[Target];
		if (current.Fields[Method] is not { Kind: TermKind.MethodHandle, Tag: ManagedMethod method } || current.Fields[Code] != terms.Runtime(new RuntimeValue(RuntimeValueKind.MethodVirtualPointer, method), 64))
		{
			throw Refuse("an unknown method");
		}
		Term invokedTarget = current.Fields[InvokedTarget];
		bool isDirect = current.Fields[InvokedCode] == current.Fields[Code];
		if (!(isDirect ? invokedTarget == target : invokedTarget == instance && IsFunction(current.Fields[InvokedCode])) || !IsFunction(current.Fields[ListCode]))
		{
			throw Refuse("unusual fields");
		}
		if (result is { } known && known != (target, method))
		{
			throw Refuse("different methods");
		}
		result = (target, method);
	}

	/// <summary>
	/// Whether a value is the address of a function in the binary, or one of two such addresses.
	/// </summary>
	private static bool IsFunction(Term value)
	{
		return value.Kind is TermKind.IfThenElse
			? IsFunction(value.Arguments[1]) && IsFunction(value.Arguments[2])
			: RuntimeValue.GetImageAddress(value) is not null;
	}

	private static StubException Refuse(string found)
	{
		return new StubException(StubReason.ControlFlow, $"constructor of a delegate with {found}");
	}

	/// <summary>
	/// A way through the code.
	/// </summary>
	/// <param name="Address">Where it goes on.</param>
	/// <param name="State">The state there.</param>
	/// <param name="Fields">What the delegate has in its fields, by their names.</param>
	/// <param name="HasNoTarget">Whether the object is null on this way.</param>
	private sealed record Way(ulong Address, NativeState State, ImmutableDictionary<string, Term> Fields, bool HasNoTarget);
}
