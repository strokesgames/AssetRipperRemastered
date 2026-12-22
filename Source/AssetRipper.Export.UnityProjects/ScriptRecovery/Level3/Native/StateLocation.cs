using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A place that keeps a value from one block to the next.
/// </summary>
/// <param name="Kind">What it is a place in.</param>
/// <param name="Position">The number of the register or of the operand, or the offset on the stack.</param>
/// <param name="Width">The number of bits.</param>
internal readonly record struct StateLocation(StateLocationKind Kind, int Position, int Width) : IComparable<StateLocation>
{
	private const int FirstVector = NativeState.RegisterCount;
	private const int FirstFlag = FirstVector + NativeState.RegisterCount;
	private const int FirstStack = FirstFlag + 2;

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
	/// The whole register with a number.
	/// </summary>
	public static StateLocation ForRegister(StateLocationKind kind, int index)
	{
		return new StateLocation(kind, index, kind is StateLocationKind.General ? 64 : 128);
	}

	/// <summary>
	/// The value at this place.
	/// </summary>
	public Term Read(TermFactory terms, NativeState state)
	{
		switch (Kind)
		{
			case StateLocationKind.General:
				return state.Read(Register.RAX + Position);
			case StateLocationKind.Vector:
				return state.Read(Register.XMM0 + Position);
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
