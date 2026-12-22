using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The meaning of the array instructions.
/// </summary>
/// <remarks>
/// Storing a reference in an array also compares its type with the element type that the array really has. There is no term for
/// that yet, so <c>stelem.ref</c> and the address of an element that is a reference are unknown.
/// </remarks>
internal sealed class IlArrayOperations
{
	private readonly IlContext context;

	public IlArrayOperations(IlContext context)
	{
		this.context = context;
	}

	/// <summary>
	/// <c>newarr</c>
	/// </summary>
	public void Create(IlState state, int index, ManagedType elementType)
	{
		IlValue length = state.Pop();
		if (length.Kind is not IlStackKind.Int32)
		{
			throw IlEvaluationException.Unknown($"an array length of kind {length.Kind}");
		}
		ManagedType type = context.Model.GetArrayType(elementType);
		state.Push(context.FromLocation(context.Recorder.AllocateArray(index, type, length.Term), type));
	}

	/// <summary>
	/// <c>ldlen</c>
	/// </summary>
	public void LoadLength(IlState state, int index)
	{
		IlValue array = state.Pop();
		GetElementType(array);
		context.Recorder.CheckNotNull(index, array.Term);
		state.Push(new IlValue(context.Terms.ZeroExtend(context.Terms.ArrayLength(array.Term), 64), IlStackKind.NativeInt, null));
	}

	/// <summary>
	/// <c>ldelem</c>
	/// </summary>
	/// <param name="state">The state.</param>
	/// <param name="index">The index of the instruction.</param>
	/// <param name="access">What the instruction says about the element.</param>
	public void Load(IlState state, int index, IlAccess access)
	{
		(Term address, ManagedType elementType) = GetAddress(state, index, access);
		state.Push(context.FromLocation(context.Memory.Load(address, elementType), elementType));
	}

	/// <summary>
	/// <c>stelem</c> of anything but a reference.
	/// </summary>
	/// <inheritdoc cref="Load"/>
	public void Store(IlState state, int index, IlAccess access)
	{
		IlValue value = state.Pop();
		(Term address, ManagedType elementType) = GetAddress(state, index, access);
		if (elementType.Kind is ManagedTypeKind.Reference)
		{
			throw IlEvaluationException.Unknown("storing a reference in an array");
		}
		context.Memory.Store(index, address, elementType, context.ToLocation(value, elementType));
	}

	/// <summary>
	/// <c>ldelema</c>
	/// </summary>
	public void LoadAddress(IlState state, int index, ManagedType type, bool isReadOnly)
	{
		(Term address, ManagedType elementType) = GetAddress(state, index, new IlAccess(type));
		if (elementType.Kind is ManagedTypeKind.Reference && !isReadOnly)
		{
			throw IlEvaluationException.Unknown("the address of a reference in an array");
		}
		state.Push(new IlValue(address, IlStackKind.ByReference, context.Model.GetByReferenceType(elementType)));
	}

	/// <summary>
	/// Checks the array for null and the index against the length.
	/// </summary>
	private (Term Address, ManagedType ElementType) GetAddress(IlState state, int index, IlAccess access)
	{
		IlValue position = state.Pop();
		IlValue array = state.Pop();
		if (position.Kind is not IlStackKind.Int32)
		{
			throw IlEvaluationException.Unknown($"an array index of kind {position.Kind}");
		}
		ManagedType elementType = GetElementType(array);
		if (!access.Fits(elementType))
		{
			throw IlEvaluationException.Unknown($"an element of type {elementType} is accessed as something else");
		}
		TermFactory terms = context.Terms;
		context.Recorder.CheckNotNull(index, array.Term);
		context.Recorder.ThrowIf(index, terms.Not(terms.Less(false, position.Term, terms.ArrayLength(array.Term))), RuntimeException.IndexOutOfRange);
		return (terms.ElementAddress(array.Term, position.Term, elementType), elementType);
	}

	private static ManagedType GetElementType(IlValue array)
	{
		return array is { Kind: IlStackKind.Reference, Type: { IsArray: true, ElementType: { } elementType } }
			? elementType
			: throw IlEvaluationException.Invalid("the value is not known to be an array");
	}
}
