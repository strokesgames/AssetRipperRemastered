using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// One step of a generated body, after which the evaluation stack is empty.
/// </summary>
internal abstract record PlannedStatement;

/// <summary>
/// Puts a value into a local.
/// </summary>
/// <param name="Local">The number of the IL local.</param>
/// <param name="Value">The value.</param>
internal abstract record LocalStatement(int Local, Term Value) : PlannedStatement;

/// <summary>
/// Computes a value and keeps it in a local, because it is used more than once or because a later effect would change it.
/// </summary>
/// <remarks>
/// Reading a field can check an object for null or initialize a class. These are the next effects of the block then.
/// </remarks>
/// <param name="Local">The number of the IL local.</param>
/// <param name="Value">The value.</param>
internal sealed record EvaluateStatement(int Local, Term Value) : LocalStatement(Local, Value);

/// <summary>
/// Puts a structure together in a local, field by field, because no expression gives the whole.
/// </summary>
/// <param name="Local">The number of the IL local.</param>
/// <param name="Value">The structure.</param>
internal sealed record FillStatement(int Local, Term Value) : LocalStatement(Local, Value);

/// <summary>
/// Causes some consecutive effects of the block with one IL instruction and its operands.
/// </summary>
/// <remarks>
/// IL often does several things at once: <c>callvirt</c> checks for null and calls, <c>newobj</c> allocates and calls a constructor,
/// and <c>stsfld</c> initializes a class and stores. The effects of a block are divided into such groups in order, and none is left out.
/// </remarks>
/// <param name="Effects">The effects, in the order in which the instruction causes them.</param>
/// <param name="ResultLocal">The local that keeps the value of the last effect that yields one, or null if nothing uses it.</param>
/// <param name="Location">
/// What an assignment has on its left side, or null if the statement is none. It can be a field with a structure, or only one of the fields
/// in there.
/// </param>
internal sealed record EffectStatement(ImmutableArray<Effect> Effects, int? ResultLocal, Term? Location = null) : PlannedStatement;

/// <summary>
/// Calls a constructor that does nothing and that the machine code therefore does not contain.
/// </summary>
/// <param name="Constructor">The constructor of the base type, without parameters.</param>
internal sealed record EmptyConstructorStatement(ManagedMethod Constructor) : PlannedStatement;
