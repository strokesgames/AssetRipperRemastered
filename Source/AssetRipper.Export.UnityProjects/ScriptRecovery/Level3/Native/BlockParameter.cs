using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A value that differs between the ways into a block.
/// </summary>
/// <param name="Symbol">The term that stands for the value in the block.</param>
/// <param name="Source">A place that has the value on every way. There can be others with the same value.</param>
/// <param name="Low">The lowest bit of the value in that place.</param>
/// <param name="HasTypeConflict">Whether two ways bring values of different types, so that the number gets no type at all.</param>
internal sealed record BlockParameter(Term Symbol, StateLocation Source, int Low, bool HasTypeConflict)
{
	/// <summary>
	/// How many steps the place goes into the value. With one, it has the address of a field, and the value is the object with the field.
	/// </summary>
	public int Depth { get; init; }

	/// <summary>
	/// The value on a way into the block.
	/// </summary>
	public Term GetArgument(TermFactory terms, NativeState state)
	{
		Term value = Source.Read(terms, state);
		for (int i = 0; i < Depth; i++)
		{
			value = GetContainer(value) ?? throw new StubException(StubReason.ControlFlow, "state that differs between two ways");
		}
		return terms.Extract(value, Low, Symbol.Width);
	}

	/// <summary>
	/// Whether a value is the address of a field in an object that a parameter can have.
	/// </summary>
	public static bool IsFieldAddress(Term value)
	{
		Term start = value;
		while (GetContainer(start) is { } container)
		{
			start = container;
		}
		return start != value && !start.Contains(TermContents.Inexpressible);
	}

	/// <summary>
	/// The object or structure with the field that a value is the address of, or null if it is something else. The field can still be a
	/// distance from the start of the object.
	/// </summary>
	public static Term? GetContainer(Term value)
	{
		return value is { Kind: TermKind.FieldAddress, Arguments: [Term container] } ? container
			: value is { Kind: TermKind.Linear, Arguments: [{ IsReference: true } start] } && value.Factors[0] == UInt128.One ? start
			: null;
	}
}
