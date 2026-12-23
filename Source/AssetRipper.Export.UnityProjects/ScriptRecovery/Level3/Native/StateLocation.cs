using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A place that keeps a value from one block to the next.
/// </summary>
/// <param name="Kind">What it is a place in.</param>
/// <param name="Position">The number of the register or of the operand, or the offset on the stack.</param>
/// <param name="Width">The number of bits.</param>
internal readonly record struct StateLocation(StateLocationKind Kind, int Position, int Width) : IComparable<StateLocation>
{
	/// <summary>
	/// More than any processor has registers of one kind.
	/// </summary>
	private const int MaximumRegisterCount = 32;
	private const int FirstVector = MaximumRegisterCount;
	private const int FirstFlag = FirstVector + MaximumRegisterCount;
	private const int FirstStack = FirstFlag + 3;

	/// <summary>
	/// The zero flag, as a number that is one or zero. The two operands of a comparison come before it.
	/// </summary>
	public static StateLocation ZeroFlag => new(StateLocationKind.Flag, 2, 8);

	/// <summary>
	/// A number that no other place has at the same point of the method.
	/// </summary>
	public int Number => Kind switch
	{
		StateLocationKind.General => Position,
		StateLocationKind.Vector => FirstVector + Position,
		StateLocationKind.Flag => FirstFlag + Position,
		_ => FirstStack + (Position < 0 ? (-2 * Position) - 1 : 2 * Position),
	};

	/// <summary>
	/// A whole register.
	/// </summary>
	public static StateLocation ForRegister(NativeRegister register)
	{
		return register.IsVector ? new StateLocation(StateLocationKind.Vector, register.Index, 128) : new StateLocation(StateLocationKind.General, register.Index, 64);
	}

	/// <summary>
	/// The value at this place.
	/// </summary>
	public Term Read(TermFactory terms, NativeState state)
	{
		switch (Kind)
		{
			case StateLocationKind.General:
				return state.Read(NativeRegister.General(Position));
			case StateLocationKind.Vector:
				return state.Read(NativeRegister.Vector(Position));
			case StateLocationKind.Flag when this == ZeroFlag:
				return terms.ZeroExtend(state.Flags.Zero, Width);
			case StateLocationKind.Flag:
				(Term left, Term right) = state.Flags.Comparison ?? state.Flags.FloatComparison ?? throw new InvalidOperationException("The flags are no comparison.");
				return Position == 0 ? left : right;
			default:
				return state.Frame.Load(terms, Position, Width / 8);
		}
	}

	/// <summary>
	/// Registers first, then the stack from its lower end.
	/// </summary>
	public int CompareTo(StateLocation other)
	{
		int result = Kind.CompareTo(other.Kind);
		if (result == 0)
		{
			result = Position.CompareTo(other.Position);
		}
		return result == 0 ? Width.CompareTo(other.Width) : result;
	}
}
