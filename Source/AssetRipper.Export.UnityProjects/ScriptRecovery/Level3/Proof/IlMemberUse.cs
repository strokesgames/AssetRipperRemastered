using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// A member that an instruction names.
/// </summary>
/// <param name="Caller">The method that contains the instruction.</param>
/// <param name="Instruction">The index of the instruction in that method.</param>
/// <param name="Code">The operation.</param>
/// <param name="Member">The <see cref="ManagedType"/>, <see cref="ManagedField"/> or <see cref="ManagedMethod"/>.</param>
/// <param name="Receiver">The object or location whose member it is, or null for a static member, a type or a constructor of a new object.</param>
/// <param name="IsChecked">Whether the receiver was certainly not null when the instruction ran. Only a <c>call</c> says so.</param>
internal sealed record IlMemberUse(ManagedMethod Caller, int Instruction, CilCode Code, object Member, IlValue? Receiver, bool IsChecked = false);
