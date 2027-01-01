using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Proves what the native functions do that generated code calls.
/// </summary>
/// <remarks>
/// <para>
/// A proof starts from something with a name: a function that the runtime exports, a C function that the loader finds by name, or the
/// name of an exception class. It needs the whole code of the helper, and nothing that generated code does with the helper may
/// speak against it.
/// </para>
/// <para>
/// The answer for an address depends only on the binary. Answers are computed on demand and kept.
/// </para>
/// </remarks>
internal sealed class RuntimeHelpers : IRuntimeHelpers
{
	/// <summary>
	/// The C functions that generated code uses, by the name under which the loader finds them.
	/// </summary>
	private static readonly FrozenDictionary<string, HelperRole> ImportedRoles = new Dictionary<string, HelperRole>(StringComparer.Ordinal)
	{
		["memset"] = HelperRole.FillMemory,
		["memcpy"] = HelperRole.CopyMemory,
		["memmove"] = HelperRole.CopyMemory,
		["__stack_chk_fail"] = HelperRole.StackCheckFailed,
	}.ToFrozenDictionary(StringComparer.Ordinal);

	/// <summary>
	/// The C++ functions for exceptions.
	/// </summary>
	private static readonly FrozenDictionary<string, HelperRole> HandlerRoles = new Dictionary<string, HelperRole>(StringComparer.Ordinal)
	{
		["__cxa_begin_catch"] = HelperRole.BeginCatch,
		["__cxa_end_catch"] = HelperRole.EndCatch,
		["__cxa_allocate_exception"] = HelperRole.AllocateWrapper,
		["__cxa_throw"] = HelperRole.ThrowWrapper,
	}.ToFrozenDictionary(StringComparer.Ordinal);

	private static readonly FrozenDictionary<string, HelperRole> ExceptionRoles = new Dictionary<string, HelperRole>(StringComparer.Ordinal)
	{
		[nameof(NullReferenceException)] = HelperRole.ThrowNullReference,
		[nameof(IndexOutOfRangeException)] = HelperRole.ThrowIndexOutOfRange,
		[nameof(DivideByZeroException)] = HelperRole.ThrowDivideByZero,
		[nameof(OverflowException)] = HelperRole.ThrowOverflow,
		[nameof(InvalidCastException)] = HelperRole.ThrowInvalidCast,
		[nameof(ArrayTypeMismatchException)] = HelperRole.ThrowArrayTypeMismatch,
	}.ToFrozenDictionary(StringComparer.Ordinal);

	/// <summary>
	/// How many of a hundred calls have to come after a certain test if the function itself says nothing. In the others, the test is too far
	/// away to be seen.
	/// </summary>
	private const int MinimumShare = 90;

	/// <summary>
	/// The same for a function that could be the right one by what it does.
	/// </summary>
	private const int MinimumShareWithCode = 50;

	/// <summary>
	/// The number of calls for which the object of the test has to be known.
	/// </summary>
	private const int MinimumUses = 3;

	private readonly ConcurrentDictionary<ulong, RuntimeHelper?> helpers = new();
	private readonly Lazy<ILookup<HelperRole, RuntimeHelper>> helpersByRole;
	private readonly CodeRunReader code;
	private readonly IImageSymbols symbols;
	private readonly NativeTracer tracer;
	private readonly NoReturnAnalysis returns;
	private readonly RuntimeFunctions functions;
	private readonly ForwardedRoles forwarded;
	private readonly TypeTestFunctions typeTests;
	private readonly ExceptionNames exceptions;
	private readonly GeneratedCodeCensus census;
	private readonly IRuntimeLayout layout;
	private readonly Func<ulong, bool> isManaged;
	private readonly NativeRegister first;
	private readonly int? listPosition;
	private readonly NativeThrows? throws;
	private readonly MathLibrary? mathLibrary;

	/// <inheritdoc/>
	public ulong? StoreFunction { get; }

	/// <param name="code">The code of the image.</param>
	/// <param name="symbols">The names of imported and exported functions.</param>
	/// <param name="tracer">Shows what a function does.</param>
	/// <param name="returns">Tells which functions do not return.</param>
	/// <param name="functions">The functions inside the runtime.</param>
	/// <param name="exceptions">Tells which exception a function throws.</param>
	/// <param name="census">How generated code calls the functions.</param>
	/// <param name="layout">The proven offsets.</param>
	/// <param name="isManaged">Whether an address belongs to a managed method.</param>
	/// <param name="listPosition">Where the metadata has its lists of slots, see <see cref="IMetadataUsages.ListPosition"/>.</param>
	/// <param name="throws">The functions that throw, or null if nobody asks for them.</param>
	/// <param name="mathLibrary">Finds the functions of a C runtime inside the image, or null if there is none.</param>
	public RuntimeHelpers(CodeRunReader code, IImageSymbols symbols, NativeTracer tracer, NoReturnAnalysis returns, RuntimeFunctions functions,
		ExceptionNames exceptions, GeneratedCodeCensus census, IRuntimeLayout layout, Func<ulong, bool> isManaged, int? listPosition = null, NativeThrows? throws = null, MathLibrary? mathLibrary = null)
	{
		this.throws = throws;
		this.code = code;
		this.symbols = symbols;
		this.tracer = tracer;
		this.returns = returns;
		this.functions = functions;
		this.exceptions = exceptions;
		this.census = census;
		this.layout = layout;
		this.isManaged = isManaged;
		this.listPosition = listPosition;
		this.mathLibrary = mathLibrary;
		forwarded = new ForwardedRoles(tracer, functions);
		typeTests = new TypeTestFunctions(tracer, functions, layout);
		first = tracer.ArgumentRegisters[0];
		StoreFunction = symbols.FindExport(RuntimeFunctions.StoreExport);
		helpersByRole = new Lazy<ILookup<HelperRole, RuntimeHelper>>(() => census.Calls.Keys.Order().AsParallel().AsOrdered().Select(Find).OfType<RuntimeHelper>().ToLookup(h => h.Role));
	}

	/// <inheritdoc/>
	public RuntimeHelper? Find(ulong address)
	{
		return helpers.GetOrAdd(address, Prove);
	}

	/// <inheritdoc/>
	public IReadOnlyList<RuntimeHelper> GetAll(HelperRole role)
	{
		return [.. helpersByRole.Value[role]];
	}

	private RuntimeHelper? Prove(ulong address)
	{
		// A helper that no method calls in the usual way has no evidence from its callers.
		if (!isManaged(address) && FindHandlerRole(address) is { } handlerRole)
		{
			return new RuntimeHelper(address, handlerRole, handlerRole is HelperRole.ThrowWrapper or HelperRole.Rethrow);
		}
		return !isManaged(address)
			&& census.Calls.TryGetValue(address, out CallTargetUse? use)
			&& (FindNumberFunction(address) is null ? FindRole(address) : HelperRole.ComputeNumber) is { } role
			&& IsUsedAs(role, use)
				? new RuntimeHelper(address, role, returns.NeverReturns(address), role is HelperRole.ComputeNumber ? FindNumberFunction(address) : null)
				: null;
	}

	/// <summary>
	/// The function of the C library that computes a number. The loader finds it by its name, or it is a part of the image.
	/// </summary>
	private NativeNumberFunction? FindNumberFunction(ulong address)
	{
		return FindImport(address) is { Length: > 0 } name ? NativeNumberFunction.Find(name) : mathLibrary?.Find(address);
	}

	/// <summary>
	/// The name of the function of another binary to which an address jumps, or an empty text if it has none. Null if the address is not
	/// such a jump.
	/// </summary>
	private string? FindImport(ulong address)
	{
		return code.Read(address) is { End: CodeRunEnd.JumpThroughPointer, IsImportStub: true } jump
			? symbols.FindImport(jump.Pointer) ?? ""
			: null;
	}

	/// <summary>
	/// The role of a function that only code for exceptions calls. It stands on its own, because on Windows that code is outside of the
	/// methods and does not count as a caller.
	/// </summary>
	private HelperRole? FindHandlerRole(ulong address)
	{
		if (FindImport(address) is { } name)
		{
			return HandlerRoles.TryGetValue(name, out HelperRole imported) ? imported : null;
		}
		return throws is null ? null
			: throws.IsThrow(address) ? HelperRole.ThrowWrapper
			: throws.PassesOn(address) ? HelperRole.Rethrow
			: forwarded.IsClassTest(address) ? HelperRole.IsAssignableFrom
			: null;
	}

	private HelperRole? FindRole(ulong address)
	{
		if (FindImport(address) is { } name)
		{
			return ImportedRoles.TryGetValue(name, out HelperRole imported) ? imported : null;
		}
		if (forwarded.Find(address) is { } role)
		{
			return role;
		}
		if (exceptions.ThrowsArgument(address))
		{
			return HelperRole.Throw;
		}
		if (exceptions.FindThrown(address) is { } exception)
		{
			return ExceptionRoles.TryGetValue(exception, out HelperRole thrown) ? thrown : null;
		}
		if (exceptions.FindCreated(address) is { } created)
		{
			return created switch
			{
				nameof(ArrayTypeMismatchException) => HelperRole.CreateArrayTypeMismatch,
				nameof(IndexOutOfRangeException) => HelperRole.CreateIndexOutOfRange,
				_ => null,
			};
		}
		NativeFunctionTrace trace = tracer.Trace(address, a => functions.Contains(a) || exceptions.FindThrown(a) is not null, IsPossibleCheck, 2);
		return IsConditionalClassInitialization(trace) ? HelperRole.InitializeClass
			: IsNullCheck(trace) ? HelperRole.CheckNull
			: IsMemoryBarrier(trace) ? HelperRole.MemoryBarrier
			: FindClassPreparation(address) is { } preparation ? preparation
			: IsMethodPreparation(address) ? HelperRole.PrepareMethod
			: StackProbe.IsMatch(code, address) ? HelperRole.ProbeStack
			: AtomicExchange.IsMatch(code, address, tracer.ArgumentRegisters) || Arm64AtomicExchange.IsMatch(code, address, a => forwarded.Find(a) is HelperRole.WriteBarrier) ? HelperRole.CompareExchange
			: MetadataInitialization.IsMatch(tracer, address) ? HelperRole.InitializeMetadata
			: listPosition is { } position && MethodMetadataInitialization.IsMatch(tracer, address, position) ? HelperRole.InitializeMethodMetadata
			: typeTests.Find(address, isManaged, exceptions.FindThrown);
	}

	/// <summary>
	/// Whether a path can belong to a function that only tests something and may call another one then, or that is a memory barrier.
	/// </summary>
	private static bool IsPossibleCheck(ReadOnlySpan<NativeEvent> events, NativePathEnd? end)
	{
		return end is not NativePathEnd.Unknown && events switch
		{
			[] => end is null,
			[NativeBarrier] or [NativeCondition] or [NativeCondition, NativeCall] => true,
			_ => false,
		};
	}

	/// <summary>
	/// Whether the calls in generated code fit a role.
	/// </summary>
	private static bool IsUsedAs(HelperRole role, CallTargetUse use)
	{
		return role switch
		{
			HelperRole.InitializeMethodMetadata => use.SlotAddresses == 0 && use.Classes == 0 && use.OtherMetadata == 0 && use.StoredAddresses == 0,
			HelperRole.InitializeMetadata => use.SlotAddresses > 0 && use.Classes == 0 && use.OtherMetadata == 0 && use.OtherConstants == 0,
			HelperRole.InitializeClass or HelperRole.PrepareClass or HelperRole.SetUpClass or HelperRole.AllocateObject or HelperRole.AllocateArray or HelperRole.Box
				=> use.SlotAddresses == 0 && use.OtherMetadata == 0 && use.OtherConstants == 0,
			HelperRole.GetTypeObject => use.SlotAddresses == 0 && use.Classes == 0 && use.OtherConstants == 0,
			HelperRole.WriteBarrier => use.StoredAddresses > 0 && use.SlotAddresses == 0 && use.Classes == 0 && use.OtherMetadata == 0 && use.OtherConstants == 0,
			_ => true,
		};
	}

	/// <summary>
	/// Whether a function runs a static constructor unless the class says that it has run.
	/// </summary>
	private bool IsConditionalClassInitialization(NativeFunctionTrace trace)
	{
		if (!trace.IsComplete || trace.Paths.Length != 2 || !trace.Paths.All(p => p.End is NativePathEnd.Returns && NativeFunctionTrace.IsWithoutResult(p))
			|| !layout.TryGet(RuntimeOffset.ClassConstructorFinished, out int offset))
		{
			return false;
		}
		TermFactory terms = trace.Terms;
		Term type = terms.Runtime(new EntryRegister(first), 64);
		Term finished = terms.Runtime(new LoadedValue(terms.Add(type, terms.Constant((UInt128)offset, 64)), 4, 0), 32);
		Term isUnfinished = terms.IsZero(finished);
		return trace.Paths.Any(p => p.Events is [NativeCondition condition] && condition.Condition == terms.Not(isUnfinished))
			&& trace.Paths.Any(p => p.Events is [NativeCondition condition, NativeCall call] && condition.Condition == isUnfinished
				&& functions.Find(call.Target) is RuntimeFunction.InitializeClass && call.Arguments[0] == type);
	}

	/// <summary>
	/// Finds out whether a function prepares the class that it gets, unless the preparation fails. It returns the class or, in Unity 2020 and
	/// before, <see langword="true"/>, which can also be what the called function says.
	/// </summary>
	private HelperRole? FindClassPreparation(ulong address)
	{
		if (FollowClassPreparation(address) is not { } trace)
		{
			return null;
		}
		if (!trace.IsComplete || !trace.ReturningPaths.Any() || !trace.ReturningPaths.All(p => FindOnlyCall(p) is { } call && functions.Find(call.Target) is RuntimeFunction.PrepareClass))
		{
			return null;
		}
		return trace.ReturningPaths.All(p => IsPassedThrough(p, out _)) ? HelperRole.PrepareClass
			: trace.ReturningPaths.All(p => p.Value is { } value && (trace.Terms.Truncate(value, 8) == trace.Terms.Constant(UInt128.One, 8) || trace.Terms.Truncate(value, 8) == trace.Terms.Truncate(p.Calls.Single().Result, 8))) ? HelperRole.SetUpClass
			: null;
	}

	/// <summary>
	/// Follows a function that calls the one that prepares a class before anything else, or that has a copy of it there. Returns null for any
	/// other function.
	/// </summary>
	private NativeFunctionTrace? FollowClassPreparation(ulong address)
	{
		const int MaximumPaths = 2;
		return code.Read(address) switch
		{
			{ End: CodeRunEnd.Call } start when functions.Find(start.Last.NearBranchTarget) is RuntimeFunction.PrepareClass => tracer.Trace(address, functions.Contains, IsPossiblePreparation, MaximumPaths),
			{ End: CodeRunEnd.ConditionalJump } => functions.ClassPreparation?.Trace(address, functions.Contains, MaximumPaths),
			_ => null,
		};
	}

	/// <summary>
	/// Whether a function makes the runtime generic context of the method that it gets.
	/// </summary>
	/// <remarks>
	/// No exported function leads there. But generated code calls it only if the method has no context yet, and nothing else could be done
	/// about that. Usually the function hands over the method to another one and returns it. The native compiler can also have put the code
	/// of the other one there, and then nearly all calls have to show the test.
	/// </remarks>
	private bool IsMethodPreparation(ulong address)
	{
		CallTargetUse use = census.Calls[address];
		if (!layout.TryGet(RuntimeOffset.MethodRuntimeGenericContext, out int offset) || use.SkippedByPointerOfMethod.GetValueOrDefault(offset) < MinimumUses
			|| use.SkippedByPointer.Count > 1)
		{
			return false;
		}
		long share = use.SkippedByPointer[offset] * 100L / use.Calls;
		return share >= MinimumShare || share >= MinimumShareWithCode && tracer.Trace(address, functions.Contains, IsPossiblePreparation, 1) is { IsComplete: true, Paths: [{ End: NativePathEnd.Returns } path] } && IsPassedThrough(path, out _);
	}

	/// <summary>
	/// Whether a path can belong to a function that hands over its argument to another one before anything else.
	/// </summary>
	private bool IsPossiblePreparation(ReadOnlySpan<NativeEvent> events, NativePathEnd? end)
	{
		return end is not NativePathEnd.Unknown && (events.IsEmpty ? end is null : events[0] is NativeCall call && NativeFunctionTrace.IsEntry(call.Arguments[0], first));
	}

	/// <summary>
	/// Whether a path has a single call, with the first argument of the function, and then returns that argument.
	/// </summary>
	private bool IsPassedThrough(NativePath path, [NotNullWhen(true)] out NativeCall? call)
	{
		call = FindOnlyCall(path);
		return call is not null && path.Value is { } value && NativeFunctionTrace.IsEntry(value, first);
	}

	/// <summary>
	/// The call of a path that does nothing else and hands over the first argument of the function, or null.
	/// </summary>
	private NativeCall? FindOnlyCall(NativePath path)
	{
		return path.Calls.ToArray() is [NativeCall only] && NativeFunctionTrace.IsEntry(only.Arguments[0], first) && path.Events.All(e => e is NativeCall or NativeCondition) ? only : null;
	}

	private bool IsNullCheck(NativeFunctionTrace trace)
	{
		if (!trace.IsComplete || trace.Paths.Length != 2)
		{
			return false;
		}
		Term isNull = trace.Terms.IsZero(trace.Terms.Runtime(new EntryRegister(first), 64));
		return trace.Paths.Any(p => p is { End: NativePathEnd.Returns, Events: [NativeCondition condition] } && condition.Condition == trace.Terms.Not(isNull)
				&& NativeFunctionTrace.IsWithoutResult(p))
			&& trace.Paths.Any(p => p is { End: NativePathEnd.NeverReturns, Events: [NativeCondition condition, NativeCall call] } && condition.Condition == isNull
				&& exceptions.FindThrown(call.Target) == nameof(NullReferenceException));
	}

	private static bool IsMemoryBarrier(NativeFunctionTrace trace)
	{
		return trace.Paths is [{ End: NativePathEnd.Returns, Events: [NativeBarrier] } path] && NativeFunctionTrace.IsWithoutResult(path);
	}
}
