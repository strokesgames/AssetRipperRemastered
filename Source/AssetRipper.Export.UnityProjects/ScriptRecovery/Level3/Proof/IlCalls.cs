using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The meaning of the instructions that call methods and create objects.
/// </summary>
internal sealed class IlCalls
{
	private readonly IlContext context;
	private readonly IIlExpansion? expansion;
	private readonly Func<IlState, IlExit> evaluate;

	/// <param name="context">What the parts of the evaluator share.</param>
	/// <param name="expansion">The methods whose code replaces a call, or null if a call is always a call.</param>
	/// <param name="evaluate">Evaluates such a method until it returns or throws.</param>
	public IlCalls(IlContext context, IIlExpansion? expansion, Func<IlState, IlExit> evaluate)
	{
		this.context = context;
		this.expansion = expansion;
		this.evaluate = evaluate;
	}

	/// <summary>
	/// <c>call</c>: initializes the class if it has to and calls exactly the method that is named.
	/// </summary>
	/// <remarks>
	/// The object is not checked for null, except by IL2CPP, which adds a check for every object except <c>this</c>.
	/// </remarks>
	/// <param name="state">The state.</param>
	/// <param name="index">The index of the instruction.</param>
	/// <param name="hasBranchBefore">Whether the instruction is reached only on some paths, or after a jump.</param>
	/// <param name="isSkipped">Whether the callee is claimed to do nothing, so that there is no call in the machine code.</param>
	/// <returns>The exit if the method ends here, or null.</returns>
	public IlExit? Call(IlState state, int index, bool hasBranchBefore, bool isSkipped)
	{
		ManagedMethod method = GetMethod(state, index);
		if (method.Definition.IsAbstract)
		{
			throw IlEvaluationException.Invalid($"{method} is abstract");
		}
		ImmutableArray<IlValue> values = PopArguments(state, method, method.ArgumentTypes);
		ImmutableArray<Term> arguments = Convert(values, method.ArgumentTypes);
		Use(state, index, method, method.HasThis ? values[0] : null, method.HasThis && context.Recorder.KnownNonNull.Contains(arguments[0]));
		if (state.IsInputOfIl2Cpp && method.HasThis && method.Owner.Kind is ManagedTypeKind.Reference)
		{
			context.Recorder.CheckNotNull(index, arguments[0]);
		}
		if (method.IsInstanceConstructor && method.Owner.Kind is ManagedTypeKind.Reference)
		{
			context.Trace.ConstructorCalls.Add(new IlConstructorCall(method, arguments, context.Recorder.Effects.Count, hasBranchBefore));
		}
		if (method.IsInstanceConstructor && method.Owner.Kind is ManagedTypeKind.Struct)
		{
			NoteFilledVariable(arguments[0]);
		}
		if (EmissionRules.GetInitializedClass(state.Method, method) is { } type)
		{
			context.Recorder.InitializeClass(index, type);
		}
		if (isSkipped)
		{
			if (method.ReturnType.Kind is not ManagedTypeKind.Void)
			{
				throw IlEvaluationException.Invalid($"the call of {method} is left out, but it returns a value");
			}
			context.Trace.SkippedCalls.Add(method);
			return null;
		}
		return CallDirectly(state, index, method, arguments);
	}

	/// <summary>
	/// <c>callvirt</c>: checks the object for null and calls the method that its type has in place of the one that is named.
	/// </summary>
	/// <param name="state">The state.</param>
	/// <param name="index">The index of the instruction.</param>
	/// <param name="constraint">The type in the prefix <c>constrained.</c>, or null.</param>
	/// <returns>The exit if the method ends here, or null.</returns>
	public IlExit? CallVirtual(IlState state, int index, ManagedType? constraint)
	{
		ManagedMethod method = GetMethod(state, index);
		if (method.IsStatic || method.Definition.IsConstructor)
		{
			throw IlEvaluationException.Invalid($"callvirt of {method}");
		}
		if (constraint is not null)
		{
			return CallConstrained(state, index, method, constraint);
		}
		ImmutableArray<IlValue> values = PopArguments(state, method, method.ArgumentTypes);
		if (values[0].Kind is not IlStackKind.Reference)
		{
			throw IlEvaluationException.Invalid($"callvirt of {method} on a value of kind {values[0].Kind}");
		}
		Use(state, index, method, values[0]);
		return CallOnObject(state, index, method, Convert(values, method.ArgumentTypes));
	}

	/// <summary>
	/// <c>newobj</c>: creates an object, which also initializes the class, and calls the constructor.
	/// </summary>
	/// <returns>The exit if the method ends here, or null.</returns>
	public IlExit? Create(IlState state, int index)
	{
		ManagedMethod constructor = GetMethod(state, index);
		ManagedType type = constructor.Owner;
		if (!constructor.IsInstanceConstructor || type.Definition is { IsAbstract: true })
		{
			throw IlEvaluationException.Invalid($"newobj of {constructor}");
		}
		if (type == context.Model.StringType)
		{
			throw IlEvaluationException.Unknown("a constructor of a string");
		}
		ImmutableArray<ManagedType> parameters = constructor.ArgumentTypes.RemoveAt(0);
		ImmutableArray<Term> arguments = Convert(PopArguments(state, constructor, parameters), parameters);
		Use(state, index, constructor, null);
		if (type.Kind is not ManagedTypeKind.Reference)
		{
			return CreateStructure(state, index, constructor, arguments);
		}
		Term result = context.Recorder.Allocate(index, type);
		IlExit? exit = CallDirectly(state, index, constructor, [result, .. arguments]);
		if (exit is null)
		{
			state.Push(new IlValue(result, IlStackKind.Reference, type));
		}
		return exit;
	}

	/// <summary>
	/// <c>ldftn</c>: the runtime's object for a method, which only a delegate constructor takes.
	/// </summary>
	public void LoadFunction(IlState state, int index)
	{
		ManagedMethod method = GetMethod(state, index);
		Use(state, index, method, null);
		state.Push(new IlValue(context.Terms.MethodHandle(method), IlStackKind.NativeInt, null));
	}

	/// <summary>
	/// The constructor of a structure fills a variable, whose value is the result.
	/// </summary>
	/// <remarks>
	/// <para>
	/// In the machine code that is the variable to which the next instruction stores the result. This makes no difference to a new one,
	/// because the old value is lost anyway, unless the constructor could see it. It gives all fields a value before it reads them, so the
	/// zeros of a new variable do not count either.
	/// </para>
	/// <para>
	/// IL2CPP does not run the static constructor here, unlike for a <c>call</c> of the same constructor on an existing variable. The C++
	/// code of the class library shows both for <see cref="DateTime"/>, <see cref="TimeSpan"/> and <see cref="decimal"/>.
	/// </para>
	/// </remarks>
	private IlExit? CreateStructure(IlState state, int index, ManagedMethod constructor, ImmutableArray<Term> arguments)
	{
		ManagedType type = constructor.Owner;
		if (expansion?.Construct(index, constructor, arguments) is { } value)
		{
			state.Push(context.FromLocation(value, type));
			return null;
		}
		if (expansion?.CreateVariable(type) is { } address)
		{
			context.Memory.Store(index, address, type, context.Memory.GetZero(type));
		}
		else
		{
			address = FindTarget(state, index, constructor, arguments);
			NoteFilledVariable(address);
		}
		IlExit? exit = CallDirectly(state, index, constructor, [address, .. arguments]);
		if (exit is null)
		{
			state.Push(context.FromLocation(context.Memory.Load(address, type), type));
		}
		return exit;
	}

	/// <summary>
	/// Notes that a constructor works on a variable of the frame. In the source, the variable only gets the new structure when the constructor
	/// is done, however the IL says it. So if the constructor throws, a handler must not look at the variable.
	/// </summary>
	private void NoteFilledVariable(Term address)
	{
		if (context.Recorder.Way is { } way && VariableUse.FindVariable(address) is { } variable && variable < IlEvaluator.PrivateVariableStart)
		{
			context.Trace.FilledVariables.Add((variable, way));
		}
	}

	/// <summary>
	/// The address of the variable that gets a new structure.
	/// </summary>
	private static Term FindTarget(IlState state, int index, ManagedMethod constructor, ImmutableArray<Term> arguments)
	{
		ImmutableArray<CilInstruction> code = state.Code.Instructions;
		if (index + 1 >= code.Length || !code[index + 1].IsStloc() || state.GetLocal(code[index + 1]) is not { Address: { } address } target || target.Type != constructor.Owner)
		{
			throw IlEvaluationException.Unknown("newobj of a structure that is not stored to a variable");
		}
		return VariableUse.Find(constructor, [address, .. arguments], 1).CanChange((int)address.Value)
			? throw IlEvaluationException.Unknown($"{constructor} sees the variable that it fills")
			: address;
	}

	/// <summary>
	/// A call on a location of type T: a class is loaded from it, a structure calls its own method with it.
	/// </summary>
	private IlExit? CallConstrained(IlState state, int index, ManagedMethod method, ManagedType constraint)
	{
		ManagedType pointerType = context.Model.GetByReferenceType(constraint);
		ImmutableArray<ManagedType> types = method.ArgumentTypes.SetItem(0, pointerType);
		ImmutableArray<IlValue> values = PopArguments(state, method, types);
		ImmutableArray<Term> arguments = Convert(values, types);
		if (constraint.Kind is ManagedTypeKind.Reference)
		{
			// The prefix makes an object of a value of a generic parameter, which does nothing if the value is a reference.
			IlValue receiver = context.FromLocation(LoadBehind(values[0], arguments[0], constraint), constraint) with { IsBoxed = constraint.Parameter is not null };
			Use(state, index, method, receiver);
			return CallOnObject(state, index, method, arguments.SetItem(0, context.ToLocation(receiver, method.ArgumentTypes[0])));
		}
		if (FindImplementation(method, constraint) is not { } implementation)
		{
			if (!Inherits(method, constraint))
			{
				throw IlEvaluationException.Unknown($"{constraint} does not implement {method}");
			}
			Term box = context.Recorder.Box(index, constraint, LoadBehind(values[0], arguments[0], constraint), context.Model.ObjectType);
			Use(state, index, method, new IlValue(box, IlStackKind.Reference, constraint));
			return CallOnObject(state, index, method, arguments.SetItem(0, box));
		}
		Use(state, index, implementation, values[0]);
		if (EmissionRules.GetInitializedClass(state.Method, implementation) is { } type)
		{
			context.Recorder.InitializeClass(index, type);
		}
		return CallDirectly(state, index, implementation, arguments);
	}

	/// <summary>
	/// The value to which a pointer leads. A local or argument that nobody else sees has it at hand.
	/// </summary>
	private Term LoadBehind(IlValue pointer, Term address, ManagedType type)
	{
		return pointer.Target is { } part && part.Type == type ? part.Load(context) : context.Memory.Load(address, type);
	}

	/// <summary>
	/// Whether a structure certainly has only the inherited version of a method, so that the call is made on a box with the structure.
	/// </summary>
	/// <remarks>
	/// The box of a nullable value is another type or null, and an interface can be implemented under another name. Both stay unknown.
	/// </remarks>
	private static bool Inherits(ManagedMethod method, ManagedType structure)
	{
		return method.Owner.Kind is ManagedTypeKind.Reference
			&& method.Definition.DeclaringType is { IsInterface: false }
			&& method.GenericArguments.IsEmpty
			&& structure is { IsNullable: false, Definition: { } definition }
			&& definition.MethodImplementations.Count == 0
			&& !definition.Methods.Any(m => m.IsVirtual && m.Name == method.Definition.Name);
	}

	/// <summary>
	/// The method of a structure with the name and the parameters of an inherited one.
	/// </summary>
	private ManagedMethod? FindImplementation(ManagedMethod method, ManagedType structure)
	{
		if (!method.GenericArguments.IsEmpty || structure.Definition is null)
		{
			return null;
		}
		ManagedMethod? result = null;
		foreach (MethodDefinition definition in structure.Definition.Methods)
		{
			if (definition.Name != method.Definition.Name || !definition.IsVirtual || definition.GenericParameters.Count > 0)
			{
				continue;
			}
			ManagedMethod candidate = context.Model.GetManagedMethod(structure, definition, []);
			if (candidate.ReturnType == method.ReturnType && candidate.ArgumentTypes.RemoveAt(0).SequenceEqual(method.ArgumentTypes.RemoveAt(0)))
			{
				if (result is not null)
				{
					return null;
				}
				result = candidate;
			}
		}
		return result;
	}

	private IlExit? CallOnObject(IlState state, int index, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		context.Recorder.CheckNotNull(index, arguments[0]);
		if (context.Recorder.FindBoxed(arguments[0]) is { } boxed && VirtualMethods.FindImplementation(context.Model, method, boxed) is { Owner.Kind: ManagedTypeKind.Reference } inherited)
		{
			return CallDirectly(state, index, inherited, arguments);
		}
		if (expansion?.FindTarget(method, arguments[0]) is { } target)
		{
			return CallDirectly(state, index, target, arguments);
		}
		if (!EmissionRules.IsOverridable(method))
		{
			return CallDirectly(state, index, method, arguments);
		}
		PushResult(state, method, context.Recorder.VirtualCall(index, method, arguments));
		return null;
	}

	private IlExit? CallDirectly(IlState state, int index, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		if (NumberMethods.Find(method) is { } function)
		{
			// IL2CPP writes a function of the C library here, which is an operation on numbers like any other.
			PushResult(state, method, context.Terms.FloatFunction(function, arguments));
			return null;
		}
		arguments = expansion?.Overwrite(state, method, arguments) ?? arguments;
		if (expansion?.Evaluate(state, index, method, arguments, evaluate) is not { } exit)
		{
			PushResult(state, method, context.Recorder.Call(index, method, arguments));
			return null;
		}
		if (exit.Kind is not IlExitKind.Return)
		{
			return exit;
		}
		PushResult(state, method, exit.Value);
		return null;
	}

	private void PushResult(IlState state, ManagedMethod method, Term? result)
	{
		if (result is not null)
		{
			state.Push(context.FromLocation(result, method.ReturnType));
		}
	}

	private static ImmutableArray<IlValue> PopArguments(IlState state, ManagedMethod method, ImmutableArray<ManagedType> types)
	{
		if (method.Definition.Signature is { CallingConvention: CallingConventionAttributes.VarArg })
		{
			throw IlEvaluationException.Unknown("a call with a variable number of arguments");
		}
		IlValue[] values = new IlValue[types.Length];
		for (int i = values.Length - 1; i >= 0; i--)
		{
			values[i] = state.Pop();
		}
		return ImmutableCollectionsMarshal.AsImmutableArray(values);
	}

	private ImmutableArray<Term> Convert(ImmutableArray<IlValue> values, ImmutableArray<ManagedType> types)
	{
		return [.. values.Select((value, i) => context.ToLocation(value, types[i]))];
	}

	private ManagedMethod GetMethod(IlState state, int index)
	{
		return state.Code.Instructions[index].Operand is IMethodDescriptor method
			? context.Members.GetMethod(method, state.Method)
			: throw IlEvaluationException.Invalid($"instruction {index} names no method");
	}

	private void Use(IlState state, int index, ManagedMethod method, IlValue? receiver, bool isChecked = false)
	{
		CilCode code = state.Code.Instructions[index].OpCode.Code;
		context.Trace.Members.Add(new IlMemberUse(state.Method, index, code, method, receiver, isChecked));
	}
}
