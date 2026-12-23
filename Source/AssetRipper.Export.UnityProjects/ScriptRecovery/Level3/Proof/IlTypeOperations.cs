using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The meaning of the instructions that test, convert or box objects.
/// </summary>
internal sealed class IlTypeOperations
{
	private readonly IlContext context;

	public IlTypeOperations(IlContext context)
	{
		this.context = context;
	}

	/// <summary>
	/// <c>box</c>, which does nothing for a reference.
	/// </summary>
	public void Box(IlState state, int index, ManagedType type)
	{
		IlValue value = state.Pop();
		if (type.Kind is ManagedTypeKind.Reference)
		{
			state.Push(new IlValue(context.ToLocation(value, type), IlStackKind.Reference, type, IsBoxed: type.Parameter is not null));
			return;
		}
		Term result = context.Recorder.Box(index, type, context.ToLocation(value, type), context.Model.ObjectType);
		state.Push(new IlValue(result, IlStackKind.Reference, type));
	}

	/// <summary>
	/// <c>box</c> of a value of a generic parameter that is only compared with null.
	/// </summary>
	/// <remarks>
	/// The box of a value is never null, except for that of a <see cref="Nullable{T}"/>. IL2CPP knows that and creates no box: the C++ code
	/// for <c>value == null</c> is <c>return false</c>.
	/// </remarks>
	public void BoxForTest(IlState state, int index, ManagedType type)
	{
		if (type is not { IsValueType: true, IsNullable: false, Definition: not null })
		{
			Box(state, index, type);
			return;
		}
		context.ToLocation(state.Pop(), type);
		// Any reference that is not null will do.
		state.Push(new IlValue(context.Terms.TypeHandle(type), IlStackKind.Reference, context.Model.ObjectType));
	}

	/// <summary>
	/// <c>castclass</c>: null passes, and an object of another type throws.
	/// </summary>
	public void Cast(IlState state, int index, ManagedType type)
	{
		CheckReferenceType(type);
		CheckCast(state, index, type);
	}

	private void CheckCast(IlState state, int index, ManagedType type)
	{
		IlValue value = PopReference(state);
		context.Recorder.CheckCast(index, value.Term, type);
		state.Push(new IlValue(value.Term, IlStackKind.Reference, type));
	}

	/// <summary>
	/// <c>unbox</c>: the address of the value in a box of the right type.
	/// </summary>
	public void Unbox(IlState state, int index, ManagedType type)
	{
		state.Push(new IlValue(GetBoxedValue(state, index, type), IlStackKind.ByReference, context.Model.GetByReferenceType(type)));
	}

	/// <summary>
	/// <c>unbox.any</c>: the value in a box, or a cast if the type is one of references.
	/// </summary>
	public void UnboxAny(IlState state, int index, ManagedType type)
	{
		if (type.Kind is ManagedTypeKind.Reference)
		{
			CheckCast(state, index, type);
			return;
		}
		state.Push(context.FromLocation(context.Memory.Load(GetBoxedValue(state, index, type), type), type));
	}

	private Term GetBoxedValue(IlState state, int index, ManagedType type)
	{
		IlValue value = PopReference(state);
		if (type.IsNullable || type.Kind is not (ManagedTypeKind.Integer or ManagedTypeKind.Float or ManagedTypeKind.Struct))
		{
			throw IlEvaluationException.Unknown($"unboxing {type}");
		}
		context.Recorder.CheckNotNull(index, value.Term);
		context.Recorder.ThrowIf(index, context.Terms.Not(context.Terms.IsBoxed(value.Term, type)), RuntimeException.InvalidCast);
		return context.Terms.BoxedValueAddress(value.Term, type);
	}

	/// <summary>
	/// <c>isinst</c>: an object of another type becomes null.
	/// </summary>
	public void Test(IlState state, ManagedType type)
	{
		IlValue value = PopReference(state);
		if (type.IsNullable || type.Kind is ManagedTypeKind.GenericParameter)
		{
			throw IlEvaluationException.Unknown($"isinst of {type}");
		}
		Term result = context.Terms.IfThenElse(context.Terms.IsInstance(value.Term, type), value.Term, context.Terms.Null());
		// The object is still one, even if the type is a generic parameter.
		state.Push(new IlValue(result, IlStackKind.Reference, type, IsBoxed: type.Parameter is not null));
	}

	private static IlValue PopReference(IlState state)
	{
		IlValue value = state.Pop();
		return value.Kind is IlStackKind.Reference ? value : throw IlEvaluationException.Invalid($"a value of kind {value.Kind} is used as an object");
	}

	private static void CheckReferenceType(ManagedType type)
	{
		if (type.Kind is not ManagedTypeKind.Reference || type.Parameter is not null)
		{
			throw IlEvaluationException.Invalid($"castclass to {type}");
		}
	}
}
