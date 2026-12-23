using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// One step of a method that can be observed from outside.
/// </summary>
/// <remarks>
/// Produced only by <see cref="EffectRecorder"/>, on behalf of the machine code evaluator and of the IL evaluator. Consumed by the
/// planner, which generates IL that causes the same effects, and by the checker, which compares both lists in order.
/// </remarks>
internal sealed class Effect
{
	/// <inheritdoc cref="EffectKind"/>
	public EffectKind Kind { get; }

	/// <summary>
	/// Where the effect comes from: the address of the machine instruction or the index of the IL instruction. Only for messages.
	/// </summary>
	public long Origin { get; }

	/// <summary>
	/// The operands. <see cref="EffectKind"/> says what they are.
	/// </summary>
	public ImmutableArray<Term> Arguments { get; }

	/// <summary>
	/// The type the effect is about, or null.
	/// </summary>
	public ManagedType? Type { get; }

	/// <summary>
	/// The method that is called, or null.
	/// </summary>
	public ManagedMethod? Method { get; }

	/// <summary>
	/// The exception of a <see cref="EffectKind.ThrowIf"/>.
	/// </summary>
	public RuntimeException Exception { get; }

	/// <summary>
	/// The value the effect yields, or null if it yields none.
	/// </summary>
	public Term? Result { get; }

	/// <summary>
	/// How the called method was identified. Only machine code needs it, so it is <see cref="CalleeEvidence.None"/> for IL.
	/// </summary>
	public CalleeEvidence Evidence { get; }

	/// <summary>
	/// The variables that the code of the method uses if it is in the machine code in place of the call.
	/// </summary>
	public ImmutableArray<CalleeFrame> Frames { get; }

	/// <summary>
	/// What happens if the effect throws, or null if the exception leaves the method or nobody wants to know.
	/// </summary>
	public ExceptionWay? Way { get; }

	/// <summary>
	/// Whether the effect is the call of a method that is known not to throw.
	/// </summary>
	public bool NeverThrows { get; private init; }

	/// <summary>
	/// Whether the effect can throw an exception. Everything can that runs code of the runtime or of another method.
	/// </summary>
	public bool CanThrow => !NeverThrows && Kind is not (EffectKind.Store or EffectKind.MemoryBarrier);

	internal Effect(EffectKind kind, long origin, ImmutableArray<Term> arguments, ManagedType? type = null, ManagedMethod? method = null,
		RuntimeException exception = RuntimeException.None, Term? result = null, CalleeEvidence evidence = CalleeEvidence.None, ExceptionWay? way = null,
		ImmutableArray<CalleeFrame> frames = default)
	{
		Kind = kind;
		Origin = origin;
		Arguments = arguments;
		Type = type;
		Method = method;
		Exception = exception;
		Result = result;
		Evidence = evidence;
		Frames = frames.IsDefault ? [] : frames;
		Way = way;
	}

	/// <summary>
	/// The same effect with other operands.
	/// </summary>
	public Effect Change(ImmutableArray<Term> arguments)
	{
		return new Effect(Kind, Origin, arguments, Type, Method, Exception, Result, Evidence, Way, Frames) { NeverThrows = NeverThrows };
	}

	/// <summary>
	/// The same call, which is known not to throw.
	/// </summary>
	public Effect WithoutException()
	{
		return new Effect(Kind, Origin, Arguments, Type, Method, Exception, Result, Evidence, Way, Frames) { NeverThrows = true };
	}

	/// <summary>
	/// Whether two effects do the same, wherever they come from and however their callee was identified.
	/// </summary>
	public bool IsSameAs(Effect other)
	{
		return Kind == other.Kind
			&& Type == other.Type
			&& Method == other.Method
			&& Exception == other.Exception
			&& Result == other.Result
			&& Arguments.SequenceEqual(other.Arguments);
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		string target = Method?.ToString() ?? Type?.ToString() ?? (Exception is RuntimeException.None ? "" : Exception.ToString());
		string result = Result is null ? "" : $"{Result} = ";
		return $"{result}{Kind}<{target}>({string.Join(", ", Arguments)})";
	}
}
