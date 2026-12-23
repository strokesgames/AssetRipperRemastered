using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The instances of a generic method whose code together shows what the method does for every type for which the game has code.
/// </summary>
/// <remarks>
/// One body in C# stands for all instances, and each of them can have machine code of its own. So a body is only right if it does the
/// same as each of them.
/// </remarks>
/// <param name="ForReferences">
/// The instance for all reference types, in which <see cref="ManagedModel.GetSharedReference"/> takes the place of the generic
/// parameters. Null if they have no code of their own.
/// </param>
/// <param name="ForValues">The instances with a value type for at least one of the parameters.</param>
/// <param name="ForAllTypes">
/// The instance whose code works for every type, in which <see cref="ManagedModel.GetUnknownType"/> takes the place of the parameters.
/// Null if the game has none.
/// </param>
/// <param name="IsForAllTypesNamed">
/// Whether anything in the metadata names an instance that runs that code. Otherwise it is only there for instances that a game makes with
/// reflection.
/// </param>
internal sealed record GenericInstances(ManagedMethod? ForReferences, ImmutableArray<ManagedMethod> ForValues, ManagedMethod? ForAllTypes, bool IsForAllTypesNamed)
{
	/// <summary>
	/// The number of instances with code of their own.
	/// </summary>
	public int Count => ForValues.Length + (ForReferences is null ? 0 : 1) + (ForAllTypes is null ? 0 : 1);
}
