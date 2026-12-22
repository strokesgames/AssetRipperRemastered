using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

/// <summary>
/// Microsoft's calling convention for x64.
/// </summary>
/// <remarks>
/// Every argument has one position, which stands for a general register, a vector register and a place on the stack at once. A
/// structure of 1, 2, 4 or 8 bytes is passed and returned like an integer of that size, even if it only holds floating-point numbers. Any
/// other one is passed by the address of a copy, and returned to memory whose address comes before all arguments.
/// </remarks>
internal sealed class WindowsCallingConvention : CallingConventionBase
{
	private static readonly ImmutableArray<Register> GeneralRegisters = [Register.RCX, Register.RDX, Register.R8, Register.R9];

	/// <inheritdoc/>
	public override int ShadowSpace => GeneralRegisters.Length * WordSize;

	public WindowsCallingConvention(ITypeLayout layout, Func<ManagedMethod, bool> usesFullySharedCode)
		: base(layout, usesFullySharedCode)
	{
	}

	/// <inheritdoc/>
	public override bool IsPreserved(Register register)
	{
		return register is Register.RBX or Register.RBP or Register.RSP or Register.RSI or Register.RDI
			or (>= Register.R12 and <= Register.R15)
			or (>= Register.XMM6 and <= Register.XMM15);
	}

	/// <inheritdoc/>
	protected override MethodPlacement Place(ManagedMethod method)
	{
		ManagedType returnType = method.ReturnType;
		bool usesReturnBuffer = returnType.Kind is ManagedTypeKind.Struct && !FitsRegister(GetSize(returnType));
		int position = 0;
		NativeLocation? returnBuffer = usesReturnBuffer ? GetLocation(position++, false) : null;
		ImmutableArray<PlacedPiece> returnPieces = usesReturnBuffer || returnType.Kind is ManagedTypeKind.Void
			? []
			: [new PlacedPiece(NativeLocation.InRegister(returnType.Kind is ManagedTypeKind.Float ? Register.XMM0 : Register.RAX), 0, GetSize(returnType))];

		ImmutableArray<ArgumentPlacement>.Builder arguments = ImmutableArray.CreateBuilder<ArgumentPlacement>();
		foreach (ManagedType type in method.ArgumentTypes)
		{
			int size = GetSize(type);
			bool isIndirect = type.Kind is ManagedTypeKind.Struct && !FitsRegister(size);
			NativeLocation location = GetLocation(position++, type.Kind is ManagedTypeKind.Float);
			arguments.Add(new ArgumentPlacement(type, [new PlacedPiece(location, 0, isIndirect ? WordSize : size)], isIndirect));
		}
		return new MethodPlacement(arguments.ToImmutable(), GetLocation(position, false), returnPieces, returnBuffer, false);
	}

	private static NativeLocation GetLocation(int position, bool isFloat)
	{
		return position >= GeneralRegisters.Length
			? NativeLocation.OnStack(WordSize + position * WordSize)
			: NativeLocation.InRegister(isFloat ? Register.XMM0 + position : GeneralRegisters[position]);
	}

	private static bool FitsRegister(int size)
	{
		return size is 1 or 2 or 4 or 8;
	}
}
