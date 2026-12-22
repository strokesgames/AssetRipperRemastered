using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Evaluates the accessors of auto-properties in place of their calls.
/// </summary>
/// <remarks>
/// <para>
/// Native compilers put these accessors into their callers, so the machine code uses the backing field where the source uses the
/// property. The IL has to name the property, because the name of the field is not valid in C#.
/// </para>
/// <para>
/// What counts is the body that the accessor has in the exported assembly. It is evaluated like any other IL, so nothing depends on
/// whether it is the original one.
/// </para>
/// </remarks>
internal sealed class AccessorExpansion : IIlExpansion
{
	private readonly IlContext context;
	private readonly IReadOnlySet<int>? calls;

	/// <param name="context">What the path is evaluated with.</param>
	/// <param name="calls">The indices of the calls to replace, or null for every call of an accessor.</param>
	public AccessorExpansion(IlContext context, IReadOnlySet<int>? calls)
	{
		this.context = context;
		this.calls = calls;
	}

	/// <inheritdoc/>
	public IlExit? Evaluate(IlState caller, int index, ManagedMethod method, ImmutableArray<Term> arguments, Func<IlState, IlExit> evaluate)
	{
		return (calls is null || calls.Contains(index)) && Enter(method, arguments) is { } state ? evaluate(state) : null;
	}

	private IlState? Enter(ManagedMethod method, ImmutableArray<Term> arguments)
	{
		if (!CompilerPatterns.IsAutoPropertyAccessor(method.Definition) || method.Definition.CilMethodBody is not { } body || !OnlyAccessesField(body))
		{
			return null;
		}
		ImmutableArray<ManagedType> types = method.ArgumentTypes;
		return new IlState(method, new IlCode(body), 0, [.. types.Select((t, i) => new IlSlot(t, context.FromLocation(arguments[i], t)))], []);
	}

	/// <inheritdoc/>
	public Term CreateVariable(ManagedType type)
	{
		throw IlEvaluationException.Unknown("newobj of a structure");
	}

	/// <summary>
	/// Whether a body is the one that the compiler writes for such an accessor, whatever field it names.
	/// </summary>
	private static bool OnlyAccessesField(CilMethodBody body)
	{
		return body.LocalVariables.Count == 0
			&& body.ExceptionHandlers.Count == 0
			&& body.Instructions.All(i => i.IsLdarg() || i.OpCode.Code is CilCode.Ldfld or CilCode.Stfld or CilCode.Ldsfld or CilCode.Stsfld or CilCode.Ret)
			&& body.Instructions.Count(i => i.OpCode.Code is CilCode.Ldfld or CilCode.Stfld or CilCode.Ldsfld or CilCode.Stsfld) == 1;
	}
}
