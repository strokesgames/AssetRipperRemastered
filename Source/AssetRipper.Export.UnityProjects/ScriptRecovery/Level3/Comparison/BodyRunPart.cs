using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// What evaluates a body until something throws an exception.
/// </summary>
/// <param name="Terms">The factory of all values.</param>
/// <param name="Model">The types.</param>
/// <param name="Recorder">Where the effects go.</param>
/// <param name="Evaluator">The evaluator.</param>
internal sealed record BodyRunPart(TermFactory Terms, ManagedModel Model, EffectRecorder Recorder, IlEvaluator Evaluator);
