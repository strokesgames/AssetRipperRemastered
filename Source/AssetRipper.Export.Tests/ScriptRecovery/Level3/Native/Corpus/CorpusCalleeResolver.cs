using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Corpus;

/// <summary>
/// Resolves calls to a single method at an address, by the <c>MethodInfo</c> that the caller passes, or to the base constructor.
/// </summary>
internal sealed class CorpusCalleeResolver : ICalleeResolver
{
	private readonly ManagedModel model;
	private readonly IGameMethods methods;
	private readonly ICallingConvention convention;

	public CorpusCalleeResolver(ManagedModel model, IGameMethods methods, ICallingConvention convention)
	{
		this.model = model;
		this.methods = methods;
		this.convention = convention;
	}

	public CalleeResolution Resolve(CallSite site)
	{
		ImmutableArray<ManagedMethod> owners = methods.GetOwners(site.Target);
		if (site.Caller.IsInstanceConstructor && owners.Where(o => o.IsInstanceConstructor && o.Owner == model.GetBaseType(site.Caller.Owner)).ToArray() is [ManagedMethod chained]
			&& site.Arguments.Read(convention.GetPlacement(chained)) is { } chainedArguments && chainedArguments[0].Kind is TermKind.Argument)
		{
			return new CalleeResolution(chained, chainedArguments, CalleeEvidence.BaseConstructor);
		}
		foreach (ManagedMethod owner in owners.Where(o => !o.Owner.HasGenericParameters && !o.ReturnType.HasGenericParameters && !o.ArgumentTypes.Any(a => a.HasGenericParameters)))
		{
			MethodPlacement placement = convention.GetPlacement(owner);
			if (site.Arguments.ReadMethodInfo(placement) is { Kind: TermKind.MethodHandle, Tag: ManagedMethod named } && named.Definition == owner.Definition)
			{
				return Create(site, named, CalleeEvidence.MethodInfo);
			}
		}
		if (owners.Length > 1)
		{
			throw new StubException(StubReason.AmbiguousCallee);
		}
		return owners[0].IsGeneric ? throw new StubException(StubReason.GenericCode) : Create(site, owners[0], CalleeEvidence.SoleOwner);
	}

	private CalleeResolution Create(CallSite site, ManagedMethod method, CalleeEvidence evidence)
	{
		ImmutableArray<Term> arguments = site.Arguments.Read(convention.GetPlacement(method)) ?? throw new StubException(StubReason.NoMatchingCallee);
		return new CalleeResolution(method, arguments, evidence);
	}
}
