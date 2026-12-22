using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// A variable in the frame of a method whose address the method uses, such as the target of an <c>out</c> argument.
/// </summary>
/// <remarks>
/// Its memory is reached through <see cref="TermFactory.VariableAddress"/>. A stack slot whose address is never taken is no
/// variable: its value is simply a term.
/// </remarks>
/// <param name="Index">The number of the variable.</param>
/// <param name="Type">The type of the variable.</param>
internal sealed record FrameVariable(int Index, ManagedType Type);
