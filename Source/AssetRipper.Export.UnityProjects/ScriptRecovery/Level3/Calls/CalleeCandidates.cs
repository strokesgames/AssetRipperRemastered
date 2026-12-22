using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Finds the methods whose code can be in the place where a caller uses something that it cannot name.
/// </summary>
/// <remarks>
/// A member that only its own type can use is a trace of a method of that type.
/// </remarks>
internal sealed class CalleeCandidates
{
	private readonly ManagedModel model;
	private readonly IAccessRules access;
	private readonly ICalleeSummaries summaries;
	private readonly ConcurrentDictionary<ManagedType, ImmutableArray<CalleeMeaning>> meanings = new();

	public CalleeCandidates(ManagedModel model, IAccessRules access, ICalleeSummaries summaries)
	{
		this.model = model;
		this.access = access;
		this.summaries = summaries;
	}

	/// <summary>
	/// The methods of a type that a caller can name and that use a member, in the order of the metadata.
	/// </summary>
	/// <param name="caller">The method in which the code was found.</param>
	/// <param name="type">The type that declares the member.</param>
	/// <param name="member">The field, method or class, or null for all methods.</param>
	public IEnumerable<CalleeMeaning> Find(ManagedMethod caller, ManagedType type, object? member)
	{
		return meanings.GetOrAdd(type, FindMeanings).Where(m => (member is null || m.Members.Contains(member)) && CanCall(caller, m.Method.Method));
	}

	/// <summary>
	/// Whether the source of a method could contain a call of another one. The type of the object is not known yet.
	/// </summary>
	private bool CanCall(ManagedMethod caller, ManagedMethod callee)
	{
		return callee != caller
			&& access.CanAccess(caller, callee, callee.IsStatic ? null : callee.Owner)
			&& !access.IsCompilerGenerated(caller, callee);
	}

	private ImmutableArray<CalleeMeaning> FindMeanings(ManagedType type)
	{
		if (type.Definition is not { } definition)
		{
			return [];
		}
		ImmutableArray<CalleeMeaning>.Builder result = ImmutableArray.CreateBuilder<CalleeMeaning>();
		foreach (MethodDefinition method in definition.Methods)
		{
			if (method.IsAbstract || method.GenericParameters.Count > 0 || !SourceNames.CanName(method))
			{
				continue;
			}
			try
			{
				if (summaries.FindMeaning(model.GetManagedMethod(type, method, [])) is { } meaning)
				{
					result.Add(meaning);
				}
			}
			catch (StubException)
			{
				// The signature has something that the model does not know, which is no problem of the caller.
			}
		}
		return result.ToImmutable();
	}
}
