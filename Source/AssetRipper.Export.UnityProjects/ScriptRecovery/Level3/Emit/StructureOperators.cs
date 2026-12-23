using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using InitializationRules = AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof.EmissionRules;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds the operators that compute a structure whose parts the machine code computes one by one.
/// </summary>
/// <remarks>
/// <para>
/// The native compiler puts <c>position + velocity * time</c> into the caller, and three sums of products are left. A constructor call with
/// these sums would do the same, but nobody writes that.
/// </para>
/// <para>
/// An operator is only taken if at least one side is a structure that is there already, and the other side is one, too, or a constant.
/// Whether it really gives the structure is computed with the code of the operator.
/// </para>
/// </remarks>
internal sealed class StructureOperators
{
	private const int MaximumParts = 4;
	private readonly ManagedModel model;
	private readonly IAccessRules access;
	private readonly ICalleeSummaries summaries;
	private readonly InliningOrder order;
	private readonly ConcurrentDictionary<ManagedType, ImmutableArray<CalleeMeaning>> operators = new();

	public StructureOperators(ManagedModel model, IAccessRules access, ICalleeSummaries summaries)
	{
		this.model = model;
		this.access = access;
		this.summaries = summaries;
		order = new InliningOrder(access, summaries);
	}

	/// <summary>
	/// Finds operators and their operands.
	/// </summary>
	/// <param name="caller">The method that needs the structure.</param>
	/// <param name="terms">Its factory.</param>
	/// <param name="structure">The structure.</param>
	/// <param name="type">Its type.</param>
	/// <param name="isNatural">Whether the source has an expression for a structure that does not put it together from its parts.</param>
	public IEnumerable<(ManagedMethod Operator, ImmutableArray<Term> Arguments)> Find(ManagedMethod caller, TermFactory terms, Term structure, ManagedType type, Predicate<Term> isNatural)
	{
		if (structure is not { Kind: TermKind.Aggregate, Arguments: { Length: > 1 and <= MaximumParts } parts } || GetOperation(parts) is not { } operation)
		{
			yield break;
		}
		foreach (CalleeMeaning callee in operators.GetOrAdd(type, FindOperators))
		{
			ManagedMethod method = callee.Method.Method;
			if (!order.IsAllowed(caller, callee) || !access.CanAccess(caller, method, null) || InitializationRules.GetInitializedClass(caller, method) is not null)
			{
				continue;
			}
			foreach (ImmutableArray<Term> arguments in GetArguments(terms, parts, type, operation, method.ArgumentTypes, isNatural))
			{
				if (DoesGive(terms, callee, arguments, structure))
				{
					yield return (method, arguments);
				}
			}
		}
	}

	/// <summary>
	/// What is done to all parts, or null if it is not the same.
	/// </summary>
	private static TermKind? GetOperation(ImmutableArray<Term> parts)
	{
		TermKind kind = parts[0].Kind;
		bool isOperation = kind is TermKind.FloatAdd or TermKind.FloatSubtract or TermKind.FloatMultiply or TermKind.FloatDivide or TermKind.Xor;
		return isOperation && parts.All(p => p.Kind == kind) ? kind : null;
	}

	private static IEnumerable<ImmutableArray<Term>> GetArguments(TermFactory terms, ImmutableArray<Term> parts, ManagedType type, TermKind operation, ImmutableArray<ManagedType> parameters, Predicate<Term> isNatural)
	{
		if (parameters is [ManagedType only])
		{
			if (only == type && operation is TermKind.Xor && parts.All(p => p.Arguments.Length == 1))
			{
				Term operand = terms.Aggregate(type, [.. parts.Select(p => p.Arguments[0])]);
				if (isNatural(operand))
				{
					yield return [operand];
				}
			}
			yield break;
		}
		if (parameters is not [ManagedType left, ManagedType right] || operation is TermKind.Xor || parts.Any(p => p.Arguments.Length != 2))
		{
			yield break;
		}
		if (left == type && right == type)
		{
			// The operands of a sum have no order, so each part can have them the other way round. Most people write the value first and then what
			// is added to it.
			int count = operation is TermKind.FloatAdd or TermKind.FloatMultiply ? 1 << parts.Length : 1;
			List<ImmutableArray<Term>> found = [];
			for (int exchanged = 0; exchanged < count; exchanged++)
			{
				Term first = terms.Aggregate(type, [.. parts.Select((p, i) => p.Arguments[(exchanged >> i) & 1])]);
				Term second = terms.Aggregate(type, [.. parts.Select((p, i) => p.Arguments[1 - ((exchanged >> i) & 1)])]);
				if (isNatural(first) ? isNatural(second) || IsConstant(second) : IsConstant(first) && isNatural(second))
				{
					found.Add([first, second]);
				}
			}
			foreach (ImmutableArray<Term> pair in found.OrderBy(p => IsConstant(p[0]) || IsCalculation(p[0])))
			{
				yield return pair;
			}
			yield break;
		}
		if (left != type && right != type)
		{
			yield break;
		}
		for (int i = operation is TermKind.FloatMultiply ? 0 : 1; i < 2; i++)
		{
			Term number = parts[0].Arguments[i];
			if (parts.All(p => p.Arguments[1] == number || (operation is TermKind.FloatMultiply && p.Arguments[0] == number)))
			{
				Term operand = terms.Aggregate(type, [.. parts.Select(p => p.Arguments[1] == number ? p.Arguments[0] : p.Arguments[1])]);
				if (isNatural(operand))
				{
					yield return left == type ? [operand, number] : [number, operand];
				}
			}
		}
	}

	private static bool IsCalculation(Term structure)
	{
		return structure.Kind is TermKind.Aggregate && GetOperation(structure.Arguments) is not null;
	}

	private static bool IsConstant(Term structure)
	{
		return structure.Kind is TermKind.Aggregate && structure.Arguments.All(a => a.IsConstant);
	}

	/// <summary>
	/// Whether the code of an operator computes a structure from some operands.
	/// </summary>
	private static bool DoesGive(TermFactory terms, CalleeMeaning callee, ImmutableArray<Term> arguments, Term structure)
	{
		TermTransfer transfer = new(terms);
		for (int i = 0; i < arguments.Length; i++)
		{
			transfer.Set(callee.Arguments[i], arguments[i]);
		}
		try
		{
			return transfer.Get(callee.Method.Blocks[0].Exit.Value!) == structure;
		}
		catch (StubException exception) when (!StubReasons.IsLimit(exception.Reason))
		{
			return false;
		}
	}

	/// <summary>
	/// The operators of a type that only compute something. Those with the number behind the structure come first, because that is how most
	/// people write it.
	/// </summary>
	private ImmutableArray<CalleeMeaning> FindOperators(ManagedType type)
	{
		List<CalleeMeaning> result = [];
		foreach (MethodDefinition definition in type.Definition?.Methods ?? [])
		{
			if (!definition.IsStatic || !definition.IsSpecialName || definition.Name?.Value is not ("op_Addition" or "op_Subtraction" or "op_Multiply" or "op_Division" or "op_UnaryNegation"))
			{
				continue;
			}
			try
			{
				ManagedMethod method = model.GetManagedMethod(type, definition, []);
				if (method.ReturnType == type && summaries.FindMeaning(method) is { Variables.IsEmpty: true, Method.Blocks: [{ Effects.IsEmpty: true, Exit: { Kind: BlockExitKind.Return, Value: not null } }] } meaning)
				{
					result.Add(meaning);
				}
			}
			catch (StubException)
			{
				// The signature has something that the model does not know, which is no problem of the caller.
			}
		}
		return [.. result.OrderByDescending(m => m.Method.Method.ArgumentTypes[0] == type)];
	}
}
