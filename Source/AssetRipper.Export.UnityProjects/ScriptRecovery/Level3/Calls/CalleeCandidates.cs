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
	private readonly ConcurrentDictionary<ManagedType, ImmutableArray<ManagedMethod>> methods = new();
	private readonly ConcurrentDictionary<ManagedType, ImmutableArray<ManagedMethod>> iterators = new();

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
		return Find(caller, methods.GetOrAdd(type, FindMethods).Where(m => m.IsInstanceConstructor == isConstructor), member);
	}

	/// <summary>
	/// The iterators that a caller can name and that create an object of a class for their states.
	/// </summary>
	/// <param name="caller">The method in which the object is created.</param>
	/// <param name="states">The class.</param>
	public IEnumerable<CalleeMeaning> FindIterators(ManagedMethod caller, ManagedType states)
	{
		return Find(caller, iterators.GetOrAdd(states, FindIteratorMethods), null);
	}

	private IEnumerable<CalleeMeaning> Find(ManagedMethod caller, IEnumerable<ManagedMethod> callees, object? member)
	{
		foreach (ManagedMethod callee in callees)
		{
			// Nobody has to know what a method does that the caller cannot name. Many methods of the class library and the engine are like that.
			if (TryCanCall(caller, callee) is not false and var canCall
				&& summaries.FindMeaning(callee) is { } meaning
				&& (member is null || meaning.Members.Contains(member))
				&& (canCall is true || CanCall(caller, callee))
				&& order.IsAllowed(caller, meaning))
			{
				yield return meaning;
			}
		}
	}

	/// <summary>
	/// The answer of <see cref="CanCall"/>, or null if something about the types is not known. That only matters if the method uses the
	/// member.
	/// </summary>
	private bool? TryCanCall(ManagedMethod caller, ManagedMethod callee)
	{
		try
		{
			return CanCall(caller, callee);
		}
		catch (StubException)
		{
			return null;
		}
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

	/// <summary>
	/// The methods of a type that the source of another method can call.
	/// </summary>
	private ImmutableArray<ManagedMethod> FindMethods(ManagedType type)
	{
		return type.Definition is { } definition ? FindMethods(type, definition.Methods.Where(IsCandidate)) : [];
	}

	private ImmutableArray<ManagedMethod> FindIteratorMethods(ManagedType states)
	{
		// The class has the generic parameters of the type around it, too. Those of a generic method are not known here.
		return states.Definition is { DeclaringType: { } home } definition && home.GenericParameters.Count == states.GenericArguments.Length
			? FindMethods(model.GetInstance(home, states.GenericArguments), SourceNames.FindIterators(definition).Where(IsCandidate))
			: [];
	}

	private static bool IsCandidate(MethodDefinition method)
	{
		return !method.IsAbstract && method.GenericParameters.Count == 0 && (method.IsConstructor ? !method.IsStatic : SourceNames.CanName(method));
	}

	private ImmutableArray<ManagedMethod> FindMethods(ManagedType type, IEnumerable<MethodDefinition> definitions)
	{
		ImmutableArray<ManagedMethod>.Builder result = ImmutableArray.CreateBuilder<ManagedMethod>();
		foreach (MethodDefinition method in definitions)
		{
			try
			{
				result.Add(model.GetManagedMethod(type, method, []));
			}
			catch (StubException)
			{
				// The signature has something that the model does not know, which is no problem of the caller.
			}
		}
		return result.ToImmutable();
	}
}
