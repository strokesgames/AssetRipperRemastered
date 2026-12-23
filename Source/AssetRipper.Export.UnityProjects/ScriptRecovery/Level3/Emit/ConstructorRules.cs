using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Makes sure that a constructor calls exactly one constructor of its base or its own type before its own code.
/// </summary>
/// <remarks>
/// <para>
/// Native compilers remove the call if the other constructor does nothing. IL needs it, so it is added again, but only if the
/// machine code of the base constructor proves that it is empty.
/// </para>
/// <para>
/// The values that the source gives to fields where it declares them are stored before the call, which is only allowed if there is
/// one constructor: see <see cref="ManagedType.HasSingleConstructor"/>. If the other constructor does nothing, its call comes first and the
/// fields get their values in the body.
/// </para>
/// </remarks>
internal sealed class ConstructorRules
{
	private readonly ManagedModel model;
	private readonly IAccessRules access;
	private readonly ICalleeSummaries summaries;

	public ConstructorRules(ManagedModel model, IAccessRules access, ICalleeSummaries summaries)
	{
		this.model = model;
		this.access = access;
		this.summaries = summaries;
	}

	/// <summary>
	/// Checks the statements of a method and adds the call if it is missing.
	/// </summary>
	/// <param name="method">The method, which may be anything.</param>
	/// <param name="statements">The statements of its entry block.</param>
	/// <exception cref="StubException">C# has no such constructor.</exception>
	public ImmutableArray<PlannedStatement> Apply(LiftedMethod lifted, ImmutableArray<PlannedStatement> statements)
	{
		ManagedMethod method = lifted.Method;
		if (!method.IsInstanceConstructor || method.Owner.Kind is not ManagedTypeKind.Reference)
		{
			// The constructor of a structure does not have to call another one.
			return statements;
		}
		if (model.GetBaseType(method.Owner) is not { } baseType)
		{
			return statements;
		}
		int[] calls = [.. Enumerable.Range(0, statements.Length).Where(i => IsChainCall(method, statements[i]))];
		switch (calls)
		{
			case []:
				return statements.Insert(0, new EmptyConstructorStatement(FindEmptyConstructor(lifted, baseType)));
			case [int call]:
				bool hasInitializers = call > 0;
				if (hasInitializers && !CanHaveInitializers(method, statements, call))
				{
					if (statements[call] is EffectStatement { Effects: [{ Arguments: [_], Method: { } constructor }] } && summaries.IsEmpty(constructor))
					{
						// Nobody can tell when a constructor runs that does nothing, so it can also come before the fields get their values.
						return statements.RemoveAt(call).Insert(0, new EmptyConstructorStatement(constructor));
					}
					throw new StubException(StubReason.ConstructorChain, "code before the call of the other constructor");
				}
				if (((EffectStatement)statements[call]).Effects[^1].Arguments.Skip(1).Any(UsesThis))
				{
					throw new StubException(StubReason.ConstructorChain, "this is used before the call of the other constructor");
				}
				return statements;
			default:
				throw new StubException(StubReason.ConstructorChain, "two calls of other constructors");
		}
	}

	/// <summary>
	/// Checks that a block behind a branch calls no constructor for the object that is being constructed.
	/// </summary>
	/// <exception cref="StubException">It does. C# has no such constructor.</exception>
	public void CheckBehindBranch(ManagedMethod method, ImmutableArray<PlannedStatement> statements)
	{
		if (method.IsInstanceConstructor && statements.Any(s => IsChainCall(method, s)))
		{
			throw new StubException(StubReason.ConstructorChain, "another constructor is called behind a branch");
		}
	}

	/// <summary>
	/// Whether a statement is a call of another constructor for the same object. Whether it is one of the right type was already
	/// decided when its instruction was chosen.
	/// </summary>
	private static bool IsChainCall(ManagedMethod method, PlannedStatement statement)
	{
		return statement is EffectStatement { Effects: [.., { Kind: EffectKind.Call, Method.IsInstanceConstructor: true } call] }
			&& VirtualMethods.IsThis(method, call.Arguments[0]);
	}

	private ManagedMethod FindEmptyConstructor(LiftedMethod method, ManagedType baseType)
	{
		MethodDefinition? definition = baseType.Definition?.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic && m.Signature!.ParameterTypes.Count == 0);
		if (definition is null)
		{
			throw new StubException(StubReason.ConstructorChain, $"{baseType} has no constructor without parameters");
		}
		ManagedMethod constructor = model.GetManagedMethod(baseType, definition, []);
		if (!access.CanAccess(method.Method, constructor, method.Method.Owner))
		{
			throw new StubException(StubReason.InaccessibleMember, constructor.ToString());
		}
		return summaries.IsEmpty(constructor) || Proof.ConstructorRules.ShowsThatBaseIsEmpty(model, summaries, method, constructor)
			? constructor
			: throw new StubException(StubReason.ConstructorChain, $"{constructor} is not known to be empty");
	}

	/// <summary>
	/// Whether everything before the call of the base constructor gives values to fields where they are declared.
	/// </summary>
	private bool CanHaveInitializers(ManagedMethod method, ImmutableArray<PlannedStatement> statements, int call)
	{
		return ((EffectStatement)statements[call]).Effects[^1].Method!.Owner != method.Owner
			&& method.Owner.HasSingleConstructor
			&& AreInitializers(method, [.. statements.Take(call)]);
	}

	/// <summary>
	/// Whether statements only give values to fields, or fill new arrays, objects and structures for them.
	/// </summary>
	private bool AreInitializers(ManagedMethod method, ImmutableArray<PlannedStatement> statements)
	{
		NewArrays arrays = new();
		NewObjects objects = new(model);
		for (int i = 0; i < statements.Length; i++)
		{
			if (statements[i] is FillStatement structure)
			{
				// Each field has a value of its own there, so two of them cannot share a local.
				if (UsesArguments(structure.Value) || i + 1 == statements.Length || !IsStoreOf(structure.Value, statements[i + 1]) || Enumerable.Range(i + 2, int.Max(statements.Length - i - 2, 0)).Any(n => IsStoreOf(structure.Value, statements[n]) && statements[n - 1] is not FillStatement) || !arrays.AreUsed || !objects.AreUsed)
				{
					return false;
				}
				continue;
			}
			if (statements[i] is not EffectStatement { Effects: [.., { } last] effects } statement || !effects.All(arrays.TryFollow) || !objects.TryFollow(statement))
			{
				return false;
			}
			bool isPart = (arrays.IsPartOfOne(last) || objects.IsPartOfOne(statement)) && !effects.Any(e => e.Arguments.Any(UsesArguments));
			if (!isPart && !(IsInitializer(method, statement) && arrays.AreUsed && objects.AreUsed))
			{
				return false;
			}
		}
		return arrays.AreUsed && objects.AreUsed;
	}

	/// <summary>
	/// Whether a statement stores a structure that was put together right before, and nothing else.
	/// </summary>
	private static bool IsStoreOf(Term structure, PlannedStatement statement)
	{
		return structure.Kind is TermKind.Aggregate
			&& statement is EffectStatement { Effects: { } effects }
			&& effects.Length == structure.Arguments.Length
			&& effects.All(e => e.Kind is EffectKind.Store)
			&& effects.Select(e => e.Arguments[1]).SequenceEqual(structure.Arguments);
	}

	private static bool IsInitializer(ManagedMethod method, PlannedStatement statement)
	{
		// Where a field is declared, it gets its value as a whole: private Options options = new Options { size = 5 };
		return statement is EffectStatement { Effects: [.., { Kind: EffectKind.Store }] effects, Location: { Kind: TermKind.FieldAddress, Arguments: [Term container] } }
			&& VirtualMethods.IsThis(method, container)
			&& effects.All(e => IsStoreToField(method, e) ? !UsesArguments(e.Arguments[1]) : !e.Arguments.Any(UsesArguments));
	}

	/// <summary>
	/// Whether an effect stores to a field that the type of a constructor declares, or to a part of the structure in one.
	/// </summary>
	private static bool IsStoreToField(ManagedMethod method, Effect effect)
	{
		if (effect.Kind is not EffectKind.Store)
		{
			return false;
		}
		Term address = effect.Arguments[0];
		while (address is { Kind: TermKind.FieldAddress, Tag: ManagedField { Owner.Kind: ManagedTypeKind.Struct }, Arguments: [Term structure] })
		{
			address = structure;
		}
		return address is { Kind: TermKind.FieldAddress, Tag: ManagedField { IsStatic: false } field, Arguments: [Term container] }
			&& field.Owner == method.Owner
			&& VirtualMethods.IsThis(method, container);
	}

	private static bool UsesThis(Term term)
	{
		return Uses(term, a => a.Value == UInt128.Zero);
	}

	private static bool UsesArguments(Term term)
	{
		return Uses(term, a => true);
	}

	private static bool Uses(Term term, Predicate<Term> isWanted)
	{
		return TermLeaves.Exists(term, t => t.Kind is TermKind.Argument && isWanted(t));
	}
}
