using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// IL for a method together with what is needed to prove it.
/// </summary>
/// <remarks>
/// <para>
/// Produced by <see cref="IBodyWriter"/>. Consumed by <see cref="IBodyChecker"/> and, once accepted, by
/// <see cref="IGeneratedBodyImporter"/>.
/// </para>
/// <para>
/// The operands of <see cref="Body"/> are the definitions and signatures of <see cref="ManagedType"/>, <see cref="ManagedField"/> and
/// <see cref="ManagedMethod"/>, not imported into the module of the method, because importing changes the module and must not happen
/// for a body that is rejected. No part changes the body after the checker accepted it, except for importing those operands, and for the
/// one load that <see cref="StateMachines.IteratorFinisher"/> moves.
/// </para>
/// <para>
/// The body belongs to no method yet. Its stack size cannot be computed before <see cref="IGeneratedBodyImporter"/> attaches it,
/// because <c>ret</c> takes a value from the stack or not.
/// </para>
/// </remarks>
/// <param name="Body">The IL.</param>
/// <param name="Witness">What the checker needs to know about it.</param>
/// <param name="HasChangedLoops">Whether another body that is closer to the machine code can be generated.</param>
internal sealed record GeneratedBody(CilMethodBody Body, Witness Witness, bool HasChangedLoops = false);
