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
	private readonly InliningOrder order;
	private readonly ConcurrentDictionary<ManagedType, ImmutableArray<CalleeMeaning>> meanings = new();
	private readonly ConcurrentDictionary<ManagedType, ImmutableArray<CalleeMeaning>> iterators = new();

	public CalleeCandidates(ManagedModel model, IAccessRules access, ICalleeSummaries summaries)
	{
		this.model = model;
		this.access = access;
		this.summaries = summaries;
		order = new InliningOrder(access, summaries);
	}

	/// <summary>
	/// The methods of a type that a caller can name and that use a member, in the order of the metadata.
	/// </summary>
	/// <param name="caller">The method in which the code was found.</param>
	/// <param name="type">The type that declares the member.</param>
	/// <param name="member">The field, method or class, or null for all methods.</param>
	/// <param name="isConstructor">Whether to look for constructors and not for other methods.</param>
	public IEnumerable<CalleeMeaning> Find(ManagedMethod caller, ManagedType type, object? member, bool isConstructor)
	{
		return meanings.GetOrAdd(type, FindMeanings).Where(m => m.Method.Method.IsInstanceConstructor == isConstructor
			&& (member is null || m.Members.Contains(member))
			&& CanCall(caller, m.Method.Method)
			&& order.IsAllowed(caller, m));
	}

	/// <summary>
	/// The iterators that a caller can name and that create an object of a class for their states.
	/// </summary>
	/// <param name="caller">The method in which the object is created.</param>
	/// <param name="states">The class.</param>
	public IEnumerable<CalleeMeaning> FindIterators(ManagedMethod caller, ManagedType states)
	{
		return iterators.GetOrAdd(states, FindIteratorMeanings).Where(m => CanCall(caller, m.Method.Method) && order.IsAllowed(caller, m));
	}

	/// <summary>
	/// Whether the source of a method could contain a call of another one. The type of the object is not known yet, but a protected method
	/// can only be called on an object of the type of the caller.
	/// </summary>
	private bool CanCall(ManagedMethod caller, ManagedMethod callee)
	{
		ManagedType? receiver = callee.IsStatic ? null : model.IsAssignable(caller.Owner, callee.Owner) ? caller.Owner : callee.Owner;
		return callee != caller
			&& access.CanAccess(caller, callee, receiver)
			&& !access.IsCompilerGenerated(caller, callee);
	}

	private ImmutableArray<CalleeMeaning> FindMeanings(ManagedType type)
	{
		return type.Definition is { } definition ? FindMeanings(type, definition.Methods.Where(IsCandidate)) : [];
	}

	private ImmutableArray<CalleeMeaning> FindIteratorMeanings(ManagedType states)
	{
		// The class has the generic parameters of the type around it, too. Those of a generic method are not known here.
		return states.Definition is { DeclaringType: { } home } definition && home.GenericParameters.Count == states.GenericArguments.Length
			? FindMeanings(model.GetInstance(home, states.GenericArguments), SourceNames.FindIterators(definition).Where(IsCandidate))
			: [];
	}

	private static bool IsCandidate(MethodDefinition method)
	{
		return !method.IsAbstract && method.GenericParameters.Count == 0 && (method.IsConstructor ? !method.IsStatic : SourceNames.CanName(method));
	}

	private ImmutableArray<CalleeMeaning> FindMeanings(ManagedType type, IEnumerable<MethodDefinition> methods)
	{
		ImmutableArray<CalleeMeaning>.Builder result = ImmutableArray.CreateBuilder<CalleeMeaning>();
		foreach (MethodDefinition method in methods)
		{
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
