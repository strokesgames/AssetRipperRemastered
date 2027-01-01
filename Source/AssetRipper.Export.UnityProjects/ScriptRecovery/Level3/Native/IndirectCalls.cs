using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the methods that generated code calls through a pointer.
/// </summary>
/// <remarks>
/// <para>
/// Generated code gets such a pointer from four places. An entry of the virtual table has the code of a method and its
/// <c>MethodInfo</c>, and the caller passes both the object and that <c>MethodInfo</c>. A delegate has the code in the field
/// <c>invoke_impl</c>, and its <c>Invoke</c>, which the native compiler puts into its callers, passes two other fields of the
/// delegate in the places of the object and of the <c>MethodInfo</c>. A function of the engine is found by its name, see
/// <see cref="EngineFunctionLookup"/>. Shared code finds the <c>MethodInfo</c> of a method in its generic context, and calls the code
/// that this has. For a generic method that can be overridden, a function of the runtime makes one from the entry of the table, see
/// <see cref="GenericVirtualMethod"/>.
/// </para>
/// <para>
/// The method is only believed if all of these parts belong together, so a call that mixes two objects or two entries is refused.
/// </para>
/// </remarks>
internal sealed class IndirectCalls
{
	private const string DelegateCode = "invoke_impl";
	private const string DelegateTarget = "method_code";
	private const string DelegateMethod = "method";

	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly EffectRecorder recorder;

	/// <summary>
	/// Prepares a method.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="recorder">The effects of the method, whose memory the fields of a delegate must still agree with.</param>
	public IndirectCalls(LifterServices services, TermFactory terms, EffectRecorder recorder)
	{
		this.services = services;
		this.terms = terms;
		this.recorder = recorder;
	}

	/// <summary>
	/// Finds the method behind a pointer.
	/// </summary>
	/// <param name="target">The address that is called.</param>
	/// <param name="arguments">What the caller passes.</param>
	/// <returns>The method, or null if the pointer comes from another place.</returns>
	/// <exception cref="StubException">The pointer comes from a table or a delegate, but the call is not the usual one.</exception>
	public IndirectCallee? Find(Term target, ICallArguments arguments)
	{
		switch (target)
		{
			case { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.VirtualMethodPointer, Subject: Term receiver } entry }:
				ManagedMethod? method = StaticTypes.Find(services.Model, receiver) is { } type ? services.Methods.FindVirtualMethod(type, (int)entry.Origin) : null;
				return FindMethodInTable(receiver, method, entry, arguments);
			case { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.VirtualMethodPointer, Subject: InterfaceTable { Instance: { Kind: TermKind.TypeHandle, Tag: ManagedType structure } } table } entry }:
				return FindMethodOfBox(structure, table, entry, arguments);
			case { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.VirtualMethodPointer, Subject: InterfaceTable table } entry }:
				return FindMethodInTable(table.Instance, services.Methods.FindInterfaceMethod(table.Interface, (int)entry.Origin), entry, arguments);
			case { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.MethodPointer, Subject: ManagedMethod named } }:
				return FindNamedMethod(named, arguments);
			case { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.MethodVirtualPointer, Subject: ManagedMethod named } } when named.IsStatic || named.Owner.Kind is ManagedTypeKind.Reference:
				// For a method of a structure, this code would expect a boxed one.
				return FindNamedMethod(named, arguments);
			case { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.GenericVirtualMethodPointer, Subject: GenericVirtualMethod generic } entry }:
				return FindGenericMethod(generic, entry, arguments);
			case { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.EngineFunction, Subject: ManagedMethod function } }:
				// The function has the same parameters as the method, but gets no MethodInfo behind them.
				return new IndirectCallee(function, Read(function, services.Convention.GetPlacement(function), arguments), false, CalleeEvidence.EngineName);
			case { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.LibraryFunction, Subject: ManagedMethod function } }:
				return new IndirectCallee(function, Read(function, services.Convention.GetPlacement(function), arguments), false, CalleeEvidence.LibraryLookup);
		}
		return GetDelegate(target) is { } instance ? FindDelegateMethod(instance, arguments) : null;
	}

	/// <summary>
	/// Makes sure that a call uses one entry of the table for the code and the <c>MethodInfo</c>, and the object that the table belongs to.
	/// </summary>
	private IndirectCallee FindMethodInTable(Term receiver, ManagedMethod? method, RuntimeValue entry, ICallArguments arguments)
	{
		if (method is null)
		{
			throw new StubException(StubReason.VirtualCall, "unknown entry of a virtual table");
		}
		MethodPlacement placement = services.Convention.GetPlacement(method);
		ImmutableArray<Term> values = Read(method, placement, arguments);
		Term methodInfo = terms.Runtime(entry with { Kind = RuntimeValueKind.VirtualMethodInfo }, 64);
		if (values[0] != receiver || arguments.ReadMethodInfo(placement) != methodInfo)
		{
			throw new StubException(StubReason.VirtualCall, "an entry of a virtual table with something else");
		}
		return new IndirectCallee(method, values, VirtualMethods.IsOverridable(method), CalleeEvidence.VirtualSlot);
	}

	/// <summary>
	/// Finds the method of a structure behind the table of its class, if it gets an object that was built on the stack, see <see cref="StackBox"/>.
	/// </summary>
	/// <remarks>
	/// The code behind the table goes from the object to the value in it, so this is a call with the address of that value.
	/// </remarks>
	private IndirectCallee FindMethodOfBox(ManagedType structure, InterfaceTable table, RuntimeValue entry, ICallArguments arguments)
	{
		if (services.Methods.FindInterfaceMethod(table.Interface, (int)entry.Origin) is not { } method || StackBox.FindImplementation(services.Model, structure, method) is not { } implementation)
		{
			throw new StubException(StubReason.VirtualCall, "unknown method of a structure");
		}
		MethodPlacement placement = services.Convention.GetPlacement(method);
		ImmutableArray<Term> values = Read(method, placement, arguments);
		return arguments.FindBox(values[0]) == structure && arguments.ReadMethodInfo(placement) == terms.Runtime(entry with { Kind = RuntimeValueKind.VirtualMethodInfo }, 64)
			? new IndirectCallee(implementation, values.SetItem(0, terms.Add(values[0], terms.Constant(ManagedMemory.BoxHeaderSize, 64))), false, CalleeEvidence.VirtualSlot)
			: throw new StubException(StubReason.VirtualCall, "the method of a structure with something else");
	}

	/// <summary>
	/// Makes sure that the code of a method gets the <c>MethodInfo</c> that it comes from.
	/// </summary>
	private IndirectCallee FindNamedMethod(ManagedMethod method, ICallArguments arguments)
	{
		MethodPlacement placement = services.Convention.GetPlacement(method);
		ImmutableArray<Term> values = Read(method, placement, arguments);
		return arguments.ReadMethodInfo(placement) == terms.MethodHandle(method)
			? new IndirectCallee(method, values, false, CalleeEvidence.MethodInfo)
			: throw new StubException(StubReason.NoMatchingCallee, "the code of a method with the MethodInfo of another one");
	}

	/// <summary>
	/// Makes sure that the instance of a generic method that an object has gets this object and its own <c>MethodInfo</c>.
	/// </summary>
	private IndirectCallee FindGenericMethod(GenericVirtualMethod generic, RuntimeValue entry, ICallArguments arguments)
	{
		MethodPlacement placement = services.Convention.GetPlacement(generic.Method);
		ImmutableArray<Term> values = Read(generic.Method, placement, arguments);
		return values[0] == generic.Instance && arguments.ReadMethodInfo(placement) == terms.Runtime(entry with { Kind = RuntimeValueKind.GenericVirtualMethodInfo }, 64)
			? new IndirectCallee(generic.Method, values, VirtualMethods.IsOverridable(generic.Method), CalleeEvidence.VirtualSlot)
			: throw new StubException(StubReason.VirtualCall, "the code of a generic method with something else");
	}

	private IndirectCallee FindDelegateMethod(Term instance, ICallArguments arguments)
	{
		ManagedMethod method = FindInvoke(instance) ?? throw new StubException(StubReason.VirtualCall, "delegate of an unknown type");
		MethodPlacement placement = services.Convention.GetPlacement(method);
		ImmutableArray<Term> values = Read(method, placement, arguments);
		if (values[0] != LoadField(instance, DelegateTarget) || arguments.ReadMethodInfo(placement) != LoadField(instance, DelegateMethod))
		{
			throw new StubException(StubReason.VirtualCall, "the code of a delegate with something else");
		}
		return new IndirectCallee(method, values.SetItem(0, instance), false, CalleeEvidence.DelegateFields);
	}

	/// <summary>
	/// The delegate whose code a pointer is, as the memory is now, or null.
	/// </summary>
	private Term? GetDelegate(Term target)
	{
		return target.Kind is TermKind.Load
			&& target.Arguments[1] is { Kind: TermKind.FieldAddress, Tag: ManagedField { Definition.Name.Value: DelegateCode } field, Arguments: [Term instance] }
			&& field.Owner.Definition is { Namespace.Value: "System", Name.Value: "Delegate" }
			&& target == LoadField(instance, DelegateCode)
				? instance
				: null;
	}

	/// <summary>
	/// The method <c>Invoke</c> of the type of a delegate. The type is never one that others derive from, so it is the right one.
	/// </summary>
	private ManagedMethod? FindInvoke(Term instance)
	{
		if (StaticTypes.Find(services.Model, instance) is not { Definition: { IsDelegate: true, IsSealed: true } definition } type)
		{
			return null;
		}
		MethodDefinition? invoke = null;
		foreach (MethodDefinition candidate in definition.Methods)
		{
			if (candidate.Name == "Invoke")
			{
				if (invoke is not null)
				{
					return null;
				}
				invoke = candidate;
			}
		}
		return invoke is null ? null : services.Model.GetManagedMethod(type, invoke, []);
	}

	/// <summary>
	/// The value that a field of a delegate has now, or null if there is no such field.
	/// </summary>
	private Term? LoadField(Term instance, string name)
	{
		for (ManagedType? type = StaticTypes.Find(services.Model, instance); type is not null; type = services.Model.GetBaseType(type))
		{
			if (type.Definition is { Namespace.Value: "System", Name.Value: "Delegate" } definition)
			{
				return definition.Fields.FirstOrDefault(f => f.Name == name && !f.IsStatic) is { } field
					? LoadField(instance, services.Model.GetManagedField(type, field))
					: null;
			}
		}
		return null;
	}

	private Term LoadField(Term instance, ManagedField field)
	{
		return recorder.Load(terms.FieldAddress(instance, field), field.Type);
	}

	private static ImmutableArray<Term> Read(ManagedMethod method, MethodPlacement placement, ICallArguments arguments)
	{
		return arguments.Read(placement) is { } values && !values.Any(v => v.Contains(TermContents.Undefined))
			? values
			: throw new StubException(StubReason.NoMatchingCallee, method.ToString());
	}
}
