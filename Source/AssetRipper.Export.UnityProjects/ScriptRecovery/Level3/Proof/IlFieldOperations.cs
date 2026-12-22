using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The meaning of the instructions that access fields and locations behind managed pointers.
/// </summary>
internal sealed class IlFieldOperations
{
	private readonly IlContext context;

	public IlFieldOperations(IlContext context)
	{
		this.context = context;
	}

	/// <summary>
	/// <c>ldfld</c>: checks the object for null and loads the field.
	/// </summary>
	public void Load(IlState state, int index, bool isVolatile)
	{
		ManagedField field = GetField(state, index);
		IlValue container = state.Pop();
		if (field.IsStatic)
		{
			throw IlEvaluationException.Unknown("ldfld of a static field");
		}
		Use(state, index, field, container);
		if (FindPart(container, field) is { } part)
		{
			state.Push(context.FromLocation(part.Load(context), field.Type));
			return;
		}
		if (container.Kind is IlStackKind.Struct)
		{
			if (container.Type != field.Owner)
			{
				throw IlEvaluationException.Invalid($"{field} is loaded from {container.Type}");
			}
			state.Push(context.FromLocation(context.Memory.GetField(container.Term, field), field.Type));
			return;
		}
		LoadFrom(state, index, GetAddress(index, container, field), field.Type, isVolatile);
	}

	/// <summary>
	/// <c>stfld</c>: checks the object for null and stores the value.
	/// </summary>
	public void Store(IlState state, int index, bool isVolatile)
	{
		ManagedField field = GetField(state, index);
		Term value = context.ToLocation(state.Pop(), field.Type);
		IlValue container = state.Pop();
		if (field.IsStatic)
		{
			throw IlEvaluationException.Unknown("stfld of a static field");
		}
		Use(state, index, field, container);
		if (FindPart(container, field) is { } part)
		{
			part.Store(context, value);
			return;
		}
		StoreTo(index, GetAddress(index, container, field), field.Type, value, isVolatile);
	}

	/// <summary>
	/// <c>ldflda</c>: checks the object for null and computes the address of the field.
	/// </summary>
	public void LoadAddress(IlState state, int index)
	{
		ManagedField field = GetField(state, index);
		IlValue container = state.Pop();
		if (field.IsStatic)
		{
			throw IlEvaluationException.Unknown("ldflda of a static field");
		}
		Use(state, index, field, container);
		PushAddress(state, GetAddress(index, container, field), field.Type, FindPart(container, field));
	}

	/// <summary>
	/// <c>ldsfld</c>: initializes the class and loads the field.
	/// </summary>
	public void LoadStatic(IlState state, int index, bool isVolatile)
	{
		ManagedField field = GetField(state, index);
		if (context.KnowsZero && field is { IsStatic: true, Definition.Name.Value: nameof(IntPtr.Zero), Type.Signature.ElementType: ElementType.I } && field.Owner.Definition == field.Type.Definition)
		{
			Use(state, index, field, null);
			state.Push(context.FromLocation(context.Memory.GetZero(field.Type), field.Type));
			return;
		}
		LoadFrom(state, index, GetStaticAddress(state, index, field), field.Type, isVolatile);
	}

	/// <summary>
	/// <c>stsfld</c>: initializes the class and stores the value.
	/// </summary>
	public void StoreStatic(IlState state, int index, bool isVolatile)
	{
		ManagedField field = GetField(state, index);
		Term value = context.ToLocation(state.Pop(), field.Type);
		StoreTo(index, GetStaticAddress(state, index, field), field.Type, value, isVolatile);
	}

	/// <summary>
	/// <c>ldsflda</c>: initializes the class and computes the address of the field.
	/// </summary>
	public void LoadStaticAddress(IlState state, int index)
	{
		ManagedField field = GetField(state, index);
		PushAddress(state, GetStaticAddress(state, index, field), field.Type);
	}

	/// <summary>
	/// <c>ldobj</c> and <c>ldind</c>: loads the value behind a managed pointer.
	/// </summary>
	/// <param name="state">The state.</param>
	/// <param name="index">The index of the instruction.</param>
	/// <param name="access">What the instruction says about the location.</param>
	/// <param name="isVolatile">Whether the instruction has the prefix <c>volatile.</c></param>
	public void LoadIndirect(IlState state, int index, IlAccess access, bool isVolatile)
	{
		IlValue pointer = state.Pop();
		ManagedType target = GetTarget(pointer, access);
		if (pointer.Target is { } part)
		{
			state.Push(context.FromLocation(part.Load(context), target));
			return;
		}
		LoadFrom(state, index, pointer.Term, target, isVolatile);
	}

	/// <summary>
	/// <c>stobj</c> and <c>stind</c>: stores a value behind a managed pointer.
	/// </summary>
	/// <inheritdoc cref="LoadIndirect"/>
	public void StoreIndirect(IlState state, int index, IlAccess access, bool isVolatile)
	{
		IlValue value = state.Pop();
		IlValue pointer = state.Pop();
		ManagedType target = GetTarget(pointer, access);
		if (pointer.Target is { } part)
		{
			part.Store(context, context.ToLocation(value, target));
			return;
		}
		StoreTo(index, pointer.Term, target, context.ToLocation(value, target), isVolatile);
	}

	/// <summary>
	/// <c>initobj</c>: stores zeros behind a managed pointer.
	/// </summary>
	public void Clear(IlState state, int index, ManagedType type)
	{
		IlValue pointer = state.Pop();
		ManagedType target = GetTarget(pointer, new IlAccess(type));
		if (pointer.Target is { } part)
		{
			part.Store(context, context.Memory.GetZero(target));
			return;
		}
		context.Memory.Store(index, pointer.Term, target, context.Memory.GetZero(target));
	}

	private void LoadFrom(IlState state, int index, Term address, ManagedType type, bool isVolatile)
	{
		Term value = context.Memory.Load(address, type);
		if (isVolatile)
		{
			context.Recorder.MemoryBarrier(index);
		}
		state.Push(context.FromLocation(value, type));
	}

	private void StoreTo(int index, Term address, ManagedType type, Term value, bool isVolatile)
	{
		if (isVolatile)
		{
			context.Recorder.MemoryBarrier(index);
		}
		context.Memory.Store(index, address, type, value);
	}

	private void PushAddress(IlState state, Term address, ManagedType type, IlSlotPart? target = null)
	{
		state.Push(new IlValue(address, IlStackKind.ByReference, context.Model.GetByReferenceType(type), target));
	}

	/// <summary>
	/// A field of a local whose address is used, or null if the container is something else.
	/// </summary>
	private static IlSlotPart? FindPart(IlValue container, ManagedField field)
	{
		if (container.Target is not { } target)
		{
			return null;
		}
		return target.Type == field.Owner ? target.GetField(field) : throw IlEvaluationException.Invalid($"{field} is accessed in {target.Type}");
	}

	/// <summary>
	/// The address of a field of an object, after the check for null, or of a structure behind a pointer.
	/// </summary>
	private Term GetAddress(int index, IlValue container, ManagedField field)
	{
		switch (container.Kind)
		{
			case IlStackKind.Reference when field.Owner.Kind is ManagedTypeKind.Reference:
				if (container.Type is not null && !context.Model.IsAssignable(container.Type, field.Owner))
				{
					throw IlEvaluationException.Invalid($"{field} is accessed in {container.Type}");
				}
				context.Recorder.CheckNotNull(index, container.Term);
				break;
			case IlStackKind.ByReference when container.Type?.ElementType == field.Owner:
				break;
			case IlStackKind.NativeInt:
				throw IlEvaluationException.Unknown("access through an unmanaged pointer");
			default:
				throw IlEvaluationException.Invalid($"{field} is accessed in a value of kind {container.Kind}");
		}
		return context.Terms.FieldAddress(container.Term, field);
	}

	private Term GetStaticAddress(IlState state, int index, ManagedField field)
	{
		if (!field.IsStatic || field.Definition.IsLiteral)
		{
			throw IlEvaluationException.Invalid($"{field} has no static storage");
		}
		Use(state, index, field, null);
		if (EmissionRules.GetInitializedClass(state.Method, field) is { } type)
		{
			context.Recorder.InitializeClass(index, type);
		}
		return context.Terms.FieldAddress(null, field);
	}

	/// <summary>
	/// The type of the location behind a pointer. It is that of the pointer, because fields and by-reference arguments have it too.
	/// </summary>
	private static ManagedType GetTarget(IlValue pointer, IlAccess access)
	{
		if (pointer.Kind is IlStackKind.NativeInt)
		{
			throw IlEvaluationException.Unknown("access through an unmanaged pointer");
		}
		if (pointer.Kind is not IlStackKind.ByReference || pointer.Type?.ElementType is not { } target)
		{
			throw IlEvaluationException.Invalid($"a value of kind {pointer.Kind} is used as a pointer");
		}
		return access.Fits(target) ? target : throw IlEvaluationException.Unknown($"{target} is accessed as something else");
	}

	private ManagedField GetField(IlState state, int index)
	{
		return state.Code.Instructions[index].Operand is IFieldDescriptor field
			? context.Members.GetField(field, state.Method)
			: throw IlEvaluationException.Invalid($"instruction {index} names no field");
	}

	private void Use(IlState state, int index, ManagedField field, IlValue? receiver)
	{
		CilCode code = state.Code.Instructions[index].OpCode.Code;
		context.Trace.Members.Add(new IlMemberUse(state.Method, index, code, field, receiver));
	}
}
