using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Resolves direct calls with the evidence at the call site.
/// </summary>
/// <remarks>
/// <para>
/// The rules are tried in the order of <see cref="CalleeEvidence"/>, and the first one that leaves exactly one method decides. A
/// method whose arguments cannot be read, for example because the layout of a structure is not known, is never ruled out, so it
/// keeps the call unresolved unless the caller passes the <c>MethodInfo</c> of another one.
/// </para>
/// <para>
/// The instances of a generic method for reference types and enums share their code, and the owners of an address only include the
/// instances that the metadata names. Without a <c>MethodInfo</c>, the type of the object has to say which instance it is.
/// </para>
/// </remarks>
internal sealed class CalleeResolver : ICalleeResolver
{
	/// <summary>
	/// How many methods keep their placement.
	/// </summary>
	private const int MaximumPlacements = 16384;

	private readonly ManagedModel model;
	private readonly IGameMethods methods;
	private readonly ICallingConvention convention;
	private readonly IAccessRules access;
	private readonly IConstantFunctions? constants;
	private readonly RecentAnswers<ManagedMethod, MethodPlacement?> placements = new(MaximumPlacements);
	private readonly ConcurrentDictionary<ulong, FoldedMethods> foldedMethods = new();

	/// <param name="model">The types.</param>
	/// <param name="methods">The addresses of the methods.</param>
	/// <param name="convention">Where the arguments are.</param>
	/// <param name="access">Which members the source can name.</param>
	/// <param name="constants">The methods that only return a constant, or null if there are none.</param>
	public CalleeResolver(ManagedModel model, IGameMethods methods, ICallingConvention convention, IAccessRules access, IConstantFunctions? constants = null)
	{
		this.model = model;
		this.methods = methods;
		this.convention = convention;
		this.access = access;
		this.constants = constants;
	}

	/// <inheritdoc/>
	public CalleeResolution Resolve(CallSite site)
	{
		ImmutableArray<ManagedMethod> owners = site.Originals.IsEmpty ? methods.GetOwners(site.Target) : [.. site.Originals.SelectMany(a => methods.GetOwners(a))];
		CalleeResolution resolution = owners switch
		{
			[] => throw new StubException(StubReason.NoMatchingCallee),
			[ManagedMethod owner] => ResolveSoleOwner(site, owner),
			_ => ResolveOneOf(site, foldedMethods.GetOrAdd(site.Target, _ => new FoldedMethods(owners, GetPlacement))),
		};
		ManagedMethod method = resolution.Method;
		if (VirtualMethods.IsOverridable(method)
			&& !(VirtualMethods.IsThis(site.Caller, resolution.Arguments[0]) && site.Caller.Owner != method.Owner && model.IsAssignable(site.Caller.Owner, method.Owner))
			&& !(site.Boxed is { } boxed && VirtualMethods.FindImplementation(model, method, boxed) == method))
		{
			throw new StubException(StubReason.DirectCallToOverridableMethod, method.ToString());
		}
		return resolution;
	}

	private CalleeResolution ResolveSoleOwner(CallSite site, ManagedMethod owner)
	{
		if (HasGenericParameters(owner))
		{
			throw new StubException(StubReason.GenericCode, owner.ToString());
		}
		// The convention says why it cannot place the arguments, which is the better reason.
		MethodPlacement placement = GetPlacement(owner) ?? convention.GetPlacement(owner);
		ImmutableArray<Term> arguments = Read(site, owner, placement);
		if (site.Arguments.ReadMethodInfo(placement) is { Kind: TermKind.MethodHandle, Tag: ManagedMethod passed } && IsAt(site.Target, passed, owner))
		{
			return passed == owner ? new CalleeResolution(owner, arguments, CalleeEvidence.SoleOwner)
				: new CalleeResolution(passed, Read(site, passed, GetPlacement(passed) ?? placement), CalleeEvidence.MethodInfo);
		}
		return FindInstance(site, owner, arguments) is { } instance
			? Accept(instance, instance == owner ? arguments : Read(site, instance, GetPlacement(instance) ?? placement), CalleeEvidence.SoleOwner)
			: throw new StubException(StubReason.NoMatchingCallee, owner.ToString());
	}

	/// <summary>
	/// Whether the method that a caller passes is the owner of an address or another instance of it with the same code. The metadata does not
	/// name every instance, for example those that shared code only finds through its generic context.
	/// </summary>
	private bool IsAt(ulong address, ManagedMethod passed, ManagedMethod owner)
	{
		return passed == owner || (passed.Definition == owner.Definition && passed.IsGeneric && methods.GetAddress(passed) == address);
	}

	/// <summary>
	/// Decides between several methods. The kinds of evidence are tried from the strongest to the weakest.
	/// </summary>
	private CalleeResolution ResolveOneOf(CallSite site, FoldedMethods folded)
	{
		return ResolveByMethodInfo(site, folded)
			?? ResolveConstructor(site, folded)
			?? ResolveByArguments(site, folded);
	}

	private CalleeResolution? ResolveByMethodInfo(CallSite site, FoldedMethods folded)
	{
		foreach (FoldedMethodGroup group in folded.Groups)
		{
			if (site.Arguments.ReadMethodInfo(group.Placement) is { Kind: TermKind.MethodHandle, Tag: ManagedMethod method }
				&& (group.Contains(method) || (method.IsGeneric && group.HasDefinition(method.Definition) && methods.GetAddress(method) == site.Target)))
			{
				return new CalleeResolution(method, Read(site, method, GetPlacement(method) ?? group.Placement), CalleeEvidence.MethodInfo);
			}
		}
		return null;
	}

	/// <summary>
	/// Finds the constructor in a call on an object that has not been constructed yet.
	/// </summary>
	/// <remarks>
	/// <para>
	/// C# calls nothing else on such an object. If the type of the object has a constructor at the address, it is the one that the source
	/// names. Otherwise the native compiler has put the constructor of that type into the caller, and what is left is the call of the
	/// next one, which belongs to the nearest base type that has one here.
	/// </para>
	/// <para>
	/// A constructor calls either <c>this(...)</c> or <c>base(...)</c>. If both are at the address, nothing tells which one it was.
	/// </para>
	/// <para>
	/// A constructor whose arguments cannot be read could be the right one, too, so it leaves the call unresolved.
	/// </para>
	/// </remarks>
	private CalleeResolution? ResolveConstructor(CallSite site, FoldedMethods folded)
	{
		foreach (Term instance in site.Unconstructed)
		{
			bool isThis = VirtualMethods.IsThis(site.Caller, instance);
			IReadOnlyList<ManagedMethod> own = isThis ? folded.GetConstructors(site.Caller.Owner) : [];
			for (ManagedType? type = isThis ? model.GetBaseType(site.Caller.Owner) : StaticTypes.Find(model, instance); type is not null; type = model.GetBaseType(type))
			{
				List<(ManagedMethod Method, ImmutableArray<Term>? Arguments)> possible = [];
				foreach (ManagedMethod constructor in own.Concat(folded.GetConstructors(type)))
				{
					if (GetPlacement(constructor) is not { } placement || !TryRead(site, placement, out ImmutableArray<Term>? read))
					{
						possible.Add((constructor, null));
					}
					else if (read is { } arguments && arguments[0] == instance && ArgumentFit.IsPossible(model, constructor, arguments))
					{
						possible.Add((constructor, arguments));
					}
				}
				if (possible is [(ManagedMethod only, { } onlyArguments)])
				{
					return new CalleeResolution(only, onlyArguments, isThis ? CalleeEvidence.BaseConstructor : CalleeEvidence.NewObject);
				}
				if (possible.Count > 0)
				{
					break;
				}
			}
		}
		return null;
	}

	private CalleeResolution ResolveByArguments(CallSite site, FoldedMethods folded)
	{
		List<(ManagedMethod Method, ImmutableArray<Term>? Arguments)> possible = [.. folded.Unplaced.Select(m => (m, (ImmutableArray<Term>?)null))];
		HashSet<ManagedMethod> found = [];
		foreach (FoldedMethodGroup group in folded.Groups)
		{
			if (!TryRead(site, group.Placement, out ImmutableArray<Term>? read))
			{
				possible.AddRange(group.GetMethods(model, null).Select(m => (m, (ImmutableArray<Term>?)null)));
			}
			else if (read is { } arguments && !arguments.Any(a => a.Contains(TermContents.Undefined)))
			{
				foreach (ManagedMethod owner in group.GetMethods(model, arguments.IsEmpty ? null : StaticTypes.Find(model, arguments[0])))
				{
					if (FindInstance(site, owner, arguments) is not { } method || found.Contains(method))
					{
						continue;
					}
					ImmutableArray<Term>? own = arguments;
					if (method != owner && (GetPlacement(method) is not { } placement || !TryRead(site, placement, out own)))
					{
						// Nothing says that it is another one.
						found.Add(method);
						possible.Add((method, null));
					}
					else if (own is { } values && ArgumentFit.IsPossible(model, method, values))
					{
						found.Add(method);
						possible.Add((method, values));
					}
				}
			}
		}
		if (possible.Count == 0)
		{
			throw new StubException(StubReason.NoMatchingCallee);
		}
		if (possible is [(ManagedMethod only, { } onlyArguments)])
		{
			return Accept(only, onlyArguments, CalleeEvidence.ArgumentTypes);
		}
		if (possible.FirstOrDefault(p => p.Arguments is { } passed && CalleeHabits.IsSameCallOnBase(model, site.Caller, p.Method, passed)) is { Method: { } inherited, Arguments: { } inheritedArguments })
		{
			return new CalleeResolution(inherited, inheritedArguments, CalleeEvidence.BaseMethod);
		}
		if (possible.FirstOrDefault(p => p.Arguments is { } passed && CalleeHabits.IsInlinedCallOnBase(model, site.Caller, p.Method, passed)) is { Method: { } further, Arguments: { } furtherArguments })
		{
			// The source cannot name it either, but it can name the override that the native compiler has put into the caller.
			return new CalleeResolution(further, furtherArguments, CalleeEvidence.BaseMethod);
		}
		List<(ManagedMethod Method, ImmutableArray<Term>? Arguments)> named = [.. possible.Where(p => IsAccessible(site.Caller, p.Method, p.Arguments))];
		if (constants is not null && named.Exists(p => constants.IsConstant(p.Method)))
		{
			// A method of a library can return something else in the editor than in a player, for example Application.isEditor.
			named.RemoveAll(p => InliningOrder.IsInLibrary(p.Method.Owner));
		}
		if (named is [(ManagedMethod accessible, { } accessibleArguments)])
		{
			return Accept(accessible, accessibleArguments, CalleeEvidence.Accessibility);
		}
		Keep(named, p => HasNoMethodInfo(site, p.Method));
		Keep(named, p => p.Arguments is not { } passed || CalleeHabits.FitsPlaces(site, p.Method, passed, PlaceFit.Possible));
		Keep(named, p => p.Arguments is not { } passed || CalleeHabits.FitsPlaces(site, p.Method, passed, PlaceFit.SameType));
		Keep(named, p => CanBeCalledDirectly(site, p.Method, p.Arguments));
		Keep(named, p => IsInitialized(site, p.Method));
		Keep(named, p => site.LastInitialized is { } type && p.Method.Owner == type);
		Keep(named, p => site.Use is { } use && use.Fits(p.Method.ReturnType));
		Keep(named, p => !CalleeHabits.IsObsolete(p.Method));
		Keep(named, p => p.Arguments is not { } passed || CalleeHabits.HasOwnTypes(model, p.Method, passed));
		Keep(named, p => named.All(o => o == p || CalleeHabits.IsOperatorFor(p.Method, o.Method)));
		if (named is [(ManagedMethod usual, { } usualArguments)])
		{
			return Accept(usual, usualArguments, CalleeEvidence.Habit);
		}
		return Choose(site, named) ?? throw new StubException(StubReason.AmbiguousCallee, named.Count == 0 ? $"none of {possible.Count} methods can be named" : $"{named.Count} methods");

		static void Keep(List<(ManagedMethod, ImmutableArray<Term>?)> methods, Func<(ManagedMethod Method, ImmutableArray<Term>? Arguments), bool> condition)
		{
			// A rule that fits none of them says nothing.
			if (methods.Exists(m => condition(m)))
			{
				List<(ManagedMethod, ImmutableArray<Term>?)> rest = [.. methods.Where(condition)];
				methods.Clear();
				methods.AddRange(rest);
			}
		}
	}

	/// <summary>
	/// Takes one of several methods that the caller could name. All of them have the same code, so they do the same.
	/// </summary>
	/// <remarks>
	/// Methods whose arguments cannot be read are no problem here: they would only be other names for the same call. But the one that is
	/// taken has to mean the same in the source, so it is none that the source would call through the table, and none that
	/// initializes a class for which there is nothing in the machine code.
	/// </remarks>
	/// <returns>The method that comes first in a fixed order, or null if the source can express none of the calls.</returns>
	private CalleeResolution? Choose(CallSite site, List<(ManagedMethod Method, ImmutableArray<Term>? Arguments)> methods)
	{
		(ManagedMethod Method, ImmutableArray<Term> Arguments, CalleeRank Rank)? best = null;
		foreach ((ManagedMethod method, ImmutableArray<Term>? arguments) in methods)
		{
			if (arguments is not { } passed || !CanBeCalledDirectly(site, method, passed) || !IsInitialized(site, method) || IsSharedInstance(method, passed))
			{
				continue;
			}
			CalleeRank rank = CalleeRank.Create(model, site.Caller, method, passed);
			// Of two methods with the same rank, the first one in the metadata stays.
			if (best is null || rank.CompareTo(best.Value.Rank) < 0)
			{
				best = (method, passed, rank);
			}
		}
		return best is { } found ? new CalleeResolution(found.Method, found.Arguments, CalleeEvidence.SameCode) : null;
	}

	/// <summary>
	/// Whether the caller passes null as the <c>MethodInfo</c>, which it does for every method that is not generic. A method with more or
	/// fewer arguments expects it somewhere else.
	/// </summary>
	private bool HasNoMethodInfo(CallSite site, ManagedMethod method)
	{
		return GetPlacement(method) is { } placement && site.Arguments.ReadMethodInfo(placement).IsZero;
	}

	/// <summary>
	/// Whether the class that a call of a method initializes has been initialized before, so that the machine code needs nothing for it.
	/// </summary>
	private static bool IsInitialized(CallSite site, ManagedMethod method)
	{
		return Proof.EmissionRules.GetInitializedClass(site.Caller, method) is not { } type || site.Initialized.Contains(type);
	}

	/// <summary>
	/// Whether a compiler ever calls a method directly in such a place.
	/// </summary>
	/// <remarks>
	/// A constructor only runs on an object that has not been constructed yet. A method that can be overridden is only called directly by
	/// <c>base</c>. Compilers also name the method that introduced an entry of the virtual table and not one that overrides it, so an
	/// override of a class is called directly by <c>base</c>, too. For a structure, the caller knows which override it is.
	/// </remarks>
	private bool CanBeCalledDirectly(CallSite site, ManagedMethod method, ImmutableArray<Term>? arguments)
	{
		if (method.IsStatic || method.Owner.Kind is not ManagedTypeKind.Reference || arguments is not { } passed)
		{
			return true;
		}
		if (method.IsInstanceConstructor)
		{
			return site.Unconstructed.Contains(passed[0]);
		}
		return !method.Definition.IsVirtual || (method.Definition.IsNewSlot && !VirtualMethods.IsOverridable(method))
			|| (VirtualMethods.IsThis(site.Caller, passed[0]) && VirtualMethods.IsBaseCall(model, site.Caller, method));
	}

	/// <summary>
	/// The instance of a method for the type that the object really has. Null if the object has no such method, or if the code of its
	/// method is somewhere else.
	/// </summary>
	private ManagedMethod? FindInstance(CallSite site, ManagedMethod owner, ImmutableArray<Term> arguments)
	{
		if (!owner.HasThis || owner.Owner is not { Kind: ManagedTypeKind.Reference, GenericArguments.IsEmpty: false } || StaticTypes.Find(model, arguments[0]) is not { } type)
		{
			return owner;
		}
		for (ManagedType? current = type; current is not null; current = model.GetBaseType(current))
		{
			if (current.Definition == owner.Owner.Definition)
			{
				ManagedMethod instance = current == owner.Owner ? owner : model.GetManagedMethod(current, owner.Definition, owner.GenericArguments);
				return instance == owner || methods.GetAddress(instance) == site.Target ? instance : null;
			}
		}
		return null;
	}

	/// <summary>
	/// Accepts a method that nothing names directly, unless it could just as well be another instance with the same code.
	/// </summary>
	private CalleeResolution Accept(ManagedMethod method, ImmutableArray<Term> arguments, CalleeEvidence evidence)
	{
		return IsSharedInstance(method, arguments)
			? throw new StubException(StubReason.AmbiguousCallee, "shared generic code")
			: new CalleeResolution(method, arguments, evidence);
	}

	/// <summary>
	/// Whether a method could just as well be another instance with the same code, which can do something else.
	/// </summary>
	private bool IsSharedInstance(ManagedMethod method, ImmutableArray<Term> arguments)
	{
		// FindInstance has already found the arguments of the type if the type of the object is known.
		bool isTypeKnown = method.HasThis && StaticTypes.Find(model, arguments[0]) is not null;
		return method.GenericArguments.Any(IsShared) || (!isTypeKnown && method.Owner.GenericArguments.Any(IsShared));
	}

	/// <summary>
	/// Whether instances for a type share their code with instances for other types.
	/// </summary>
	private static bool IsShared(ManagedType argument)
	{
		return argument.Kind is ManagedTypeKind.Reference || argument.IsEnum || argument.GenericArguments.Any(IsShared);
	}

	private static ImmutableArray<Term> Read(CallSite site, ManagedMethod method, MethodPlacement placement)
	{
		return site.Arguments.Read(placement) is { } arguments && !arguments.Any(a => a.Contains(TermContents.Undefined))
			? arguments
			: throw new StubException(StubReason.NoMatchingCallee, method.ToString());
	}

	/// <summary>
	/// Reads the arguments as one of several candidates would see them.
	/// </summary>
	/// <param name="site">The call.</param>
	/// <param name="placement">Where the candidate expects its arguments.</param>
	/// <param name="arguments">The arguments, or null if the caller certainly passes something else.</param>
	/// <returns>Whether that is known. Otherwise the candidate stays possible, for example because of a structure with an unknown layout.</returns>
	private static bool TryRead(CallSite site, MethodPlacement placement, out ImmutableArray<Term>? arguments)
	{
		try
		{
			arguments = site.Arguments.Read(placement);
			return true;
		}
		catch (StubException)
		{
			arguments = null;
			return false;
		}
	}

	private bool IsAccessible(ManagedMethod caller, ManagedMethod method, ImmutableArray<Term>? arguments)
	{
		ManagedType? receiver = method.IsStatic ? null : arguments is { } known ? StaticTypes.Find(model, known[0]) ?? method.Owner : method.Owner;
		return access.CanAccess(caller, method, receiver) && !access.IsCompilerGenerated(caller, method);
	}

	/// <summary>
	/// Where a method takes its arguments, or null if that is not known.
	/// </summary>
	private MethodPlacement? GetPlacement(ManagedMethod method)
	{
		return placements.TryGet(method, out MethodPlacement? placement) ? placement : placements.Add(method, FindPlacement(method));
	}

	private MethodPlacement? FindPlacement(ManagedMethod method)
	{
		if (HasGenericParameters(method))
		{
			return null;
		}
		try
		{
			return convention.GetPlacement(method);
		}
		catch (StubException)
		{
			// This is about one of the candidates and not about the caller. The candidate stays possible.
			return null;
		}
	}

	private static bool HasGenericParameters(ManagedMethod method)
	{
		return method.Owner.HasGenericParameters
			|| method.GenericArguments.Any(a => a.HasGenericParameters)
			|| method.GenericArguments.Length != method.Definition.GenericParameters.Count;
	}
}
