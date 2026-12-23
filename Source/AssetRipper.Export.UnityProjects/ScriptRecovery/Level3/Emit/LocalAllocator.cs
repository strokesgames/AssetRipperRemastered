using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Creates the IL locals of a method.
/// </summary>
/// <remarks>
/// A local either stands for some parameters of blocks, or it is for one value of one block and is written once, so the decompiler
/// sees one variable for one value.
/// </remarks>
internal sealed class LocalAllocator
{
	private readonly List<ValueLocal> locals = [];

	/// <summary>
	/// The types of the locals.
	/// </summary>
	public ImmutableArray<ManagedType> Types => [.. locals.Select(l => l.Type)];

	/// <summary>
	/// Adds a local.
	/// </summary>
	public ValueLocal Add(ManagedType type)
	{
		ValueLocal local = ValueLocal.Create(locals.Count, type);
		locals.Add(local);
		return local;
	}
}
