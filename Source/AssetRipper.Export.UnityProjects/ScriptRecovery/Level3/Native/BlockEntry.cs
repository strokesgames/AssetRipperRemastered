using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What is known when a block starts, whichever way led there.
/// </summary>
/// <param name="Parameters">The values that differ between the ways.</param>
/// <param name="Parts">What is in the registers and on the stack, in the order of the places. Everything else is undefined.</param>
/// <param name="Flags">What the status flags say about the two numbers in <see cref="StateLocationKind.Flag"/>.</param>
/// <param name="NonNull">The references that are not null, in the order of their <see cref="Term.Id"/>.</param>
/// <param name="Conditions">The conditions that hold, in the order of their <see cref="Term.Id"/>.</param>
/// <param name="Zeros">The values that are zero, in the order of their <see cref="Term.Id"/>, see <see cref="KnownZeros"/>.</param>
/// <param name="InitializedClasses">The classes whose static constructor has run, by name.</param>
/// <param name="LoadedSlots">The metadata slots that hold their handles, by address.</param>
/// <param name="Variables">The places of variables that are in use, from the lower end of the stack.</param>
/// <param name="AreVariablesExposed">Whether something else may lead to them, see <see cref="StackFrame.AreVariablesExposed"/>.</param>
internal sealed record BlockEntry(ImmutableArray<BlockParameter> Parameters, ImmutableArray<KnownPart> Parts, ComparisonFlags Flags, ImmutableArray<Term> NonNull,
	ImmutableArray<Term> Conditions, ImmutableArray<Term> Zeros, ImmutableArray<ManagedType> InitializedClasses, ImmutableArray<ulong> LoadedSlots,
	ImmutableArray<StackVariable> Variables, bool AreVariablesExposed)
{
	/// <summary>
	/// The values that differ between the ways, but that the block only needs to know something about: that a reference is not null, for
	/// example, so that asking again does nothing. They are no parameters of the finished block.
	/// </summary>
	public ImmutableArray<BlockParameter> Tested { get; init; } = [];

	/// <summary>
	/// The fields of the arguments that have got a reference on every way. A <c>try</c> block can start between such a store and its write
	/// barrier.
	/// </summary>
	public ImmutableArray<Term> StoredFields { get; init; } = [];

	/// <summary>
	/// The handler that starts here, or null.
	/// </summary>
	public NativeHandler? Handler { get; init; }

	/// <summary>
	/// Whether the same is known.
	/// </summary>
	public bool IsSameAs(BlockEntry other)
	{
		return Parts.SequenceEqual(other.Parts)
			&& Parameters.SequenceEqual(other.Parameters)
			&& Flags == other.Flags
			&& NonNull.SequenceEqual(other.NonNull)
			&& Conditions.SequenceEqual(other.Conditions)
			&& Zeros.SequenceEqual(other.Zeros)
			&& InitializedClasses.SequenceEqual(other.InitializedClasses)
			&& LoadedSlots.SequenceEqual(other.LoadedSlots)
			&& StoredFields.SequenceEqual(other.StoredFields)
			&& Variables.SequenceEqual(other.Variables)
			&& AreVariablesExposed == other.AreVariablesExposed;
	}

	/// <summary>
	/// Creates the state in which the block starts.
	/// </summary>
	public NativeState CreateState(LiftingContext context)
	{
		TermFactory terms = context.Terms;
		NativeState state = context.CreateEmptyState();
		Term?[] compared = new Term?[2];
		for (int i = 0; i < Parts.Length;)
		{
			// The parts of a place follow each other.
			StateLocation location = Parts[i].Location;
			int end = i + 1;
			while (end < Parts.Length && Parts[end].Location == location)
			{
				end++;
			}
			Term value = GetValue(context, location, Parts.AsSpan(i, end - i), location.Width);
			i = end;
			switch (location.Kind)
			{
				case StateLocationKind.General:
					state.Write(NativeRegister.General(location.Position), value);
					break;
				case StateLocationKind.Vector:
					state.Write(NativeRegister.Vector(location.Position), value);
					break;
				case StateLocationKind.Stack:
					state.Frame.Initialize(location.Position, value);
					break;
				case StateLocationKind.Flag when location == StateLocation.ZeroFlag:
					state.Flags = NativeFlags.Create(terms, terms.Undefined(1), terms.Truncate(value, 1), terms.Undefined(1), terms.Undefined(1), terms.Undefined(1));
					break;
				case StateLocationKind.Flag:
					compared[location.Position] = value;
					break;
			}
		}
		if ((compared[0] ?? compared[1]) is { } known)
		{
			// Nobody needs a number that is missing here, and every condition that uses it anyway is refused.
			state.Flags = Compare(terms, compared[0] ?? terms.Undefined(known.Width), compared[1] ?? terms.Undefined(known.Width));
		}
		foreach (StackVariable variable in Variables)
		{
			state.Frame.AddVariable(variable);
		}
		if (AreVariablesExposed)
		{
			state.Frame.ExposeVariables();
		}
		return state;
	}

	private NativeFlags Compare(TermFactory terms, Term left, Term right)
	{
		return Flags switch
		{
			ComparisonFlags.Integers => NativeFlags.Compare(terms, left, right),
			ComparisonFlags.IntegersWithoutCarry => NativeFlags.Compare(terms, left, right).WithCarry(() => terms.Undefined(1)),
			ComparisonFlags.Floats => NativeFlags.CompareFloats(terms, left, right),
			_ => NativeFlags.CreateUndefined(terms),
		};
	}

	/// <summary>
	/// Puts the parts of a place together, with undefined bits between them.
	/// </summary>
	/// <param name="context">The method.</param>
	/// <param name="location">The place.</param>
	/// <param name="parts">What is known, from the lowest to the highest bits.</param>
	/// <param name="width">The number of bits from the lower end that matter.</param>
	public static Term GetValue(LiftingContext context, StateLocation location, ReadOnlySpan<KnownPart> parts, int width)
	{
		if (parts is [{ Low: 0 } whole] && whole.Value.Width == width)
		{
			return whole.Value;
		}
		List<Term> pieces = [];
		int end = 0;
		foreach (KnownPart part in parts)
		{
			if (part.Low > end)
			{
				pieces.Add(context.Terms.Extract(context.GetUndefined(location), end, part.Low - end));
			}
			pieces.Add(part.Value);
			end = part.Low + part.Value.Width;
		}
		if (end < width)
		{
			pieces.Add(context.Terms.Extract(context.GetUndefined(location), end, width - end));
		}
		pieces.Reverse();
		return context.Terms.Concat([.. pieces]);
	}
}
