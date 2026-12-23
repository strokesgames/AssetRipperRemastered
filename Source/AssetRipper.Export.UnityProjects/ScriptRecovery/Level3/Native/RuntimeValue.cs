using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The tag of a <see cref="TermKind.Runtime"/> term: a value that machine code handles and IL has no name for.
/// </summary>
/// <remarks>
/// The lifter understands what usually happens to such a value and removes it, for example the address of the static fields when a
/// static field is accessed. If one is left over in a result, a condition or an effect, the method uses it in a way that is not
/// understood, and <see cref="Reason"/> says what that means.
/// </remarks>
/// <param name="Kind">What the value is.</param>
/// <param name="Subject">The class, object or argument it belongs to, or null.</param>
/// <param name="Origin">What tells values of the same kind and subject apart, or 0.</param>
internal sealed record RuntimeValue(RuntimeValueKind Kind, object? Subject = null, ulong Origin = 0)
{
	/// <summary>
	/// Why a method that uses the value otherwise is not recovered.
	/// </summary>
	public StubReason Reason => Kind switch
	{
		// Without an offset, this is the address of the first static field.
		RuntimeValueKind.StaticFields => StubReason.ByReference,
		>= RuntimeValueKind.ObjectClass and <= RuntimeValueKind.ObjectAncestor or RuntimeValueKind.ClassNumber => StubReason.TypeTest,
		RuntimeValueKind.UnloadedSlot => StubReason.UnresolvedMetadata,
		RuntimeValueKind.UnknownArgument => StubReason.UnknownTypeLayout,
		RuntimeValueKind.VirtualMethodPointer or RuntimeValueKind.VirtualMethodInfo or RuntimeValueKind.GenericVirtualMethodInfo or RuntimeValueKind.GenericVirtualMethodPointer or RuntimeValueKind.InterfaceEntry or RuntimeValueKind.InterfaceList
			or RuntimeValueKind.ListedInterface or RuntimeValueKind.ListedStart => StubReason.VirtualCall,
		RuntimeValueKind.ClassFlag => StubReason.RuntimeLayout,
		_ => StubReason.NotExpressible,
	};

	/// <summary>
	/// The exception for a method that uses the value otherwise.
	/// </summary>
	public StubException ToException()
	{
		return new StubException(Reason, Kind switch
		{
			RuntimeValueKind.UnloadedSlot => "metadata usage read before it is loaded",
			RuntimeValueKind.MethodInfo => "own MethodInfo",
			RuntimeValueKind.MethodPointer or RuntimeValueKind.MethodVirtualPointer => "address of a method",
			RuntimeValueKind.ConstrainedMethodInfo => "MethodInfo of a constrained call",
			RuntimeValueKind.MethodFact => "what the runtime says about a method",
			RuntimeValueKind.GenericContext => "runtime generic context",
			RuntimeValueKind.ClassFlag => $"class offset 0x{Origin:x}",
			RuntimeValueKind.ConstructorFinished => "state of a static constructor",
			RuntimeValueKind.GlobalVariable => "global variable",
			RuntimeValueKind.BarrierNeeded => "state of the garbage collector",
			RuntimeValueKind.LoadBias => "address in the binary",
			RuntimeValueKind.EngineFunction => "function of the engine",
			RuntimeValueKind.LibraryFunction => "function of a library",
			RuntimeValueKind.TableEntry => "table in the binary",
			_ => null,
		});
	}

	/// <summary>
	/// The term for an address in the binary, given as if the binary were loaded where it was made for.
	/// </summary>
	public static Term CreateImageAddress(TermFactory terms, ulong address)
	{
		return terms.Add(terms.Runtime(new RuntimeValue(RuntimeValueKind.LoadBias), 64), terms.Constant(address, 64));
	}

	/// <summary>
	/// The address in the binary that a term stands for, or null if it is something else.
	/// </summary>
	public static ulong? GetImageAddress(Term address)
	{
		return address is { Kind: TermKind.Linear, Arguments: [{ Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.LoadBias } }] } && address.Factors[0] == UInt128.One
			? (ulong)address.Value
			: null;
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Subject is null ? $"{Kind}" : $"{Kind} {Subject}";
	}
}
