using AsmResolver.DotNet;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// A method of the game that is compared with the one of the compiled scripts.
/// </summary>
/// <param name="Key">The key of the method.</param>
/// <param name="Method">The method from before the repair. It has a body.</param>
/// <param name="Counterpart">The method of the compiled scripts, or null if they do not have it.</param>
/// <param name="IsStub">Whether there was no code before the repair already.</param>
/// <param name="IsTouched">Whether its file changed.</param>
internal sealed record CheckedMethod(MethodKey Key, MethodDefinition Method, MethodDefinition? Counterpart, bool IsStub, bool IsTouched);
