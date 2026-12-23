using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// How a lifted method becomes IL: which values get locals and which instruction causes which effects.
/// </summary>
/// <remarks>
/// Produced by <see cref="IBodyPlanner"/> and consumed by <see cref="IBodyWriter"/>. All decisions about the shape of the source code
/// are made here. A mistake can make a body ugly or make the proof fail, but it cannot make a wrong body pass.
/// </remarks>
/// <param name="Method">The method.</param>
/// <param name="Locals">The types of the IL locals.</param>
/// <param name="Variables">The IL locals that stand for frame variables.</param>
/// <param name="Blocks">One plan for each block of the method, in the same order.</param>
/// <param name="Order">The numbers of all blocks in the order in which they are written. The entry comes first.</param>
/// <param name="Claims">Where the machine code and the IL are at corresponding places. The start of the method comes first.</param>
/// <param name="Rules">What the source can name, or null if nobody has decided anything about that yet.</param>
/// <param name="Defaults">The locals in which the default values of generic parameters are made, or null if there are none.</param>
/// <param name="HasChangedLoops">Whether the condition of a loop is at another place than in the machine code.</param>
/// <param name="Handlers">The <c>try</c> blocks and handlers, or null if there are none.</param>
internal sealed record BodyPlan(LiftedMethod Method, ImmutableArray<ManagedType> Locals, ImmutableArray<VariableBinding> Variables, ImmutableArray<PlannedBlock> Blocks, ImmutableArray<int> Order, ImmutableArray<PlannedClaim> Claims, EmissionRules? Rules = null, ImmutableDictionary<ManagedType, int>? Defaults = null, bool HasChangedLoops = false, HandlerPlan? Handlers = null);
