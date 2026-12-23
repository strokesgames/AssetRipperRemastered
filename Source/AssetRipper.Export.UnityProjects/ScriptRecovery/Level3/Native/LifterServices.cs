using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What the lifter knows about the game. All of it is shared by the threads that lift methods.
/// </summary>
/// <param name="Model">The types and members.</param>
/// <param name="Image">The bytes of the binary.</param>
/// <param name="Layout">The offsets in the structures of the runtime.</param>
/// <param name="Helpers">The functions of the runtime.</param>
/// <param name="Slots">The metadata slots.</param>
/// <param name="Methods">The addresses of the methods.</param>
/// <param name="Types">The offsets of fields.</param>
/// <param name="Convention">The calling convention.</param>
/// <param name="Resolver">Finds the method that a call means.</param>
/// <param name="Contexts">What shared generic code finds in the runtime generic contexts.</param>
/// <param name="EngineCalls">Finds the methods that the engine implements, or null if they are not known.</param>
/// <param name="Defaults">The classes that generated code takes from the runtime, or null if they are not known.</param>
internal sealed record LifterServices(ManagedModel Model, INativeImage Image, IRuntimeLayout Layout, IRuntimeHelpers Helpers, IMetadataSlots Slots,
	IGameMethods Methods, ITypeLayout Types, ICallingConvention Convention, ICalleeResolver Resolver, IGenericContexts Contexts, EngineCallNames? EngineCalls = null, DefaultClasses? Defaults = null)
{
	/// <summary>
	/// Whether a known function starts at an address: a managed method or a helper of the runtime.
	/// </summary>
	public bool IsFunction(ulong address)
	{
		return Helpers.Find(address) is not null || Methods.HasOwner(address);
	}

	/// <summary>
	/// Whether a call of an address certainly does not return.
	/// </summary>
	public bool NeverReturns(ulong address)
	{
		return Helpers.Find(address) is { NeverReturns: true };
	}

	/// <summary>
	/// An argument of a helper of the runtime. All of them take numbers and addresses only.
	/// </summary>
	public Term GetHelperArgument(NativeState state, int index)
	{
		return state.Read(GetHelperRegister(index));
	}

	/// <summary>
	/// Sets an argument of a helper of the runtime.
	/// </summary>
	public void SetHelperArgument(NativeState state, int index, Term value)
	{
		state.Write(GetHelperRegister(index), value);
	}

	/// <summary>
	/// What the helper with the role <see cref="HelperRole.IsInstance"/> returns: the object if it is an instance of the class, otherwise
	/// null.
	/// </summary>
	/// <returns>The value, or null if the class is neither constant nor that of the elements of an array.</returns>
	public Term? TryTestInstance(TermFactory terms, NativeState state)
	{
		Term reference = GetHelperArgument(state, 0);
		Term? isInstance = GetHelperArgument(state, 1) switch
		{
			{ Kind: TermKind.TypeHandle, Tag: ManagedType type } => terms.IsInstance(reference, type),
			{ Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ObjectElementClass, Subject: Term array } } => terms.FitsArray(reference, array),
			_ => null,
		};
		return isInstance is null || !(reference.IsReference || reference.IsZero) ? null : terms.IfThenElse(isInstance, reference, terms.Null());
	}

	/// <summary>
	/// What the helper with the role <see cref="HelperRole.IsAssignableFrom"/> returns when it gets the class of an object.
	/// </summary>
	/// <returns>The condition, or null if the classes are something else.</returns>
	public Term? TryTestClass(TermFactory terms, NativeState state)
	{
		return GetHelperArgument(state, 1) is not { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ObjectClass, Subject: Term reference } }
			? null
			: GetHelperArgument(state, 0) switch
			{
				{ Kind: TermKind.TypeHandle, Tag: ManagedType type } => CaughtException.IsInstance(terms, Model, reference, type),
				{ Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ObjectElementClass, Subject: Term array } } => terms.FitsArray(reference, array),
				_ => null,
			};
	}

	/// <summary>
	/// Forgets what a callee may change: registers, flags and the lower end of the stack.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="state">The state.</param>
	/// <param name="argumentSize">The number of bytes of arguments on the stack.</param>
	public void Clobber(TermFactory terms, NativeState state, int argumentSize)
	{
		foreach (NativeRegister register in state.Registers.All)
		{
			if (Convention.IsLowerHalfPreserved(register))
			{
				state.ForgetUpperHalf(register);
			}
			else if (!Convention.IsPreserved(register))
			{
				state.Forget(register);
			}
		}
		state.Flags = NativeFlags.CreateUndefined(terms);
		state.Frame.Clobber(state.GetStackPointer(), int.Max(Convention.ShadowSpace, argumentSize));
	}

	/// <summary>
	/// The register that passes an argument of a helper of the runtime.
	/// </summary>
	public NativeRegister GetHelperRegister(int index)
	{
		return (Image.Platform, index) switch
		{
			(NativePlatform.Windows, 0) => Register.RCX,
			(NativePlatform.Windows, 1) => Register.RDX,
			(NativePlatform.Windows, 2) => Register.R8,
			(NativePlatform.SystemV, 0) => Register.RDI,
			(NativePlatform.SystemV, 1) => Register.RSI,
			(NativePlatform.SystemV, 2) => Register.RDX,
			(NativePlatform.Arm64, >= 0 and < 3) => NativeRegister.General(index),
			_ => throw new ArgumentOutOfRangeException(nameof(index), index, null),
		};
	}

	/// <summary>
	/// A number in the binary that never changes, or null if there is none at an address.
	/// </summary>
	public Term? ReadConstant(TermFactory terms, ulong address, int width)
	{
		int size = width / 8;
		Span<byte> bytes = stackalloc byte[TermFactory.MaximumWidth / 8];
		bytes = bytes[..size];
		if (!Image.IsReadOnly(address, size) || !Image.TryRead(address, bytes))
		{
			return null;
		}
		UInt128 value = UInt128.Zero;
		for (int i = size - 1; i >= 0; i--)
		{
			value = (value << 8) | bytes[i];
		}
		return terms.Constant(value, width);
	}
}
