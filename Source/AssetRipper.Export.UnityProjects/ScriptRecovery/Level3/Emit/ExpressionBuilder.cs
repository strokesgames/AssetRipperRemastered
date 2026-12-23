using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds the IL that computes a term.
/// </summary>
/// <remarks>
/// <para>
/// The planner builds expressions to see what they would do, and the writer builds the same ones again to write them. Both see the
/// same locals, so both get the same instructions.
/// </para>
/// <para>
/// A term only has bits. Whether they are a number, a <see cref="bool"/>, a <see cref="float"/> or a reference comes from the place
/// where the value goes, and that decides which of the other classes computes it.
/// </para>
/// </remarks>
internal sealed class ExpressionBuilder
{
	/// <summary>
	/// The number of calls that can be inside of each other in one expression.
	/// </summary>
	private const int MaximumDepth = 100;

	private const int MaximumWork = 2_000_000;

	private readonly ManagedModel model;
	private readonly EmissionRules rules;
	private readonly ManagedMethod method;
	private readonly ITypeLayout? types;
	private readonly EngineLimits limits;
	private readonly ImmutableArray<ValueLocal?> variables;
	private readonly MemoryExpressions memory;
	private readonly ElementExpressions elements;
	private readonly CallExpressions calls;
	private readonly Func<ManagedType, ValueLocal>? getDefault;
	private int size;
	private ValueLocal? target;
	private int work;
	private int depth;

	/// <summary>
	/// Computes integers.
	/// </summary>
	public IntegerExpressions Integers { get; }

	/// <summary>
	/// Computes conditions.
	/// </summary>
	public ConditionExpressions Conditions { get; }

	/// <summary>
	/// Computes floating-point numbers.
	/// </summary>
	public FloatExpressions Floats { get; }

	/// <summary>
	/// Computes structures.
	/// </summary>
	public StructureExpressions Structures { get; }

	/// <summary>
	/// Creates, tests and casts objects.
	/// </summary>
	public ObjectExpressions Objects { get; }

	/// <summary>
	/// The factory of the method.
	/// </summary>
	public TermFactory Terms { get; }

	/// <summary>
	/// The effects of the block and when they happen.
	/// </summary>
	public BlockTimeline Timeline { get; }

	/// <summary>
	/// Whether the constructor of the base type has already been called. One that does nothing can come earlier than in the machine code, and
	/// what is stored before it there is no initializer then.
	/// </summary>
	public bool IsConstructed { get; set; }

	/// <summary>
	/// The values that are in locals at the moment at which the next expression runs.
	/// </summary>
	public LocalValues Locals { get; set; } = new();

	/// <summary>
	/// Prepares a block.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="lifted">The method.</param>
	/// <param name="rules">The rules for the method.</param>
	/// <param name="timeline">The effects of the block.</param>
	/// <param name="variables">The locals that are variables of the native frame, by the number of the variable. Null for a variable that only
	/// the code of a callee uses.</param>
	/// <param name="getDefault">The local in which the default value of a generic parameter is made, or null if there is none.</param>
	public ExpressionBuilder(ManagedModel model, LiftedMethod lifted, EmissionRules rules, BlockTimeline timeline, ImmutableArray<ValueLocal?> variables, Func<ManagedType, ValueLocal>? getDefault = null)
	{
		this.getDefault = getDefault;
		TermFactory terms = lifted.Terms;
		types = lifted.Types;
		method = lifted.Method;
		this.model = model;
		this.rules = rules;
		this.variables = variables;
		limits = terms.Limits;
		Terms = terms;
		Timeline = timeline;
		elements = new ElementExpressions(model, this, rules);
		memory = new MemoryExpressions(this, rules, elements);
		Structures = new StructureExpressions(this, rules, memory, types);
		Objects = new ObjectExpressions(model, this, rules);
		calls = new CallExpressions(model, this, rules, Objects);
		Integers = new IntegerExpressions(this);
		Conditions = new ConditionExpressions(this);
		Floats = new FloatExpressions(this, model.NumberMethods, rules);
	}

	/// <summary>
	/// Computes a value for a location, argument or return value of a type.
	/// </summary>
	/// <exception cref="StubException">C# has no such expression.</exception>
	public IlExpression BuildValue(Term value, ManagedType type)
	{
		size = 0;
		return Build(value, type);
	}

	/// <summary>
	/// Computes the value with which a method ends, and throws it if the method ends that way.
	/// </summary>
	/// <param name="exit">The end, which has a value.</param>
	/// <param name="returnType">The return type of the method.</param>
	/// <exception cref="StubException">C# has no such expression.</exception>
	public IlExpression BuildExit(BlockExit exit, ManagedType returnType)
	{
		size = 0;
		return exit.Kind is BlockExitKind.Throw ? Objects.BuildThrow(exit.Value!) : Build(exit.Value!, returnType);
	}

	/// Computes the condition of a branch as 0 or another number.
	/// </summary>
	/// <param name="condition">The condition.</param>
	/// <param name="isNegated">Whether the number is 0 if the condition holds, because the opposite is easier to write.</param>
	/// <exception cref="StubException">C# has no such expression.</exception>
	public IlExpression BuildDecision(Term condition, out bool isNegated)
	{
		size = 0;
		isNegated = condition.Kind is TermKind.Not;
		if (isNegated)
		{
			condition = condition.Arguments[0];
		}
		if (condition.Kind is TermKind.LessSigned && condition.Arguments[1] is { IsConstant: true } limit && limit.Value == UInt128.One)
		{
			// Less than 1 is not greater than 0, which is what people write.
			isNegated = !isNegated;
			condition = Terms.Not(condition);
		}
		return Conditions.Build(condition);
	}

	/// <summary>
	/// Computes the number that a switch looks at.
	/// </summary>
	/// <exception cref="StubException">C# has no such expression.</exception>
	public IlExpression BuildSwitchValue(Term value)
	{
		size = 0;
		return Integers.Build(value, 32, false, true);
	}

	/// <summary>
	/// Causes an effect, which is a store, a call, the call of the constructor of a new object, or the creation of an array or box.
	/// </summary>
	/// <param name="root">The effect, or the stores to all parts of a structure.</param>
	/// <exception cref="StubException">C# has no such statement.</exception>
	public IlExpression BuildEffect(StatementRoot root)
	{
		size = 0;
		return FindStore(root) is { } store ? memory.BuildStore(store) : BuildStep(root.Last);
	}

	/// <summary>
	/// What the statement for some stores writes, or null if the effect is no store. Of the locations that these stores fill, it is the
	/// largest one whose value has an expression.
	/// </summary>
	/// <remarks>
	/// A structure with a single field is as large as the field. If the source cannot name the field, it writes the structure. The same goes
	/// for an <c>out</c> parameter whose field belongs to a property, because the setter is a method of the structure: C# calls none before
	/// the parameter has a value. Where a field is declared, it can only get its value as a whole.
	/// </remarks>
	public StoreGroup? FindStore(StatementRoot root)
	{
		if (Timeline.Effects[root.Last].Kind is not EffectKind.Store)
		{
			return null;
		}
		StoreGroup[] groups = [.. FindStores(root.First).Where(g => g.Last == root.Last)];
		if (groups.Length > 1 && OutParameterStores.IsOutParameter(method, groups[^1].Address)
			&& groups.Any(g => g.Address is { Kind: TermKind.FieldAddress, Tag: ManagedField written } && rules.FindAccessor(written, true) is not null)
			&& !Timeline.Effects.Take(root.First).Any(e => e.Kind is EffectKind.Store && e.Arguments[0] == Timeline.Effects[root.First].Arguments[0]))
		{
			return groups[^1];
		}
		return groups.LastOrDefault(g => g.Type.Kind is ManagedTypeKind.Struct && Structures.HasExpression(g.Value, g.Type))
			?? (groups.Length > 1 && memory.IsBeforeConstructorCall(Timeline.Effects[root.Last]) ? groups.FirstOrDefault(g => g.Address is { Kind: TermKind.FieldAddress, Arguments: [Term container] } && VirtualMethods.IsThis(method, container)) : null)
			?? groups.FirstOrDefault(g => g.Address is not { Kind: TermKind.FieldAddress, Tag: ManagedField { IsStatic: false, Owner.Kind: ManagedTypeKind.Struct } field } || rules.CanUse(field, field.Owner, true, g.Address.Arguments[0]))
			?? groups[0];
	}

	/// <summary>
	/// Forgets the local with a structure after a field has got it where it is declared. C# has no variables there, so the next field with the
	/// same value needs a new one between braces of its own.
	/// </summary>
	/// <param name="store">What the last statement has written, or null if it was no assignment.</param>
	public void Finish(StoreGroup? store)
	{
		if (store is { Value.Kind: TermKind.Aggregate } && Locals.Find(store.Value) is { } local && memory.IsBeforeConstructorCall(Timeline.Effects[store.Last]))
		{
			Locals.Forget(local);
		}
	}

	/// <summary>
	/// The stores that one statement can do together, starting with a store.
	/// </summary>
	public IEnumerable<StoreGroup> FindStores(int first)
	{
		return StoreGroup.Find(Terms, types, Timeline.Effects, first);
	}

	/// <summary>
	/// Computes a value for a local.
	/// </summary>
	/// <param name="value">The value. For a <see cref="bool"/> it is the single bit, and for the length of an array the lower 31 bits.</param>
	/// <param name="type">The type of the local.</param>
	/// <param name="target">The local, or null if it is not known yet.</param>
	/// <exception cref="StubException">C# has no such expression.</exception>
	public IlExpression BuildLocal(Term value, ManagedType type, ValueLocal? target = null)
	{
		this.target = target;
		IlExpression result = BuildValue(value.Width < type.Width ? Terms.ZeroExtend(value, type.Width) : value, type);
		this.target = null;
		return result;
	}

	/// <summary>
	/// The place of an operand whose order does not matter: see <see cref="BlockTimeline.GetDeadline"/>. The old value of the local that
	/// gets the result comes before all others, as in <c>sum += i</c>.
	/// </summary>
	internal int GetOrder(Term operand)
	{
		return target is not null && Locals.IsIn(operand, target) ? -2 : Timeline.GetDeadline(operand);
	}

	/// <summary>
	/// Remembers that a local holds a value from now on.
	/// </summary>
	public void Keep(Term value, ValueLocal local)
	{
		if (local.Type.Kind is ManagedTypeKind.Struct)
		{
			Locals.Keep(value, local, Structures.GetLeaves(local.Type));
		}
		else
		{
			Locals.Keep(value, local);
		}
	}

	/// <summary>
	/// The number of the effect that ends the statement for an effect. For a new object that is the call of the constructor, which
	/// comes right behind.
	/// </summary>
	public int GetRoot(int effect)
	{
		return Timeline.Effects[effect].Kind is EffectKind.Allocate ? calls.FindConstructorCall(effect) : effect;
	}

	/// <summary>
	/// The value that the statement for an effect yields, or null: the result of a call or the new object or array.
	/// </summary>
	public Term? GetResult(int root)
	{
		Term? result = calls.FindAllocation(root)?.Result ?? Timeline.Effects[root].Result;
		return result is null ? null : TermLeaves.Unwrap(result);
	}

	/// <inheritdoc cref="BuildValue"/>
	internal IlExpression Build(Term value, ManagedType type)
	{
		switch (type.Kind)
		{
			case ManagedTypeKind.Integer when type.IsBoolean:
				return Conditions.BuildBoolean(value);
			case ManagedTypeKind.Integer when IsNativeInteger(type):
				return BuildNativeInteger(value, type);
			case ManagedTypeKind.Integer:
				return Integers.Build(value, type.Width <= 32 ? 32 : 64, type.IsSigned, false);
			case ManagedTypeKind.Float:
				return Floats.Build(value);
			case ManagedTypeKind.Reference:
				return BuildReference(value, type);
			case ManagedTypeKind.Struct:
				return Objects.TryBuildTypeToken(value) ?? Structures.Build(value, type);
			case ManagedTypeKind.ByReference:
				return memory.BuildAddress(value, type.ElementType!, true);
			case ManagedTypeKind.Pointer:
				throw new StubException(StubReason.UnsafeCode, type.ToString());
			default:
				throw new StubException(StubReason.GenericCode, type.ToString());
		}
	}

	/// <summary>
	/// Computes a reference.
	/// </summary>
	/// <param name="value">The value.</param>
	/// <param name="type">The type that is needed, or null if any reference will do.</param>
	internal IlExpression BuildReference(Term value, ManagedType? type)
	{
		if (value.IsZero)
		{
			return type is { Parameter: { } parameter } && GenericConstraints.GetRestriction(model, parameter) is not ParameterRestriction.Reference
				? BuildDefault(type)
				: new IlExpression([], new CilInstruction(CilOpCodes.Ldnull));
		}
		if (!TryBuildLeaf(value, out IlExpression? leaf, out ManagedType? actual))
		{
			if (value.Kind is not TermKind.IfThenElse)
			{
				throw NotExpressible(value);
			}
			if (value is not { Kind: TermKind.IfThenElse, Arguments: [{ Kind: TermKind.IsInstance, Tag: ManagedType { Kind: ManagedTypeKind.Reference } tested } test, _, { IsZero: true }] } || test.Arguments[0] != value.Arguments[1])
			{
				return BuildReferenceChoice(value, type);
			}
			leaf = Objects.BuildTypeTest(test.Arguments[0], tested);
			if (tested.Parameter is not null)
			{
				return type is null || model.IsAssignable(tested, type) ? ObjectExpressions.ToParameter(leaf, tested, type) : throw new StubException(StubReason.NotExpressible, $"{tested} as {type}");
			}
			actual = tested;
		}
		if (actual.Kind is not ManagedTypeKind.Reference)
		{
			throw new StubException(actual.Kind is ManagedTypeKind.ByReference ? StubReason.ByReference : StubReason.NotExpressible, value.Kind.ToString());
		}
		if (type is not null && !model.IsAssignable(actual, type))
		{
			return Objects.TryBuildCast(value, leaf, type) ?? throw new StubException(StubReason.NotExpressible, $"{actual} as {type}");
		}
		// IL only takes a value of a generic parameter for an object after an instruction that does nothing for a reference.
		return actual.Parameter is not null && type != actual ? leaf.Then(new CilInstruction(CilOpCodes.Box, actual.Signature.ToTypeDefOrRef())) : leaf;
	}

	/// <summary>
	/// The default value of a generic parameter, for which IL needs a variable.
	/// </summary>
	private IlExpression BuildDefault(ManagedType type)
	{
		ValueLocal local = getDefault?.Invoke(type) ?? throw new StubException(StubReason.NotExpressible, $"default value of {type}");
		return new IlExpression([], local.LoadAddress(), new CilInstruction(CilOpCodes.Initobj, type.Signature.ToTypeDefOrRef()), local.Load());
	}

	/// <summary>
	/// Chooses between two values.
	/// </summary>
	/// <param name="choice">The <see cref="TermKind.IfThenElse"/>.</param>
	/// <param name="build">Computes one of the two.</param>
	internal IlExpression BuildChoice(Term choice, Func<Term, IlExpression> build)
	{
		CountNode();
		IlExpression condition = Conditions.Build(choice.Arguments[0]);
		return IlExpression.Choose(condition, build(choice.Arguments[1]), build(choice.Arguments[2]));
	}

	/// <remarks>
	/// IL has no type for the result if the two values have different ones, and C# would need a conversion.
	/// </remarks>
	private IlExpression BuildReferenceChoice(Term choice, ManagedType? type)
	{
		ManagedType? whenTrue = GetStaticType(choice.Arguments[1]);
		ManagedType? whenFalse = GetStaticType(choice.Arguments[2]);
		return whenTrue == whenFalse || choice.Arguments[1].IsZero || choice.Arguments[2].IsZero
			? BuildChoice(choice, v => BuildReference(v, type))
			: throw new StubException(StubReason.NotExpressible, $"{whenTrue} or {whenFalse}");
	}

	/// <summary>
	/// Computes the address of a location for a by-reference argument.
	/// </summary>
	/// <param name="address">The address.</param>
	/// <param name="type">The type of the location.</param>
	/// <param name="isWritten">Whether the location can be written through the address.</param>
	internal IlExpression BuildAddress(Term address, ManagedType type, bool isWritten)
	{
		return memory.BuildAddress(address, type, isWritten);
	}

	/// <summary>
	/// Reads a value from a local, an argument, memory, a literal or an effect, if it comes from one of these.
	/// </summary>
	/// <param name="term">The value.</param>
	/// <param name="expression">The expression, or null.</param>
	/// <param name="type">The type that the IL gives the value, or null.</param>
	internal bool TryBuildLeaf(Term term, [NotNullWhen(true)] out IlExpression? expression, [NotNullWhen(true)] out ManagedType? type)
	{
		CountNode();
		if (Locals.Find(term) is { } local)
		{
			expression = new IlExpression([], local.Load());
			type = local.Type;
			return true;
		}
		type = term.Type;
		if (Locals.FindMember(term) is { } member)
		{
			expression = Structures.BuildLocalMember(member.Local, member.Path);
			return true;
		}
		switch (term.Kind)
		{
			case TermKind.Argument when type is not null:
				expression = new IlExpression([], LoadArgument((int)term.Value));
				return true;
			case TermKind.Load when type is not null:
				expression = memory.BuildLoad(term);
				return true;
			case TermKind.Member when type is not null:
				expression = Structures.BuildMember(term);
				return true;
			case TermKind.ArrayLength:
				expression = elements.BuildLength(term);
				type = model.IntegerType;
				return true;
			case TermKind.Result when type is not null:
				expression = BuildStep(GetRoot(Timeline.GetEffect(term)));
				return true;
			case TermKind.StringLiteral:
				expression = new IlExpression([], new CilInstruction(CilOpCodes.Ldstr, (string)term.Tag!));
				type = model.StringType;
				return true;
			default:
				expression = null;
				type = null;
				return false;
		}
	}

	/// <exception cref="StubException">Too many calls are inside of each other. The source has never so many, but the stack has an end.</exception>
	private IlExpression BuildStep(int effect)
	{
		if (depth >= MaximumDepth)
		{
			throw new StubException(StubReason.TermDepthLimit);
		}
		depth++;
		try
		{
			Effect step = Timeline.Effects[effect];
			return step.Kind switch
			{
				EffectKind.AllocateArray => Objects.BuildArray(step),
				EffectKind.Box => Objects.BuildBox(step),
				EffectKind.LambdaCache => calls.BuildLambda(step),
				_ => calls.Build(effect),
			};
		}
		finally
		{
			depth--;
		}
	}

	/// <summary>
	/// Whether a local holds a value.
	/// </summary>
	internal bool HasLocal(Term term)
	{
		return Locals.Find(term) is not null;
	}

	/// <summary>
	/// The static type of a reference as the IL sees it.
	/// </summary>
	/// <param name="reference">The reference.</param>
	/// <param name="needed">The type that the reference is cast to if its own type is not good enough, or null.</param>
	internal ManagedType? GetStaticType(Term reference, ManagedType? needed = null)
	{
		ManagedType? type = Locals.Find(reference)?.Type ?? StaticTypes.Find(model, reference);
		return type is null || needed is null || model.IsAssignable(type, needed) ? type : Objects.FindCast(reference, needed) ?? type;
	}

	/// <inheritdoc cref="CallExpressions.NeedsLocal"/>
	internal bool NeedsLocal(int effect)
	{
		return calls.NeedsLocal(effect);
	}

	/// <summary>
	/// The local that is a variable of the native frame, from its address.
	/// </summary>
	internal ValueLocal GetVariable(Term address)
	{
		return variables[(int)address.Value] ?? throw new StubException(StubReason.NotExpressible, "variable of another method");
	}

	/// <summary>
	/// The exception for a value that no expression computes.
	/// </summary>
	internal static StubException NotExpressible(Term term)
	{
		StubReason reason = term.Kind switch
		{
			TermKind.Undefined => StubReason.UndefinedValue,
			TermKind.StackPointer => StubReason.StackAddressEscapes,
			TermKind.IfThenElse or TermKind.Symbol or TermKind.NeverReturned => StubReason.ControlFlow,
			TermKind.ArrayLength or TermKind.ElementAddress or TermKind.FitsArray => StubReason.ArrayAccess,
			TermKind.IsInstance => StubReason.TypeTest,
			TermKind.Aggregate or TermKind.Member => StubReason.StructValue,
			TermKind.FieldAddress or TermKind.VariableAddress => StubReason.ByReference,
			_ => StubReason.NotExpressible,
		};
		return new StubException(reason, term.Kind.ToString());
	}

	/// <summary>
	/// Whether a type is <see cref="nint"/> or <see cref="nuint"/>, for which IL has a type of its own on the stack.
	/// </summary>
	internal static bool IsNativeInteger(ManagedType type)
	{
		return type is { Kind: ManagedTypeKind.Integer, IsEnum: false, Width: 64 } && type.Definition is { Name.Value: "IntPtr" or "UIntPtr" };
	}

	/// <summary>
	/// Counts a part of an expression. A value that is shared inside a term is written once for each use, which could be a lot. Each
	/// statement is tried in several ways, too, so there is another limit for everything together.
	/// </summary>
	/// <exception cref="StubException">The expression is too large.</exception>
	private void CountNode()
	{
		if (++size > limits.Instructions || ++work > MaximumWork)
		{
			throw new StubException(StubReason.WorkLimit);
		}
	}

	/// <summary>
	/// The shortest instruction that puts an argument on the stack.
	/// </summary>
	private CilInstruction LoadArgument(int index)
	{
		return index switch
		{
			0 => new CilInstruction(CilOpCodes.Ldarg_0),
			1 => new CilInstruction(CilOpCodes.Ldarg_1),
			2 => new CilInstruction(CilOpCodes.Ldarg_2),
			3 => new CilInstruction(CilOpCodes.Ldarg_3),
			_ => new CilInstruction(index <= byte.MaxValue ? CilOpCodes.Ldarg_S : CilOpCodes.Ldarg, method.Definition.Parameters[method.HasThis ? index - 1 : index]),
		};
	}

	/// <summary>
	/// The instruction that puts the address of an argument on the stack.
	/// </summary>
	public CilInstruction LoadArgumentAddress(int index)
	{
		object operand = method.HasThis && index == 0 ? method.Definition.Parameters.ThisParameter! : method.Definition.Parameters[method.HasThis ? index - 1 : index];
		return new CilInstruction(index <= byte.MaxValue ? CilOpCodes.Ldarga_S : CilOpCodes.Ldarga, operand);
	}

	private IlExpression BuildNativeInteger(Term value, ManagedType type)
	{
		if (value.IsConstant && TermFactory.ToSigned(value.Value, value.Width) is Int128 number && number >= int.MinValue && number <= int.MaxValue
			&& (type.IsSigned || number >= Int128.Zero))
		{
			return new IlExpression([], CilInstruction.CreateLdcI4((int)number), new CilInstruction(CilOpCodes.Conv_I));
		}
		return TryBuildLeaf(value, out IlExpression? leaf, out ManagedType? actual) && actual == type
			? leaf
			: throw new StubException(StubReason.NotExpressible, type.ToString());
	}
}
