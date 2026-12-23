using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Decides which method can be called in place of code that is the same as its own.
/// </summary>
/// <remarks>
/// <para>
/// Two methods can have the same code. If each of them became a call of the other one, both would do the right thing as long as the other
/// one is the original, and together they would never end. So every such call has to lead to a method that comes earlier in an order.
/// </para>
/// <para>
/// Methods that can name everything they use come first, because their source needs no such call. Among the others a smaller method comes
/// before a larger one, as it is when a compiler puts one into the other. A constructor of a structure only fills the structure, so it
/// cannot lead back to its caller unless that is a constructor of the same type.
/// </para>
/// </remarks>
internal sealed class InliningOrder
{
	private readonly IAccessRules access;
	private readonly ICalleeSummaries summaries;
	private readonly ConcurrentDictionary<ManagedMethod, (bool IsDirect, int Size)> ranks = new();
	private readonly ConcurrentDictionary<MethodDefinition, bool> accessors = new();
	private readonly ConcurrentDictionary<MethodDefinition, bool> forbidden = new();

	public InliningOrder(IAccessRules access, ICalleeSummaries summaries)
	{
		this.access = access;
		this.summaries = summaries;
	}

	/// <summary>
	/// Whether the body of a method may call another one that the machine code does not call.
	/// </summary>
	/// <param name="caller">The method.</param>
	/// <param name="callee">What the other one does.</param>
	public bool IsAllowed(ManagedMethod caller, CalleeMeaning callee)
	{
		ManagedMethod target = callee.Method.Method;
		if (target == caller || (forbidden.GetOrAdd(target.Definition, _ => CalleeHabits.IsForbidden(target)) && !CalleeHabits.IsInObsoleteCode(caller)))
		{
			return false;
		}
		if (IsInLibrary(target.Owner) && !IsInLibrary(caller.Owner))
		{
			// The class library and the engine are never written again, so nothing in them becomes a call of a script.
			return true;
		}
		if (accessors.GetOrAdd(target.Definition, AutoProperties.IsAccessor))
		{
			// It only uses its own field, whatever else has the same code.
			return true;
		}
		if (target.IsInstanceConstructor && target.Owner.Kind is ManagedTypeKind.Struct)
		{
			return !(caller.IsInstanceConstructor && caller.Owner == target.Owner);
		}
		if (summaries.FindMeaning(caller) is not { } own)
		{
			// Nobody knows what the caller does, so no other method can become a call of it.
			return true;
		}
		(bool isDirect, int size) = ranks.GetOrAdd(target, _ => GetRank(callee));
		(bool isCallerDirect, int callerSize) = ranks.GetOrAdd(caller, _ => GetRank(own));
		if (isDirect != isCallerDirect)
		{
			return isDirect;
		}
		// A constructor that only calls the one of its base type has the same code. The types themselves have an order then.
		bool isBaseCall = target.IsInstanceConstructor && caller.IsInstanceConstructor && target.Owner != caller.Owner;
		return size < callerSize || (size == callerSize && isBaseCall);
	}

	/// <summary>
	/// Whether a type belongs to the class library, the engine or a package, and not to the scripts of the game.
	/// </summary>
	public static bool IsInLibrary(ManagedType type)
	{
		return type.Definition?.DeclaringModule?.Assembly?.Name is { } assembly && !Level3OutputFormat.IsGameAssembly(assembly);
	}

	private (bool IsDirect, int Size) GetRank(CalleeMeaning meaning)
	{
		ManagedMethod method = meaning.Method.Method;
		HashSet<Term> visited = [];
		int size = 0;
		foreach (LiftedBlock block in meaning.Method.Blocks)
		{
			size += block.Effects.Length + 1;
			foreach (Term value in block.Effects.SelectMany(e => e.Arguments).Concat(block.Exit.Edges.SelectMany(e => e.Arguments)))
			{
				Visit(value);
			}
			if (block.Exit.Value is not null)
			{
				Visit(block.Exit.Value);
			}
		}
		return (meaning.Members.All(m => CanName(method, m)) && meaning.Method.Blocks.All(HasSources), size + visited.Count);

		void Visit(Term term)
		{
			if (visited.Add(term))
			{
				foreach (Term argument in term.Arguments)
				{
					Visit(argument);
				}
			}
		}
	}

	/// <summary>
	/// Whether a method can use a member without the help of another method.
	/// </summary>
	private bool CanName(ManagedMethod method, object member)
	{
		return member switch
		{
			ManagedField field => access.CanAccess(method, field, field.IsStatic ? null : field.Owner) && !access.IsCompilerGenerated(method, field),
			ManagedMethod callee => access.CanAccess(method, callee, callee.IsStatic ? null : callee.Owner) && !access.IsCompilerGenerated(method, callee),
			_ => true,
		};
	}

	/// <summary>
	/// Whether the source of a block has something for each of its class initializations: a call of a static method or a constructor, or the
	/// use of a static field.
	/// </summary>
	private static bool HasSources(LiftedBlock block)
	{
		for (int i = 0; i < block.Effects.Length; i++)
		{
			if (block.Effects[i] is not { Kind: EffectKind.ClassInitialization, Type: { } type })
			{
				continue;
			}
			Effect? next = block.Effects.Skip(i + 1).FirstOrDefault(e => e.Kind is not (EffectKind.NullCheck or EffectKind.ThrowIf or EffectKind.ClassInitialization));
			IEnumerable<Term> values = next is not null ? next.Arguments : block.Exit.Value is not null ? [block.Exit.Value] : [];
			bool isCalled = next is { Kind: EffectKind.Call or EffectKind.Allocate } && (next.Method?.Owner ?? next.Type) == type;
			if (!isCalled && !values.Any(v => UsesStaticField(v, type)))
			{
				return false;
			}
		}
		return true;
	}

	private static bool UsesStaticField(Term value, ManagedType type)
	{
		return TermSearch.Exists(value, t => t is { Kind: TermKind.FieldAddress, Tag: ManagedField { IsStatic: true } field } && field.Owner == type);
	}
}
