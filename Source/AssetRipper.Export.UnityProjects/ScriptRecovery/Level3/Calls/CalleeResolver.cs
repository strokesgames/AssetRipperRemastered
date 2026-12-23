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
	private readonly ManagedModel model;
	private readonly IGameMethods methods;
	private readonly ICallingConvention convention;
	private readonly IAccessRules access;
	private readonly ConcurrentDictionary<ManagedMethod, MethodPlacement?> placements = new();
	private readonly ConcurrentDictionary<ulong, FoldedMethods> foldedMethods = new();

	public CalleeResolver(ManagedModel model, IGameMethods methods, ICallingConvention convention, IAccessRules access)
	{
		this.model = model;
		this.methods = methods;
		this.convention = convention;
		this.access = access;
	}

	/// <inheritdoc/>
	public CalleeResolution Resolve(CallSite site)
	{
		ImmutableArray<ManagedMethod> owners = methods.GetOwners(site.Target);
		CalleeResolution resolution = owners switch
		{
			[] => throw new StubException(StubReason.NoMatchingCallee),
			[ManagedMethod owner] => ResolveSoleOwner(site, owner),
			_ => ResolveOneOf(site, foldedMethods.GetOrAdd(site.Target, _ => new FoldedMethods(owners, GetPlacement))),
		};
		ManagedMethod method = resolution.Method;
		if (VirtualMethods.IsOverridable(method)
			&& !(VirtualMethods.IsThis(site.Caller, resolution.Arguments[0]) && VirtualMethods.IsBaseCall(model, site.Caller, method)))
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
		if (site.Arguments.ReadMethodInfo(placement) is { Kind: TermKind.MethodHandle } handle && handle.Tag == owner)
		{
			return new CalleeResolution(owner, arguments, CalleeEvidence.SoleOwner);
		}
		return FindInstance(site, owner, arguments) is { } instance
			? Accept(instance, instance == owner ? arguments : Read(site, instance, GetPlacement(instance) ?? placement), CalleeEvidence.SoleOwner)
			: throw new StubException(StubReason.NoMatchingCallee, owner.ToString());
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

	private static CalleeResolution? ResolveByMethodInfo(CallSite site, FoldedMethods folded)
	{
		foreach (FoldedMethodGroup group in folded.Groups)
		{
			if (site.Arguments.ReadMethodInfo(group.Placement) is { Kind: TermKind.MethodHandle, Tag: ManagedMethod method } && group.Contains(method))
			{
				return new CalleeResolution(method, Read(site, method, group.Placement), CalleeEvidence.MethodInfo);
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
		(ManagedMethod Method, ImmutableArray<Term>? Arguments)[] accessible = [.. possible.Where(p => IsAccessible(site.Caller, p.Method, p.Arguments))];
		return accessible is [(ManagedMethod named, { } namedArguments)]
			? Accept(named, namedArguments, CalleeEvidence.Accessibility)
			: throw new StubException(StubReason.AmbiguousCallee, $"{possible.Count} methods");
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
		// FindInstance has already found the arguments of the type if the type of the object is known.
		bool isTypeKnown = method.HasThis && StaticTypes.Find(model, arguments[0]) is not null;
		return method.GenericArguments.Any(IsShared) || (!isTypeKnown && method.Owner.GenericArguments.Any(IsShared))
			? throw new StubException(StubReason.AmbiguousCallee, "shared generic code")
			: new CalleeResolution(method, arguments, evidence);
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
		return placements.GetOrAdd(method, FindPlacement);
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
