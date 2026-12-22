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
			_ => ResolveByMethodInfo(site, owners) ?? ResolveByArguments(site, owners),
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
			? Accept(instance, arguments, CalleeEvidence.SoleOwner)
			: throw new StubException(StubReason.NoMatchingCallee, owner.ToString());
	}

	private CalleeResolution? ResolveByMethodInfo(CallSite site, ImmutableArray<ManagedMethod> owners)
	{
		foreach (ManagedMethod owner in owners)
		{
			if (GetPlacement(owner) is { } placement
				&& site.Arguments.ReadMethodInfo(placement) is { Kind: TermKind.MethodHandle } handle
				&& handle.Tag == owner)
			{
				return new CalleeResolution(owner, Read(site, owner, placement), CalleeEvidence.MethodInfo);
			}
		}
		return null;
	}

	private CalleeResolution ResolveByArguments(CallSite site, ImmutableArray<ManagedMethod> owners)
	{
		List<(ManagedMethod Method, ImmutableArray<Term>? Arguments)> possible = [];
		HashSet<ManagedMethod> found = [];
		foreach (ManagedMethod owner in owners)
		{
			if (GetPlacement(owner) is not { } placement || !TryRead(site, placement, out ImmutableArray<Term>? read))
			{
				possible.Add((owner, null));
			}
			else if (read is { } arguments
				&& FindInstance(site, owner, arguments) is { } method
				&& ArgumentFit.IsPossible(model, method, arguments)
				&& found.Add(method))
			{
				possible.Add((method, arguments));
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
		if (possible.Where(p => IsChainedConstructor(site.Caller, p.Method)).ToArray() is [(ManagedMethod constructor, { } constructorArguments)]
			&& VirtualMethods.IsThis(site.Caller, constructorArguments[0]))
		{
			return new CalleeResolution(constructor, constructorArguments, CalleeEvidence.BaseConstructor);
		}
		bool isOnlyOneAccessible = possible.Count(p => IsAccessible(site.Caller, p.Method, p.Arguments)) == 1;
		throw new StubException(isOnlyOneAccessible ? StubReason.CalleeKnownOnlyByAccessibility : StubReason.AmbiguousCallee, $"{possible.Count} methods");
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

	/// <summary>
	/// Whether a constructor of the caller's type has to call a method before anything else, instead of others like it.
	/// </summary>
	private bool IsChainedConstructor(ManagedMethod caller, ManagedMethod method)
	{
		return caller.IsInstanceConstructor && method.IsInstanceConstructor && (method.Owner == caller.Owner || method.Owner == model.GetBaseType(caller.Owner));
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
