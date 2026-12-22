using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Generates IL for a lifted method.
/// </summary>
/// <remarks>
/// Produced by the emission part from an <see cref="IBodyPlanner"/> and an <see cref="IBodyWriter"/>. Consumed by
/// <see cref="NativeBodyEngine"/>. The generator is not trusted: whatever it returns is checked.
/// </remarks>
internal interface IBodyGenerator
{
	/// <summary>
	/// Generates the body of a method.
	/// </summary>
	/// <exception cref="StubException">The method has no counterpart in C#. The reason names what is missing.</exception>
	GeneratedBody Generate(LiftedMethod method);
}
