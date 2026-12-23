using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Creates arrays and boxes, throws exceptions, and names types and fields.
/// </summary>
internal sealed class ObjectExpressions
{
	/// <summary>
	/// The method that fills a new array with constants from the binary.
	/// </summary>
	public const string ArrayInitializer = "InitializeArray";

	private readonly ManagedModel model;
	private readonly ExpressionBuilder builder;
	private readonly EmissionRules rules;

	public ObjectExpressions(ManagedModel model, ExpressionBuilder builder, EmissionRules rules)
	{
		this.model = model;
		this.builder = builder;
		this.rules = rules;
	}

	/// <summary>
	/// Creates an array.
	/// </summary>
	public IlExpression BuildArray(Effect allocation)
	{
		ManagedType elementType = allocation.Type!;
		rules.CheckVariable(elementType);
		return new IlExpression(new CilInstruction(CilOpCodes.Newarr, elementType.Signature.ToTypeDefOrRef()), [builder.Build(allocation.Arguments[0], model.IntegerType)], null, null, null, allocation);
	}

	/// <summary>
	/// Creates an object from a value.
	/// </summary>
	public IlExpression BuildBox(Effect box)
	{
		ManagedType type = box.Type!;
		rules.CheckVariable(type);
		return new IlExpression(new CilInstruction(CilOpCodes.Box, type.Signature.ToTypeDefOrRef()), [builder.Build(box.Arguments[0], type)], null, null, null, box);
	}

	/// <summary>
	/// Throws an exception. Throwing null throws a <see cref="NullReferenceException"/> instead.
	/// </summary>
	public IlExpression BuildThrow(Term exception)
	{
		return new IlExpression(new CilInstruction(CilOpCodes.Throw), [builder.BuildReference(exception, null)], exception, null, null);
	}

	/// <summary>
	/// Turns an object into null if it is not an instance of a type.
	/// </summary>
	public IlExpression BuildTypeTest(Term reference, ManagedType type)
	{
		rules.CheckVariable(type);
		return new IlExpression([builder.BuildReference(reference, null)], new CilInstruction(CilOpCodes.Isinst, type.Signature.ToTypeDefOrRef()));
	}

	/// <summary>
	/// Casts an object to a type that the block checks it for.
	/// </summary>
	/// <param name="reference">The object.</param>
	/// <param name="expression">The expression that computes it.</param>
	/// <param name="type">The type to which the result must be assignable.</param>
	/// <returns>The cast, or null if the block has none.</returns>
	public IlExpression? TryBuildCast(Term reference, IlExpression expression, ManagedType type)
	{
		if (FindCast(reference, type) is not { } target)
		{
			return null;
		}
		rules.CheckVariable(target);
		if (builder.Timeline.IsTested(reference, target))
		{
			// The source has `(x as T).M()`, which throws another exception than a cast.
			return ToParameter(new IlExpression([expression], new CilInstruction(CilOpCodes.Isinst, target.Signature.ToTypeDefOrRef())), target, type);
		}
		// Only this instruction casts to a generic parameter, for which nothing says that it is a class.
		CilOpCode opCode = target.Parameter is null ? CilOpCodes.Castclass : CilOpCodes.Unbox_Any;
		IlExpression cast = new(new CilInstruction(opCode, target.Signature.ToTypeDefOrRef()), [expression], null, [Guard.ForCast(builder.Terms, reference, target)], []);
		return target.Parameter is null || type == target ? cast : cast.Then(new CilInstruction(CilOpCodes.Box, target.Signature.ToTypeDefOrRef()));
	}

	/// <summary>
	/// Makes a value of a generic parameter out of an object that a type test has left, if that is what is needed.
	/// </summary>
	/// <param name="tested">The object, or null if it has another type.</param>
	/// <param name="target">The type of the test.</param>
	/// <param name="type">The type that is needed, or null if any reference will do.</param>
	public static IlExpression ToParameter(IlExpression tested, ManagedType target, ManagedType? type)
	{
		return target.Parameter is not null && type == target ? tested.Then(new CilInstruction(CilOpCodes.Unbox_Any, target.Signature.ToTypeDefOrRef())) : tested;
	}

	/// <summary>
	/// The type of the first cast of an object whose result is assignable to a type, or null.
	/// </summary>
	public ManagedType? FindCast(Term reference, ManagedType type)
	{
		return builder.Timeline.GetCasts(reference).FirstOrDefault(t => t.Kind is ManagedTypeKind.Reference && model.IsAssignable(t, type));
	}

	/// <summary>
	/// Puts the handle of a type on the stack, which only <c>typeof</c> does in C#.
	/// </summary>
	/// <param name="value">The value.</param>
	/// <returns>The expression, or null if the value is something else.</returns>
	public IlExpression? TryBuildTypeToken(Term value)
	{
		if (value is not { Kind: TermKind.Aggregate, Arguments: [{ Kind: TermKind.TypeToken, Tag: ManagedType type }] })
		{
			return null;
		}
		rules.CheckVariable(type);
		return new IlExpression([], new CilInstruction(CilOpCodes.Ldtoken, type.Signature.ToTypeDefOrRef()));
	}

	/// <summary>
	/// The arguments of a call that fills a new array with constants.
	/// </summary>
	/// <remarks>
	/// The source has the values between braces. The decompiler only finds them if the call comes right behind the creation of the array
	/// and the array has exactly as many elements as there are values. There is no other way to write the handle of a field.
	/// </remarks>
	/// <param name="effect">The number of the call.</param>
	/// <returns>The arguments, or null if it is another call.</returns>
	public ImmutableArray<IlExpression>? TryBuildInitialization(int effect)
	{
		Effect call = builder.Timeline.Effects[effect];
		if (call.Arguments is not [Term array, { Kind: TermKind.Aggregate, Arguments: [{ Kind: TermKind.FieldHandle, Tag: ManagedField field }] } handle]
			|| call.Method!.Definition is not { Name.Value: ArrayInitializer, DeclaringType.Name.Value: "RuntimeHelpers" })
		{
			return null;
		}
		if (effect == 0 || builder.Timeline.Effects[effect - 1] is not { Kind: EffectKind.AllocateArray, Type: { } elementType, Arguments: [{ IsConstant: true } length] } allocation
			|| allocation.Result != array || field.Definition.FieldRva is not { } data || (UInt128)data.GetPhysicalSize() != length.Value * (UInt128)(elementType.Width / 8))
		{
			throw new StubException(StubReason.CompilerGeneratedMember, field.ToString());
		}
		return [builder.BuildReference(array, null), new IlExpression([], new CilInstruction(CilOpCodes.Ldtoken, MemberReferences.GetOperand(field)))];
	}
}
