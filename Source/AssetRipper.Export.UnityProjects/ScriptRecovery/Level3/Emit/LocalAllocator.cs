using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Creates IL locals and remembers which one holds which value.
/// </summary>
/// <remarks>
/// A local is written once and never used for another value, so the decompiler sees one variable for one value.
/// </remarks>
internal sealed class LocalAllocator
{
	private readonly List<ValueLocal> locals = [];
	private readonly Dictionary<Term, ValueLocal> values = [];

	/// <summary>
	/// The types of the locals.
	/// </summary>
	public ImmutableArray<ManagedType> Types => [.. locals.Select(l => l.Type)];

	/// <summary>
	/// Adds a local.
	/// </summary>
	public ValueLocal Add(ManagedType type)
	{
		ValueLocal local = new(locals.Count, type, new CilLocalVariable(type.Signature));
		locals.Add(local);
		return local;
	}

	/// <summary>
	/// Remembers that a local holds a value from now on.
	/// </summary>
	public void Keep(Term value, ValueLocal local)
	{
		values.Add(TermLeaves.Unwrap(value), local);
	}

	/// <summary>
	/// The local that holds a value, or null.
	/// </summary>
	public ValueLocal? Find(Term value)
	{
		return values.GetValueOrDefault(TermLeaves.Unwrap(value));
	}
}
