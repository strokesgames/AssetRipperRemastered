using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the array element that an address points into.
/// </summary>
/// <remarks>
/// <para>
/// Machine code computes the address of an element as <c>array + 32 + size * index</c> with 64 bits, while the index of IL has 32. The
/// element is only right if the index is the same number in both widths. A number that was widened with its sign is. Anything else
/// needs the check of the index, which every array access has, and a reason why the number cannot be off by a multiple of 2^32.
/// </para>
/// <para>
/// Stateless and safe to share between threads.
/// </para>
/// </remarks>
internal static class ElementAccess
{
	private const int IndexWidth = 32;
	private const int AddressWidth = 64;
	private const long MaximumDistance = 32;

	/// <summary>
	/// Splits an address into an element and the offset in it.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="recorder">What the method has checked.</param>
	/// <param name="array">The array.</param>
	/// <param name="elementType">The type of its elements.</param>
	/// <param name="distance">The address minus that of the array object.</param>
	/// <returns>The address of the element and the offset of the address from it.</returns>
	/// <exception cref="StubException">The address is not that of an element.</exception>
	public static (Term Address, int Offset) Find(LifterServices services, TermFactory terms, EffectRecorder recorder, Term array, ManagedType elementType, Term distance)
	{
		if (services.Types.GetSize(elementType) is not { } size || size <= 0)
		{
			throw new StubException(StubReason.UnknownTypeLayout, elementType.ToString());
		}
		if (!services.Layout.TryGet(RuntimeOffset.ArrayFirstElement, out int first))
		{
			throw new StubException(StubReason.RuntimeLayout, "array elements");
		}
		LinearSum index = new(terms, AddressWidth);
		Int128 constant = TermFactory.ToSigned(distance.IsConstant || distance.Kind is TermKind.Linear ? distance.Value : UInt128.Zero, AddressWidth) - first;
		int offset = (int)(((constant % size) + size) % size);
		index.Add(terms.SignedConstant((long)((constant - offset) / size), AddressWidth), UInt128.One);
		foreach ((Term part, UInt128 factor) in GetParts(distance))
		{
			Int128 signedFactor = TermFactory.ToSigned(factor, AddressWidth);
			if (signedFactor % size != Int128.Zero)
			{
				throw new StubException(StubReason.ArrayAccess, "index that is not a multiple of the element size");
			}
			index.Add(part, unchecked((UInt128)(signedFactor / size)));
		}
		return (terms.ElementAddress(array, Narrow(terms, recorder, array, index.ToTerm()), elementType), offset);
	}

	private static IEnumerable<(Term Part, UInt128 Factor)> GetParts(Term distance)
	{
		return distance.IsConstant ? []
			: distance.Kind is TermKind.Linear ? distance.Arguments.Zip(distance.Factors)
			: [(distance, UInt128.One)];
	}

	/// <summary>
	/// The index with 32 bits, if that is the same number.
	/// </summary>
	private static Term Narrow(TermFactory terms, EffectRecorder recorder, Term array, Term index)
	{
		Term narrow = terms.Truncate(index, IndexWidth);
		if (terms.SignExtend(narrow, AddressWidth) == index)
		{
			return narrow;
		}
		// From here on the index is known to be from 0 to 2^31 - 2, so only the numbers that are 2^32 away from it have to be ruled out.
		// For a small number less than an index they are only possible in an array with nearly 2^31 elements, and there the C++ compiler has
		// already assumed that the subtraction does not overflow.
		bool isInRange = recorder.IsRefuted(terms.IsOutOfRange(array, narrow));
		return isInRange && IsNear(terms, recorder, array, index) ? narrow : throw new StubException(StubReason.ArrayAccess, "index with 64 bits");
	}

	/// <summary>
	/// Whether a number is not much less than -2^31 and less than 2^32.
	/// </summary>
	private static bool IsNear(TermFactory terms, EffectRecorder recorder, Term array, Term index)
	{
		(Term term, Int128 constant) = index is { Kind: TermKind.Linear, Arguments: [Term argument] } && index.Factors[0] == UInt128.One
			? (argument, TermFactory.ToSigned(index.Value, AddressWidth))
			: (index, Int128.Zero);
		(Int128 minimum, Int128 maximum) = TermFacts.GetSignedRange(term);
		if (term.Kind is TermKind.ZeroExtend && term.Arguments[0].Width == IndexWidth && recorder.IsRefuted(terms.IsOutOfRange(array, term.Arguments[0])))
		{
			maximum = int.MaxValue;
		}
		return minimum + constant >= int.MinValue - MaximumDistance && maximum + constant <= uint.MaxValue;
	}
}
