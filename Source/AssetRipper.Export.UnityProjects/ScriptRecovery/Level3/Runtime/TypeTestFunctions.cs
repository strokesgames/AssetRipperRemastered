using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Recognizes the functions that test and cast objects by everything they do.
/// </summary>
/// <remarks>
/// <para>
/// A type test returns null for null. Otherwise it asks the runtime whether the class of the object can be stored where the other
/// class is declared, and returns the object if so. If not, it returns null, unless a number in the class of the object says that it stands
/// for an object of Windows itself, which can have more interfaces than its class. No game has such objects in its own code.
/// </para>
/// <para>
/// A cast calls such a function and throws if it returns null for an object.
/// </para>
/// </remarks>
internal sealed class TypeTestFunctions
{
	private readonly NativeTracer tracer;
	private readonly RuntimeFunctions functions;
	private readonly IRuntimeLayout layout;
	private readonly NativeRegister first;
	private readonly NativeRegister second;

	/// <param name="tracer">The platform.</param>
	/// <param name="functions">The functions inside the runtime.</param>
	/// <param name="layout">The proven offsets.</param>
	public TypeTestFunctions(NativeTracer tracer, RuntimeFunctions functions, IRuntimeLayout layout)
	{
		this.tracer = tracer;
		this.functions = functions;
		this.layout = layout;
		first = tracer.ArgumentRegisters[0];
		second = tracer.ArgumentRegisters[1];
	}

	/// <summary>
	/// The role of a function, or null if it does not test objects.
	/// </summary>
	/// <param name="address">The address of the function.</param>
	/// <param name="isManaged">Whether a function is the code of a method of the game.</param>
	/// <param name="findThrown">Finds the name of the exception that another function always throws, or null.</param>
	public HelperRole? Find(ulong address, Func<ulong, bool> isManaged, Func<ulong, string?> findThrown)
	{
		return IsTest(tracer.Trace(address, functions.Contains, IsPossibleTest)) ? HelperRole.IsInstance
			: IsCast(tracer.Trace(address, a => functions.Contains(a) || findThrown(a) is not null, IsPossibleCast),
				a => !isManaged(a) && IsTest(tracer.Trace(a, functions.Contains, IsPossibleTest)),
				a => findThrown(a) == nameof(InvalidCastException)) ? HelperRole.CastClass
			: null;
	}

	/// <summary>
	/// Whether a path can belong to a type test: it tests something and asks the runtime then.
	/// </summary>
	private bool IsPossibleTest(ReadOnlySpan<NativeEvent> events, NativePathEnd? end)
	{
		return events switch
		{
			[] => end is null,
			[NativeCondition] => end is not NativePathEnd.Unknown,
			[NativeCondition, NativeCall call, ..] => functions.Find(call.Target) is RuntimeFunction.IsAssignableFrom,
			_ => false,
		};
	}

	/// <summary>
	/// Whether a path can belong to a cast: it tests something and passes both arguments on then.
	/// </summary>
	private bool IsPossibleCast(ReadOnlySpan<NativeEvent> events, NativePathEnd? end)
	{
		return events switch
		{
			[] => end is null,
			[NativeCondition] => end is not NativePathEnd.Unknown,
			[NativeCondition, NativeCall call, ..] => end is not NativePathEnd.Unknown && NativeFunctionTrace.IsEntry(call.Arguments[0], first) && NativeFunctionTrace.IsEntry(call.Arguments[1], second),
			_ => false,
		};
	}

	/// <summary>
	/// Whether a function returns its first argument if that is an instance of the class in the second one, otherwise null.
	/// </summary>
	private bool IsTest(NativeFunctionTrace trace)
	{
		if (!layout.TryGet(RuntimeOffset.ObjectClass, out int classOffset))
		{
			return false;
		}
		TermFactory terms = trace.Terms;
		Term reference = terms.Runtime(new EntryRegister(first), 64);
		Term type = terms.Runtime(new EntryRegister(second), 64);
		Term objectType = terms.Runtime(new LoadedValue(terms.Add(reference, terms.Constant((UInt128)classOffset, 64)), 8, 0), 64);
		Term isNull = terms.IsZero(reference);
		bool hasNull = false;
		bool hasInstance = false;
		bool hasOther = false;
		foreach (NativePath path in trace.Paths)
		{
			if (path is { End: NativePathEnd.Returns, Events: [NativeCondition { Condition: var only }] } && only == isNull)
			{
				if (path.Value != reference && path.Value is not { IsZero: true })
				{
					return false;
				}
				hasNull = true;
				continue;
			}
			if (path.Events is not [NativeCondition { Condition: var isObject }, NativeCall call, NativeCondition { Condition: var answer }, .. { } rest]
				|| isObject != terms.Not(isNull) || functions.Find(call.Target) is not RuntimeFunction.IsAssignableFrom || call.Arguments[0] != type || call.Arguments[1] != objectType)
			{
				return false;
			}
			// Clang tests only the lowest bit of a boolean on ARM64.
			Term bit = terms.Extract(call.Result, 0, 1);
			Term isNo = answer == bit || answer == terms.Not(bit) ? terms.Not(bit) : terms.IsZero(terms.Truncate(call.Result, 8));
			if (answer == terms.Not(isNo) && path.End is NativePathEnd.Returns && rest.IsEmpty && path.Value == reference)
			{
				hasInstance = true;
				continue;
			}
			if (answer != isNo)
			{
				return false;
			}
			if (path is { End: NativePathEnd.Returns, Value.IsZero: true } && (rest.IsEmpty || (rest.Length == 1 && IsAboutClass(rest[0], objectType))))
			{
				hasOther = true;
			}
			else if (rest.Length < 2 || !IsAboutClass(rest[0], objectType))
			{
				return false;
			}
		}
		return hasNull && hasInstance && hasOther;
	}

	/// <summary>
	/// Whether a function looks at a number in the class of the object.
	/// </summary>
	private static bool IsAboutClass(NativeEvent action, Term objectType)
	{
		if (action is not NativeCondition { Condition: { } condition })
		{
			return false;
		}
		while (condition.Kind is TermKind.Not or TermKind.Extract or TermKind.And or TermKind.Equal or TermKind.ZeroExtend && !condition.Arguments.IsEmpty)
		{
			condition = condition.Arguments[0];
		}
		return NativeFunctionTrace.TryGetLoad(condition, out LoadedValue? load) && NativeFunctionTrace.TryGetOffset(load.Address, out Term? start, out _) && start == objectType;
	}

	/// <summary>
	/// Whether a function returns its first argument if that is null or an instance of the class in the second one, and throws otherwise.
	/// </summary>
	/// <param name="trace">The ways through the function.</param>
	/// <param name="isTest">Whether another function is a type test.</param>
	/// <param name="throwsInvalidCast">Whether another function always throws an <see cref="InvalidCastException"/>.</param>
	private bool IsCast(NativeFunctionTrace trace, Func<ulong, bool> isTest, Func<ulong, bool> throwsInvalidCast)
	{
		if (!trace.IsComplete || trace.Paths.Length != 3)
		{
			return false;
		}
		TermFactory terms = trace.Terms;
		Term reference = terms.Runtime(new EntryRegister(first), 64);
		Term isNull = terms.IsZero(reference);
		bool hasNull = false;
		bool hasInstance = false;
		bool hasFailure = false;
		foreach (NativePath path in trace.Paths)
		{
			if (path is { End: NativePathEnd.Returns, Events: [NativeCondition { Condition: var only }] })
			{
				hasNull |= only == isNull && (path.Value == reference || path.Value is { IsZero: true });
				continue;
			}
			if (path.Events is not [NativeCondition { Condition: var isObject }, NativeCall call, NativeCondition { Condition: var answer }, .. { } rest]
				|| isObject != terms.Not(isNull) || !NativeFunctionTrace.IsEntry(call.Arguments[0], first) || !NativeFunctionTrace.IsEntry(call.Arguments[1], second) || !isTest(call.Target))
			{
				return false;
			}
			Term isNo = terms.IsZero(call.Result);
			hasInstance |= answer == terms.Not(isNo) && path.End is NativePathEnd.Returns && rest.IsEmpty && (path.Value == call.Result || path.Value == reference);
			hasFailure |= answer == isNo && path.End is NativePathEnd.NeverReturns && rest is [NativeCall failure] && throwsInvalidCast(failure.Target);
		}
		return hasNull && hasInstance && hasFailure;
	}
}
